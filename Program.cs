using System.Net;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Gregbev.Application.Common.Behaviours;
using Gregbev.Application.Common.Services;
using Gregbev.Application.Features;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Infrastructure;
using Gregbev.Infrastructure.BackgroundJobs;
using Gregbev.Infrastructure.Persistence;
using Gregbev.Infrastructure.Services;
using Hangfire;
using Hangfire.SqlServer;
using MediatR;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// ── Database ──────────────────────────────────────────────────────────────
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(cfg.GetConnectionString("DefaultConnection"),
        sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));
builder.Services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

// ── Identity ──────────────────────────────────────────────────────────────
builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
{
    o.Password.RequireDigit          = true;
    o.Password.RequiredLength        = 8;
    o.Password.RequireUppercase      = false;
    o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.User.RequireUniqueEmail        = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Replace the default ClaimsPrincipalFactory so that SignInManager includes
// app-specific claims (role, orgId, lmiNumber) in every cookie it issues.
builder.Services
    .AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>,
               Gregbev.Infrastructure.Services.ApplicationUserClaimsPrincipalFactory>();

// ── Dual Authentication ───────────────────────────────────────────────────
// Cookies  → web portal (MVC controllers)
// JwtBearer → API (ApiControllers)

var jwtSecret = cfg["Jwt:Secret"]
    ?? throw new InvalidOperationException("Jwt:Secret not configured.");

builder.Services
    .AddAuthentication(o =>
    {
        // Default to cookies for the portal
        o.DefaultScheme          = CookieAuthenticationDefaults.AuthenticationScheme;
        o.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, o =>
    {
        o.LoginPath          = "/account/login";
        o.AccessDeniedPath   = "/account/access-denied";
        o.ExpireTimeSpan     = TimeSpan.FromHours(8);
        o.SlidingExpiration  = true;
    })
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer           = true,
            ValidateAudience         = true,
            ValidateLifetime         = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer              = cfg["Jwt:Issuer"],
            ValidAudience            = cfg["Jwt:Audience"],
            IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ClockSkew                = TimeSpan.FromSeconds(30),
        };
    });

// API routes use JWT; web routes use cookies — enforced by route convention below
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("CanApprove",     p => p.RequireClaim("role", "Manager", "SuperAdmin"));
    o.AddPolicy("ManagerOrAbove", p => p.RequireClaim("role", "Manager", "SuperAdmin"));
    o.AddPolicy("InspectorOrAbove", p =>
        p.RequireClaim("role", "Inspector", "Technician", "Manager", "SuperAdmin"));
});

// ── MediatR + Validation ─────────────────────────────────────────────────
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssemblyContaining<LoginCommand>();
    cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ValidationBehaviour<,>));
    cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(LoggingBehaviour<,>));
});
builder.Services.AddValidatorsFromAssemblyContaining<LoginCommand>();

// ── Application & Infrastructure Services ────────────────────────────────
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser,       CurrentUser>();
builder.Services.AddSingleton<IClock,          SystemClock>();
builder.Services.AddScoped<IBlobStorage,       AzureBlobStorage>();
builder.Services.AddScoped<IPdfGenerator,      PdfCertificateGenerator>();
builder.Services.AddScoped<INotifier,          NotificationService>();
builder.Services.AddScoped<ITokenService,      JwtTokenService>();
builder.Services.AddScoped<IVersioningService, VersioningService>();

// ── Hangfire ──────────────────────────────────────────────────────────────
builder.Services.AddHangfire(c => c
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(cfg.GetConnectionString("Default")));
builder.Services.AddHangfireServer();
builder.Services.AddScoped<ExpiryAlertJob>();
builder.Services.AddScoped<SyncRetryJob>();
builder.Services.AddScoped<WeeklyReportJob>();

// ── MVC + API ─────────────────────────────────────────────────────────────
builder.Services.AddControllersWithViews()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(
        new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Gregbev API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {{
        new OpenApiSecurityScheme { Reference = new OpenApiReference
            { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
        Array.Empty<string>()
    }});
});

builder.Services.AddCors(o => o.AddPolicy("Mobile",
    p => p.WithOrigins(cfg.GetSection("AllowedOrigins").Get<string[]>() ?? [])
          .AllowAnyHeader().AllowAnyMethod()));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto |
        ForwardedHeaders.XForwardedHost;

    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});
// ─────────────────────────────────────────────────────────────────────────
var app = builder.Build();
app.UseForwardedHeaders();
// ── Migrate & Seed ────────────────────────────────────────────────────────
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Staging"))
{
    using var scope   = app.Services.CreateScope();
    var db            = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var userMgr       = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var roleMgr       = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(userMgr, roleMgr, db);
}

// ── Pipeline ─────────────────────────────────────────────────────────────
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => { c.SwaggerEndpoint("/swagger/v1/swagger.json", "Gregbev API v1"); c.RoutePrefix = "swagger"; });
}

//app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseCors("Mobile");
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// ── Exception middleware ───────────────────────────────────────────────────
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled exception");
        ctx.Response.ContentType = "application/json";
        var (status, message) = ex switch
        {
            ValidationException ve     => (HttpStatusCode.BadRequest, string.Join("; ", ve.Errors.Select(e => e.ErrorMessage))),
            UnauthorizedAccessException => (HttpStatusCode.Unauthorized, ex.Message),
            KeyNotFoundException        => (HttpStatusCode.NotFound, ex.Message),
            InvalidOperationException   => (HttpStatusCode.Conflict, ex.Message),
            _                           => (HttpStatusCode.InternalServerError, "An unexpected error occurred.")
        };
        ctx.Response.StatusCode = (int)status;
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }));
    }
});

// ── Hangfire dashboard (managers only) ───────────────────────────────────
app.UseHangfireDashboard("/jobs");

// ── Routes ────────────────────────────────────────────────────────────────
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}");

// API attribute routes → JWT auth
app.MapControllers()
   .RequireAuthorization()
   .WithMetadata();

// Hangfire recurring jobs
using (var scope = app.Services.CreateScope())
    JobRegistry.Register(scope.ServiceProvider.GetRequiredService<IRecurringJobManager>());

app.Run();
