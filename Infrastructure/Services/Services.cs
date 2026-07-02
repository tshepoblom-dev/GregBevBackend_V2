using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Azure.Storage.Blobs;
using Azure.Storage.Sas;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gregbev.Infrastructure.Services;

// ─── Custom Claims Principal Factory ─────────────────────────────────────
// Extends Identity's default factory so that SignInManager automatically
// includes the app-specific claims (role, orgId, lmiNumber) in every
// cookie or external-auth principal it creates.

public class ApplicationUserClaimsPrincipalFactory
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<Guid>>
{
    public ApplicationUserClaimsPrincipalFactory(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IOptions<IdentityOptions> options)
        : base(userManager, roleManager, options) { }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        // Start with the standard Identity claims (NameIdentifier, UserName, etc.)
        var identity = await base.GenerateClaimsAsync(user);

        // Add application-specific claims consumed by ICurrentUser and auth policies
        identity.AddClaims(new[]
        {
            new Claim(ClaimTypes.Name,  user.FullName),
            new Claim(ClaimTypes.Email, user.Email ?? ""),
            new Claim("role",           user.Role.ToString()),
            new Claim("orgId",          user.OrganisationId.ToString()),
            new Claim("lmiNumber",      user.LmiNumber ?? ""),
        });

        return identity;
    }
}

// ─── Current User ─────────────────────────────────────────────────────────

public class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _http;
    public CurrentUser(IHttpContextAccessor http) => _http = http;

    private ClaimsPrincipal? P => _http.HttpContext?.User;

    public Guid? Id =>
        Guid.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier) ?? P?.FindFirstValue("sub"), out var id) ? id : null;
    public string? Name    => P?.FindFirstValue("name") ?? P?.FindFirstValue(ClaimTypes.Name);
    public string? Role    => P?.FindFirstValue("role") ?? P?.FindFirstValue(ClaimTypes.Role);
    public string? LmiNumber => P?.FindFirstValue("lmiNumber");
    public Guid? OrgId   =>
        Guid.TryParse(P?.FindFirstValue("orgId"), out var id) ? id : null;
    public Guid? ClientId =>
        Guid.TryParse(P?.FindFirstValue("clientId"), out var id) ? id : null;
    public bool IsAuthenticated => P?.Identity?.IsAuthenticated ?? false;
}

// ─── Clock ────────────────────────────────────────────────────────────────

public class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

// ─── JWT Token Service ────────────────────────────────────────────────────

public class JwtTokenService : ITokenService
{
    private readonly IConfiguration _cfg;
    private readonly IClock _clock;
    public JwtTokenService(IConfiguration cfg, IClock clock) { _cfg = cfg; _clock = clock; }

    public (string Token, DateTimeOffset Expiry) GenerateAccessToken(ApplicationUser user)
    {
        var key    = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_cfg["Jwt:Secret"]!));
        var creds  = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiry = _clock.UtcNow.AddMinutes(15);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub,   user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email!),
            new Claim("name",      user.FullName),
            new Claim("role",      user.Role.ToString()),
            new Claim("orgId",     user.OrganisationId.ToString()),
            new Claim("lmiNumber", user.LmiNumber ?? ""),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        var token = new JwtSecurityToken(
            issuer: _cfg["Jwt:Issuer"], audience: _cfg["Jwt:Audience"],
            claims: claims, expires: expiry.UtcDateTime, signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiry);
    }

    public string GenerateRefreshToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
}

// ─── Azure Blob Storage ───────────────────────────────────────────────────

public class AzureBlobStorage : IBlobStorage
{
    private readonly BlobServiceClient _client;
    private readonly string _container;

    public AzureBlobStorage(IConfiguration cfg)
    {
        _client    = new BlobServiceClient(cfg["Azure:StorageConnectionString"]);
        _container = cfg["Azure:BlobContainer"] ?? "gregbev-media";
    }

    public async Task<string> UploadAsync(Stream stream, string fileName, string contentType, CancellationToken ct)
    {
        var key       = $"{Guid.NewGuid()}/{fileName}";
        var container = _client.GetBlobContainerClient(_container);
        await container.CreateIfNotExistsAsync(cancellationToken: ct);
        await container.GetBlobClient(key).UploadAsync(stream,
            new Azure.Storage.Blobs.Models.BlobUploadOptions
            {
                HttpHeaders = new Azure.Storage.Blobs.Models.BlobHttpHeaders { ContentType = contentType }
            }, ct);
        return key;
    }

    public async Task<Stream> DownloadAsync(string blobKey, CancellationToken ct)
    {
        var r = await _client.GetBlobContainerClient(_container).GetBlobClient(blobKey)
            .DownloadStreamingAsync(cancellationToken: ct);
        return r.Value.Content;
    }

    public Task<string> SignedUrlAsync(string blobKey, TimeSpan expiry, CancellationToken ct)
    {
        var blob = _client.GetBlobContainerClient(_container).GetBlobClient(blobKey);
        var uri  = blob.GenerateSasUri(new BlobSasBuilder(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(expiry))
        {
            BlobContainerName = _container, BlobName = blobKey
        });
        return Task.FromResult(uri.ToString());
    }

    public async Task DeleteAsync(string blobKey, CancellationToken ct) =>
        await _client.GetBlobContainerClient(_container).GetBlobClient(blobKey).DeleteIfExistsAsync(cancellationToken: ct);
}

// ─── Notification Service ─────────────────────────────────────────────────

public class NotificationService : INotifier
{
    private readonly ILogger<NotificationService> _log;
    public NotificationService(ILogger<NotificationService> log) => _log = log;

    // Inject FirebaseMessaging / SendGrid in production
    public Task PushAsync(Guid userId, string title, string body, object? data = null, CancellationToken ct = default)
    {
        _log.LogInformation("[PUSH] {UserId} | {Title}: {Body}", userId, title, body);
        return Task.CompletedTask;
    }

    public Task EmailAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        _log.LogInformation("[EMAIL] {To} | {Subject}", to, subject);
        return Task.CompletedTask;
    }
}

// ─── QuestPDF Certificate Generator ──────────────────────────────────────

public class PdfCertificateGenerator : IPdfGenerator
{
    private readonly Gregbev.Infrastructure.Persistence.AppDbContext _db;
    public PdfCertificateGenerator(Gregbev.Infrastructure.Persistence.AppDbContext db)
    {
        _db = db;
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<byte[]> GenerateCertificateAsync(Guid inspectionId, Guid certTemplateId, CancellationToken ct)
    {
        var insp = await _db.Inspections
            .Include(i => i.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
            .Include(i => i.AssignedInspector)
            .Include(i => i.Responses).ThenInclude(r => r.FormField)
            .Include(i => i.FormTemplate)
            .FirstOrDefaultAsync(i => i.Id == inspectionId, ct)
            ?? throw new KeyNotFoundException("Inspection not found.");

        var certTemplate = await _db.CertificateTemplates
            .Include(t => t.FieldMappings)
            .FirstOrDefaultAsync(t => t.Id == certTemplateId, ct);

        return insp.FormTemplate.Category switch
        {
            TemplateCategory.EotCrane or TemplateCategory.OverheadCrane =>
                GenerateEotCraneCert(insp),
            _ =>
                GenerateGenericCert(insp)
        };
    }

    private static byte[] GenerateEotCraneCert(Inspection i)
    {
        var client = i.Asset.Site.Client;
        return Document.Create(c => c.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(8).FontFamily("Arial"));

            page.Content().Column(col =>
            {
                // Header
                col.Item().Row(row =>
                {
                    row.RelativeItem(3).Column(l =>
                    {
                        l.Item().Text("GregBev Enterprise (Pty) Ltd.").Bold().FontSize(14);
                        l.Item().Text("05 Magnolia Street, Kuruman, 8460 | 053 285 0842 | admin@gregbev.co.za").FontSize(7);
                    });
                    row.RelativeItem(2).AlignRight().Column(r =>
                    {
                        r.Item().AlignRight().Text("LME Number: LME-00001").Bold();
                        r.Item().AlignRight().Text($"LMI: {i.AssignedInspector.LmiNumber ?? "—"}");
                    });
                });

                col.Item().PaddingVertical(4).LineHorizontal(1);
                col.Item().Background("#1a3a6b").Padding(6).AlignCenter()
                    .Text("EOT CRANE TEST CERTIFICATE").FontColor(Colors.White).Bold().FontSize(13);

                col.Item().PaddingTop(6).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });
                    Row(t, "Client / User / Owner", client.Name);
                    Row(t, "Address",               client.Address ?? "");
                    Row(t, "Contact Person",         client.ContactPerson ?? "");
                    Row(t, "Contact Number",         client.ContactNumber ?? "");
                });

                col.Item().PaddingTop(6).Background("#d4e6f1").Padding(3).Text("Dates of recorded test and expiry").Bold();
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                    t.Cell().Border(0.5f).Padding(3).Text("Date test was completed").Bold();
                    t.Cell().Border(0.5f).Padding(3).Text(i.CompletedAt?.ToString("yyyy/MM/dd") ?? "");
                    t.Cell().Border(0.5f).Padding(3).Text("6-Monthly expiry date").Bold();
                    t.Cell().Border(0.5f).Padding(3).Text(i.Expiry6Monthly?.ToString("yyyy/MM/dd") ?? "");
                    t.Cell().Border(0.5f).Padding(3).Text("12-Monthly expiry date").Bold();
                    t.Cell().Border(0.5f).Padding(3).Text(i.Expiry12Monthly?.ToString("yyyy/MM/dd") ?? "");
                    t.Cell().Border(0.5f).Padding(3).Text("Man-riding expiry date").Bold();
                    t.Cell().Border(0.5f).Padding(3).Text(i.ExpiryManRiding?.ToString("yyyy/MM/dd") ?? "");
                });

                col.Item().PaddingTop(6).Background("#d4e6f1").Padding(3).Text("Lifting Machine Details").Bold();
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });
                    Row(t, "Manufacturer",      i.Asset.Manufacturer ?? "");
                    Row(t, "Machine Type",      i.Asset.AssetType.ToString());
                    Row(t, "Model",             i.Asset.Model ?? "");
                    Row(t, "SWL",               i.Asset.SwlKg.HasValue ? $"{i.Asset.SwlKg} kg" : "");
                    Row(t, "Reeving / Falls",   i.Asset.ReevingFalls?.ToString() ?? "");
                    Row(t, "Rope Diameter (mm)",i.Asset.RopeDiaMm ?? "");
                    Row(t, "Asset / F&G Number",i.Asset.AssetFgNumber ?? "");
                });

                // Defects
                var defects = i.Responses.Where(r => r.IsFlagged).ToList();
                col.Item().PaddingTop(8).Background("#d4e6f1").Padding(3)
                    .Text("Identification of any part found to have a defect").Bold();
                col.Item().Border(0.5f).Padding(6)
                    .Text(defects.Any()
                        ? string.Join("\n", defects.Select(d => $"• {d.FormField?.Label}: {d.DefectNotes ?? d.Value}"))
                        : "No defects identified.");

                // Safe for use
                var safe = i.Outcome == InspectionOutcome.Safe;
                col.Item().PaddingTop(8).Row(r =>
                {
                    r.RelativeItem(4).AlignMiddle().Text("This lifting machine has been found safe for use:").Bold();
                    r.RelativeItem().Background(safe ? Colors.Grey.Lighten2 : Colors.Red.Medium).Padding(4).AlignCenter()
                        .Text("NO").FontColor(safe ? Colors.Black : Colors.White).Bold();
                    r.RelativeItem().Background(safe ? Colors.Green.Medium : Colors.Grey.Lighten2).Padding(4).AlignCenter()
                        .Text("YES").FontColor(safe ? Colors.White : Colors.Black).Bold();
                });

                // Declaration
                col.Item().PaddingTop(8).Border(1).Padding(6).Text(txt =>
                {
                    txt.Span("Declaration of serviceability: ").Bold();
                    txt.Span("This document serves to declare that the lifting machine as recorded has been subjected to a thorough inspection and performance load test as prescribed by the South African Occupational Health and Safety Act 85 of 1993.");
                });

                // Signatures
                col.Item().PaddingTop(8).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });
                    Row(t, "Inspector",   i.AssignedInspector.FullName);
                    Row(t, "LMI Number", i.AssignedInspector.LmiNumber ?? "");
                    t.Cell().Text("Signature:").Bold();
                    t.Cell().PaddingTop(18).Text("________________________________");
                });

                col.Item().PaddingTop(6).Background("#d4e6f1").Padding(3).Text("Client acceptance of results").Bold();
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });
                    t.Cell().Text("Client/User representative:").Bold(); t.Cell().Text("");
                    t.Cell().Text("Signature:").Bold(); t.Cell().PaddingTop(18).Text("________________________________");
                });
            });
        })).GeneratePdf();
    }

    private static byte[] GenerateGenericCert(Inspection i)
    {
        return Document.Create(c => c.Page(page =>
        {
            page.Size(PageSizes.A4); page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Content().Column(col =>
            {
                col.Item().Text("GregBev Enterprise (Pty) Ltd.").Bold().FontSize(14);
                col.Item().PaddingVertical(4).LineHorizontal(1);
                col.Item().Text($"{i.FormTemplate.Name} — Certificate").Bold().FontSize(12);
                col.Item().PaddingTop(8).Text($"Asset: {i.Asset.Name}");
                col.Item().Text($"Client: {i.Asset.Site.Client.Name}");
                col.Item().Text($"Inspector: {i.AssignedInspector.FullName} ({i.AssignedInspector.LmiNumber ?? "N/A"})");
                col.Item().Text($"Date: {i.CompletedAt?.ToString("dd MMM yyyy")}");
                col.Item().Text($"Outcome: {i.Outcome}").Bold();
            });
        })).GeneratePdf();
    }

    private static void Row(TableDescriptor t, string label, string value)
    {
        t.Cell().Border(0.5f).Padding(3).Text(label).Bold();
        t.Cell().Border(0.5f).Padding(3).Text(value);
    }
}
