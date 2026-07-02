using Gregbev.Application.Interfaces;
using Gregbev.Domain.Common;
using Gregbev.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.Reflection.Emit;

namespace Gregbev.Infrastructure.Persistence;

public class AppDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>, IAppDbContext
{
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser currentUser, IClock clock)
        : base(options) { _currentUser = currentUser; _clock = clock; }

    // ── Tables ─────────────────────────────────────────────────────────────
    public DbSet<Organisation>            Organisations           => Set<Organisation>();
    public DbSet<Client>                  Clients                 => Set<Client>();
    public DbSet<Site>                    Sites                   => Set<Site>();
    public DbSet<Asset>                   Assets                  => Set<Asset>();
    public DbSet<FormTemplate>            FormTemplates           => Set<FormTemplate>();
    public DbSet<FormSection>             FormSections            => Set<FormSection>();
    public DbSet<FormField>               FormFields              => Set<FormField>();
    public DbSet<CertificateTemplate>     CertificateTemplates    => Set<CertificateTemplate>();
    public DbSet<CertificateFieldMapping> CertificateFieldMappings=> Set<CertificateFieldMapping>();
    public DbSet<WorkOrder>               WorkOrders              => Set<WorkOrder>();
    public DbSet<Inspection>              Inspections             => Set<Inspection>();
    public DbSet<InspectionResponse>      InspectionResponses     => Set<InspectionResponse>();
    public DbSet<MediaAttachment>         MediaAttachments        => Set<MediaAttachment>();
    public DbSet<Certificate>             Certificates            => Set<Certificate>();
    public DbSet<InspectionRevision>      InspectionRevisions     => Set<InspectionRevision>();
    public DbSet<ResponseRevision>        ResponseRevisions       => Set<ResponseRevision>();
    public DbSet<CertificateRevision>     CertificateRevisions    => Set<CertificateRevision>();
    public DbSet<SyncQueueEntry>          SyncQueueEntries        => Set<SyncQueueEntry>();
    public DbSet<AuditLog>                AuditLogs               => Set<AuditLog>();
    public DbSet<RefreshToken>            RefreshTokens           => Set<RefreshToken>();

    // IAppDbContext uses DbSet<ApplicationUser> Users
    DbSet<ApplicationUser> IAppDbContext.Users => Set<ApplicationUser>();
    /*
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        // ── Rename Identity tables ──────────────────────────────────────
        b.Entity<ApplicationUser>().ToTable("Users");
        b.Entity<IdentityRole<Guid>>().ToTable("Roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
        b.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        // Apply global query filters
        b.Entity<Certificate>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<CertificateRevision>().HasQueryFilter(e => !e.IsDeleted);

        b.Entity<FormSection>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<FormField>().HasQueryFilter(e => !e.IsDeleted);

        b.Entity<InspectionRevision>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<ResponseRevision>().HasQueryFilter(e => !e.IsDeleted);
             
        // ── Global soft-delete filters ──────────────────────────────────
        // Applied to root entities AND their required dependents so EF
        // doesn't warn about filtered required principals.
        b.Entity<FormTemplate>()      .HasQueryFilter(e => !e.IsDeleted);
        b.Entity<FormSection>()       .HasQueryFilter(e => !e.FormTemplate.IsDeleted);
        b.Entity<Inspection>()        .HasQueryFilter(e => !e.IsDeleted);
        b.Entity<InspectionResponse>().HasQueryFilter(e => !e.Inspection.IsDeleted);
        b.Entity<InspectionRevision>().HasQueryFilter(e => !e.Inspection.IsDeleted);
        b.Entity<Certificate>()       .HasQueryFilter(e => !e.Inspection.IsDeleted);
        b.Entity<Asset>()             .HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Client>()            .HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Site>()              .HasQueryFilter(e => !e.IsDeleted);
        b.Entity<WorkOrder>()         .HasQueryFilter(e => !e.Client.IsDeleted);

        // ── Inspection ──────────────────────────────────────────────────
        b.Entity<Inspection>(e =>
        {
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.SyncId).IsUnique();
            e.HasIndex(x => new { x.OrganisationId, x.Status });
            e.HasIndex(x => new { x.AssignedInspectorId, x.Status });
            e.HasIndex(x => x.Expiry6Monthly);
            e.HasIndex(x => x.Expiry12Monthly);
            // Fix decimal truncation warnings for GPS coordinates
            e.Property(x => x.GpsLat).HasPrecision(10, 7);
            e.Property(x => x.GpsLng).HasPrecision(10, 7);
        });

        // ── InspectionRevision ──────────────────────────────────────────
        b.Entity<InspectionRevision>(e =>
        {
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.InspectionId, x.RevisionNumber }).IsUnique();
            e.Property(x => x.ResponsesSnapshotJson).HasColumnType("nvarchar(max)");
            e.HasMany(x => x.ResponseRevisions).WithOne(r => r.InspectionRevision)
                .HasForeignKey(r => r.InspectionRevisionId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── FormTemplate ────────────────────────────────────────────────
        b.Entity<FormTemplate>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.OrganisationId, x.Status, x.Category });
            e.HasMany(x => x.Sections).WithOne(s => s.FormTemplate)
                .HasForeignKey(s => s.FormTemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── Site (GPS coordinates) ───────────────────────────────────────
        b.Entity<Site>(e =>
        {
            e.Property(x => x.GpsLat).HasPrecision(10, 7);
            e.Property(x => x.GpsLng).HasPrecision(10, 7);
        });

        // ── Asset ───────────────────────────────────────────────────────
        b.Entity<Asset>(e =>
        {
            e.HasIndex(x => x.QrCode).IsUnique().HasFilter("[QrCode] IS NOT NULL");
            e.Property(x => x.SwlKg).HasColumnType("decimal(10,2)");
        });

        // ── MediaAttachment (GPS coordinates) ────────────────────────────
        b.Entity<MediaAttachment>(e =>
        {
            e.Property(x => x.GpsLat).HasPrecision(10, 7);
            e.Property(x => x.GpsLng).HasPrecision(10, 7);
        });

        // ── Certificate ─────────────────────────────────────────────────
        b.Entity<Certificate>(e =>
        {
            e.HasIndex(x => x.CertificateNumber).IsUnique();
            e.Property(x => x.CertificateNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.DocumentHash).HasMaxLength(64).IsRequired();
        });

        // ── RefreshToken ────────────────────────────────────────────────
        b.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        });
        // Configure WorkOrder relationships
        b.Entity<WorkOrder>(entity =>
        {
            entity.HasOne(wo => wo.AssignedTo)
                .WithMany()
                .HasForeignKey(wo => wo.AssignedToId)
                .OnDelete(DeleteBehavior.Restrict); // Change from Cascade to Restrict

            entity.HasOne(wo => wo.Client)
                .WithMany()
                .HasForeignKey(wo => wo.ClientId)
                .OnDelete(DeleteBehavior.Restrict); // Also change this to Restrict

            entity.HasOne(wo => wo.Site)
                .WithMany()
                .HasForeignKey(wo => wo.SiteId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure other relationships that might cause cascade cycles
        b.Entity<Inspection>(entity =>
        {
            entity.HasOne(i => i.WorkOrder)
                .WithMany(wo => wo.Inspections)
                .HasForeignKey(i => i.WorkOrderId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.Asset)
                .WithMany(a => a.Inspections)
                .HasForeignKey(i => i.AssetId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
    */
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        // ── Rename Identity tables ──────────────────────────────────────
        b.Entity<ApplicationUser>().ToTable("Users");
        b.Entity<IdentityRole<Guid>>().ToTable("Roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
        b.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");

        // ── Global soft-delete filters ──────────────────────────────────
        // Apply simple filters only - no navigation property references
        b.Entity<Organisation>().HasQueryFilter(e => !e.IsDeleted);  
        
        // For ApplicationUser, we need a filter that matches the Organisation filter
        // since Organisation is required and has a filter
        b.Entity<ApplicationUser>().HasQueryFilter(e => !e.Organisation.IsDeleted);

        b.Entity<RefreshToken>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Client>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Site>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Asset>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<FormTemplate>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<FormSection>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<FormField>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<CertificateTemplate>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<CertificateFieldMapping>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<WorkOrder>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Inspection>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<InspectionResponse>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<MediaAttachment>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<Certificate>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<CertificateRevision>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<InspectionRevision>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<ResponseRevision>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<SyncQueueEntry>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<AuditLog>().HasQueryFilter(e => !e.IsDeleted);
        // ApplicationUser
        b.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.FirstName).HasMaxLength(100);
            entity.Property(u => u.LastName).HasMaxLength(100);
            entity.Property(u => u.LmiNumber).HasMaxLength(50);
            entity.Property(u => u.EcsaNumber).HasMaxLength(50);
        });

        // Organisation
        b.Entity<Organisation>(entity =>
        {
            entity.Property(o => o.Name).HasMaxLength(200).IsRequired();
            entity.Property(o => o.RegistrationNumber).HasMaxLength(50);
            entity.Property(o => o.LmeNumber).HasMaxLength(50);
            entity.Property(o => o.Phone).HasMaxLength(20);
            entity.Property(o => o.Email).HasMaxLength(200);
        });

        // Client
        b.Entity<Client>(entity =>
        {
            entity.Property(c => c.Name).HasMaxLength(200).IsRequired();
            entity.Property(c => c.ContactPerson).HasMaxLength(100);
            entity.Property(c => c.ContactNumber).HasMaxLength(20);
            entity.Property(c => c.Email).HasMaxLength(200);
            entity.Property(c => c.Industry).HasMaxLength(100);
        });

    

        // ── FormTemplate ────────────────────────────────────────────────
        b.Entity<FormTemplate>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(ft => ft.ExpiryRulesJson)
                .HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.OrganisationId, x.Status, x.Category });
            e.HasIndex(ft => ft.Name);
            e.HasMany(x => x.Sections)
                .WithOne(s => s.FormTemplate)
                .HasForeignKey(s => s.FormTemplateId)
                .OnDelete(DeleteBehavior.Cascade);
    
            e.HasOne(ft => ft.CertificateTemplate)
                .WithMany()
                .HasForeignKey(ft => ft.CertificateTemplateId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // ── FormSection ─────────────────────────────────────────────────
        b.Entity<FormSection>(e =>
        {
            e.HasMany(x => x.Fields)
                .WithOne(f => f.FormSection)
                .HasForeignKey(f => f.FormSectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<FormField>(entity =>
        {
            entity.Property(ff => ff.DropdownOptionsJson)
                .HasColumnType("nvarchar(max)");
            entity.Property(ff => ff.ValidationJson)
                .HasColumnType("nvarchar(max)");
            entity.Property(ff => ff.ConditionalJson)
                .HasColumnType("nvarchar(max)");
        });

        // ── Site (GPS coordinates) ───────────────────────────────────────
        b.Entity<Site>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(200).IsRequired();
            e.Property(s => s.Address).HasMaxLength(500);
            e.Property(x => x.GpsLat).HasPrecision(10, 7);
            e.Property(x => x.GpsLng).HasPrecision(10, 7);
        });

        // ── Asset ───────────────────────────────────────────────────────
        b.Entity<Asset>(e =>
        {
            e.Property(a => a.Name).HasMaxLength(200).IsRequired();
            e.Property(a => a.Manufacturer).HasMaxLength(100);
            e.Property(a => a.Model).HasMaxLength(100);
            e.Property(a => a.SerialNumber).HasMaxLength(100);
            e.Property(a => a.AssetFgNumber).HasMaxLength(100);
            e.Property(a => a.RopeDiaMm).HasMaxLength(20);
            e.HasIndex(x => x.QrCode).IsUnique().HasFilter("[QrCode] IS NOT NULL");
            e.HasIndex(a => a.SerialNumber);
            e.HasIndex(a => a.AssetFgNumber);
            e.HasIndex(a => new { a.SiteId, a.IsActive });
            e.Property(x => x.SwlKg).HasColumnType("decimal(10,2)");
        });

        // ── MediaAttachment (GPS coordinates) ────────────────────────────
        b.Entity<MediaAttachment>(e =>
        {
            e.Property(x => x.GpsLat).HasPrecision(10, 7);
            e.Property(x => x.GpsLng).HasPrecision(10, 7);
        });

        // ── Certificate ─────────────────────────────────────────────────
        b.Entity<Certificate>(e =>
        {
            e.HasIndex(x => x.CertificateNumber).IsUnique();
            e.Property(x => x.CertificateNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.DocumentHash).HasMaxLength(64).IsRequired();
        });

        // ── RefreshToken ────────────────────────────────────────────────
        b.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            e.HasOne(rt => rt.User)
              .WithMany(u => u.RefreshTokens)
              .HasForeignKey(rt => rt.UserId)
              .OnDelete(DeleteBehavior.Restrict);
        });

        // ── WorkOrder Relationships ─────────────────────────────────────
        b.Entity<WorkOrder>(entity =>
        {
            entity.Property(wo => wo.Reference).HasMaxLength(50).IsRequired();
            entity.Property(wo => wo.Notes).HasMaxLength(1000);
            entity.HasIndex(wo => wo.Reference).IsUnique();
            entity.HasIndex(wo => wo.ScheduledDate);
            entity.HasIndex(wo => new { wo.AssignedToId, wo.IsCompleted });
            entity.HasOne(wo => wo.AssignedTo)
                .WithMany()
                .HasForeignKey(wo => wo.AssignedToId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(wo => wo.Client)
                .WithMany()
                .HasForeignKey(wo => wo.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(wo => wo.Site)
                .WithMany()
                .HasForeignKey(wo => wo.SiteId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // ── Inspection Relationships ────────────────────────────────────
        b.Entity<Inspection>(entity =>
        {
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.HasIndex(x => x.SyncId).IsUnique();
            entity.HasIndex(x => new { x.OrganisationId, x.Status });
            entity.HasIndex(x => new { x.AssignedInspectorId, x.Status });
            entity.HasIndex(x => x.Expiry6Monthly);
            entity.HasIndex(x => x.Expiry12Monthly);
            entity.Property(x => x.GpsLat).HasPrecision(10, 7);
            entity.Property(x => x.GpsLng).HasPrecision(10, 7);
            entity.Property(i => i.InspectorNotes).HasMaxLength(2000);
            entity.Property(i => i.RejectionReason).HasMaxLength(500);
            entity.HasIndex(i => i.Status);
            entity.HasIndex(i => i.Outcome);
            entity.HasIndex(i => i.AssignedInspectorId);
            entity.HasIndex(i => new { i.AssetId, i.Status });
            entity.HasIndex(i => i.CreatedAt);
            entity.HasIndex(i => i.SubmittedAt);

            entity.HasOne(i => i.WorkOrder)
                .WithMany(wo => wo.Inspections)
                .HasForeignKey(i => i.WorkOrderId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.Asset)
                .WithMany(a => a.Inspections)
                .HasForeignKey(i => i.AssetId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.FormTemplate)
                .WithMany()
                .HasForeignKey(i => i.FormTemplateId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.AssignedInspector)
                .WithMany()
                .HasForeignKey(i => i.AssignedInspectorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.ApprovedBy)
                .WithMany()
                .HasForeignKey(i => i.ApprovedById)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // Add this to your OnModelCreating method, preferably after the other configurations

        b.Entity<InspectionRevision>(entity =>
        {
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.HasIndex(x => new { x.InspectionId, x.RevisionNumber }).IsUnique();
            entity.Property(x => x.ResponsesSnapshotJson).HasColumnType("nvarchar(max)");
            entity.HasMany(x => x.ResponseRevisions)
                .WithOne(r => r.InspectionRevision)
                .HasForeignKey(r => r.InspectionRevisionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.HasIndex(x => new { x.InspectionId, x.RevisionNumber }).IsUnique();
            entity.Property(x => x.ResponsesSnapshotJson).HasColumnType("nvarchar(max)");

            entity.HasOne(ir => ir.ChangedBy)
                .WithMany()
                .HasForeignKey(ir => ir.ChangedById)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(x => x.ResponseRevisions)
                .WithOne(r => r.InspectionRevision)
                .HasForeignKey(r => r.InspectionRevisionId)
                .OnDelete(DeleteBehavior.Restrict); // Cascade is fine here as it's within the same aggregate
        });

        b.Entity<Certificate>(entity =>
        {
            entity.HasIndex(x => x.CertificateNumber).IsUnique();
            entity.Property(x => x.CertificateNumber).HasMaxLength(50).IsRequired();
            entity.Property(x => x.DocumentHash).HasMaxLength(64).IsRequired();

            entity.HasOne(c => c.IssuedBy)
                .WithMany()
                .HasForeignKey(c => c.IssuedById)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CertificateRevision>(entity =>
        {
            entity.HasOne(cr => cr.Certificate)
                .WithMany(c => c.Revisions)
                .HasForeignKey(cr => cr.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(cr => cr.IssuedBy)
                .WithMany()
                .HasForeignKey(cr => cr.IssuedById)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(cr => cr.InspectionRevision)
                .WithMany()
                .HasForeignKey(cr => cr.InspectionRevisionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // Add this configuration to your OnModelCreating method

        // ── ResponseRevision ────────────────────────────────────────────────
        b.Entity<ResponseRevision>(entity =>
        {
            entity.HasOne(rr => rr.Response)
                .WithMany(r => r.Revisions)
                .HasForeignKey(rr => rr.ResponseId)
                .OnDelete(DeleteBehavior.Restrict); // Change from Cascade to Restrict

            entity.HasOne(rr => rr.InspectionRevision)
                .WithMany(ir => ir.ResponseRevisions)
                .HasForeignKey(rr => rr.InspectionRevisionId)
                .OnDelete(DeleteBehavior.Restrict); // Change from Cascade to Restrict
        });
      
        b.Entity<MediaAttachment>(entity =>
        {
            entity.HasOne<Inspection>()
                .WithMany()
                .HasForeignKey(m => m.InspectionId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<InspectionResponse>()
                .WithMany()
                .HasForeignKey(m => m.ResponseId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<InspectionResponse>(entity =>
        {
            entity.Property(ir => ir.MediaAttachmentsJson)
                .HasColumnType("nvarchar(max)");
        });

        b.Entity<CertificateTemplate>(entity =>
        {
            entity.Property(ct => ct.LayoutJson)
                .HasColumnType("nvarchar(max)");
        });

    }
    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now    = _clock.UtcNow;
        var userId = _currentUser.Id?.ToString() ?? "system";

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt   = now;
                entry.Entity.UpdatedAt   = now;
                entry.Entity.CreatedById = userId;
                entry.Entity.UpdatedById = userId;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt   = now;
                entry.Entity.UpdatedById = userId;
            }
        }
        return await base.SaveChangesAsync(ct);
    }
}
