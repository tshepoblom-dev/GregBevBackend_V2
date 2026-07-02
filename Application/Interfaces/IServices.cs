using Gregbev.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Gregbev.Application.Interfaces;

// ─── Database ─────────────────────────────────────────────────────────────

public interface IAppDbContext
{
    DbSet<ApplicationUser> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Organisation> Organisations { get; }
    DbSet<Client> Clients { get; }
    DbSet<Site> Sites { get; }
    DbSet<Asset> Assets { get; }
    DbSet<FormTemplate> FormTemplates { get; }
    DbSet<FormSection> FormSections { get; }
    DbSet<FormField> FormFields { get; }
    DbSet<CertificateTemplate> CertificateTemplates { get; }
    DbSet<CertificateFieldMapping> CertificateFieldMappings { get; }
    DbSet<WorkOrder> WorkOrders { get; }
    DbSet<Inspection> Inspections { get; }
    DbSet<InspectionResponse> InspectionResponses { get; }
    DbSet<MediaAttachment> MediaAttachments { get; }
    DbSet<Certificate> Certificates { get; }
    DbSet<InspectionRevision> InspectionRevisions { get; }
    DbSet<ResponseRevision> ResponseRevisions { get; }
    DbSet<CertificateRevision> CertificateRevisions { get; }
    DbSet<SyncQueueEntry> SyncQueueEntries { get; }
    DbSet<AuditLog> AuditLogs { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

// ─── Current User ─────────────────────────────────────────────────────────

public interface ICurrentUser
{
    Guid? Id { get; }
    string? Name { get; }
    string? Role { get; }
    string? LmiNumber { get; }
    Guid? OrgId { get; }
    Guid? ClientId { get; }
    bool IsAuthenticated { get; }
}

// ─── Infrastructure Services ──────────────────────────────────────────────

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IBlobStorage
{
    Task<string> UploadAsync(Stream stream, string fileName, string contentType, CancellationToken ct = default);
    Task<Stream> DownloadAsync(string blobKey, CancellationToken ct = default);
    Task<string> SignedUrlAsync(string blobKey, TimeSpan expiry, CancellationToken ct = default);
    Task DeleteAsync(string blobKey, CancellationToken ct = default);
}

public interface IPdfGenerator
{
    Task<byte[]> GenerateCertificateAsync(Guid inspectionId, Guid certTemplateId, CancellationToken ct = default);
}

public interface INotifier
{
    Task PushAsync(Guid userId, string title, string body, object? data = null, CancellationToken ct = default);
    Task EmailAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

public interface ITokenService
{
    (string Token, DateTimeOffset Expiry) GenerateAccessToken(ApplicationUser user);
    string GenerateRefreshToken();
}

// ─── Versioning ───────────────────────────────────────────────────────────

public interface IVersioningService
{
    Task<InspectionRevision> SnapshotAsync(
        Inspection inspection, Domain.Enums.RevisionTrigger trigger,
        string reason, string? notes = null, Guid? deviceSyncId = null,
        CancellationToken ct = default);

    Task RecordDiffsAsync(
        InspectionRevision revision,
        IEnumerable<(InspectionResponse r, string? oldVal, string? oldVal2, bool? oldFlag, string? oldDefect)> changes,
        CancellationToken ct = default);

    Task<CertificateRevision> NewCertRevisionAsync(
        Certificate cert, string blobKey, string hash, string number,
        Guid? inspRevisionId = null, CancellationToken ct = default);

    Task SupersedeCurrentCertRevisionAsync(
        Guid certId, string reason, CancellationToken ct = default);
}
