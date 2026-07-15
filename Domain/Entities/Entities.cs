using Gregbev.Domain.Common;
using Gregbev.Domain.Enums;
using Microsoft.AspNetCore.Identity;

namespace Gregbev.Domain.Entities;

// ── Identity ─────────────────────────────────────────────────────────────

public class ApplicationUser : IdentityUser<Guid>
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName  { get; set; } = string.Empty;
    public string FullName  => $"{FirstName} {LastName}".Trim();
    public UserRole Role    { get; set; }
    public string? LmiNumber  { get; set; }
    public string? EcsaNumber { get; set; }
    public Guid OrganisationId { get; set; }
    public Organisation Organisation { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastLoginAt { get; set; }
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}

public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public bool IsRevoked { get; set; }
    public string? ReplacedByToken { get; set; }
    public string? RevokedReason { get; set; }
}

// ── Organisation ─────────────────────────────────────────────────────────

public class Organisation : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? RegistrationNumber { get; set; }
    public string? LmeNumber { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? LogoBlobKey { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<ApplicationUser> Users { get; set; } = [];
    public ICollection<Client> Clients { get; set; } = [];
    public ICollection<FormTemplate> FormTemplates { get; set; } = [];
}

// ── Client / Site / Asset ────────────────────────────────────────────────

public class Client : OrgScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? ContactNumber { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Industry { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<Site> Sites { get; set; } = [];
}

public class Site : OrgScopedEntity
{
    public Guid ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public decimal? GpsLat { get; set; }
    public decimal? GpsLng { get; set; }
    public ICollection<Asset> Assets { get; set; } = [];
}

public class Asset : OrgScopedEntity
{
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public AssetType AssetType { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public int? YearOfManufacture { get; set; }
    public string? SerialNumber { get; set; }
    public string? AssetFgNumber { get; set; }
    public decimal? SwlKg { get; set; }
    public string? RopeDiaMm { get; set; }
    public int? ReevingFalls { get; set; }
    public string? QrCode { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<Inspection> Inspections { get; set; } = [];
}

// ── Form Template Engine ─────────────────────────────────────────────────

public class FormTemplate : OrgScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public TemplateCategory Category { get; set; }
    public TemplateStatus Status { get; set; } = TemplateStatus.Draft;
    public int Version { get; set; } = 1;
    public bool GeneratesCertificate { get; set; }
    public Guid? CertificateTemplateId { get; set; }
    public CertificateTemplate? CertificateTemplate { get; set; }
    public string ExpiryRulesJson { get; set; } = "{}";
    public DateTimeOffset? PublishedAt { get; set; }
    public string? PublishedById { get; set; }
    public ICollection<FormSection> Sections { get; set; } = [];
}

public class FormSection : BaseEntity
{
    public Guid FormTemplateId { get; set; }
    public FormTemplate FormTemplate { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public string? Instruction { get; set; }
    public int SortOrder { get; set; }
    public bool IsRepeatable { get; set; }
    public ICollection<FormField> Fields { get; set; } = [];
}

public class FormField : BaseEntity
{
    public Guid FormSectionId { get; set; }
    public FormSection FormSection { get; set; } = null!;
    public FieldType FieldType { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? HelpText { get; set; }
    public string? Unit { get; set; }
    public string? Unit2 { get; set; }
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
    public string? DefaultValue { get; set; }
    public string? DropdownOptionsJson { get; set; }
    public string? ValidationJson { get; set; }
    public string? ConditionalJson { get; set; }
    public bool IsDefectTrackable { get; set; }
}

// ── Certificate Template ─────────────────────────────────────────────────

public class CertificateTemplate : OrgScopedEntity
{
    public string Name { get; set; } = string.Empty;
    public string? PdfTemplateBlobKey { get; set; }
    public string LayoutJson { get; set; } = "{}";
    public ICollection<CertificateFieldMapping> FieldMappings { get; set; } = [];
}

public class CertificateFieldMapping : BaseEntity
{
    public Guid CertificateTemplateId { get; set; }
    public CertificateTemplate CertificateTemplate { get; set; } = null!;
    public string CertificateFieldKey { get; set; } = string.Empty;
    public Guid? SourceFormFieldId { get; set; }
    public string? SourceSystemPath { get; set; }
    public string? StaticValue { get; set; }
    public float? PageX { get; set; }
    public float? PageY { get; set; }
    public int PageNumber { get; set; } = 1;
    public float? FontSize { get; set; }
}

// ── Work Order ───────────────────────────────────────────────────────────

public class WorkOrder : OrgScopedEntity
{
    public string Reference { get; set; } = string.Empty;
    public Guid ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public Guid? SiteId { get; set; }
    public Site? Site { get; set; }
    public Guid AssignedToId { get; set; }
    public ApplicationUser AssignedTo { get; set; } = null!;
    public DateTimeOffset ScheduledDate { get; set; }
    public string? Notes { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsCancelled { get; set; }
    public ICollection<Inspection> Inspections { get; set; } = [];
}

// ── Inspection ───────────────────────────────────────────────────────────

public class Inspection : OrgScopedEntity
{
    public Guid? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }
    public Guid AssetId { get; set; }
    public Asset Asset { get; set; } = null!;
    public Guid FormTemplateId { get; set; }
    public FormTemplate FormTemplate { get; set; } = null!;
    public int TemplateVersion { get; set; }
    public Guid AssignedInspectorId { get; set; }
    public ApplicationUser AssignedInspector { get; set; } = null!;
    public InspectionStatus Status { get; set; } = InspectionStatus.Draft;
    public InspectionOutcome Outcome { get; set; } = InspectionOutcome.NotDetermined;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedById { get; set; }
    public ApplicationUser? ApprovedBy { get; set; }
    public string? RejectionReason { get; set; }
    public decimal? GpsLat { get; set; }
    public decimal? GpsLng { get; set; }
    public string? InspectorNotes { get; set; }
    public Guid SyncId { get; set; }
    public DateTimeOffset LastModifiedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? Expiry6Monthly { get; set; }
    public DateTimeOffset? Expiry12Monthly { get; set; }
    public DateTimeOffset? ExpiryManRiding { get; set; }
    public ICollection<InspectionResponse> Responses { get; set; } = [];
    public ICollection<Certificate> Certificates { get; set; } = [];
    public ICollection<InspectionRevision> Revisions { get; set; } = [];

    public bool IsEditableBy(UserRole role) =>
        role is UserRole.SuperAdmin or UserRole.Manager ||
        Status is InspectionStatus.Draft or InspectionStatus.InProgress or InspectionStatus.Rejected;

    public bool CanBeReopened() =>
        Status is InspectionStatus.PendingReview or InspectionStatus.Approved or InspectionStatus.CertificateIssued;
}

public class InspectionResponse : BaseEntity
{
    public Guid InspectionId { get; set; }
    public Inspection Inspection { get; set; } = null!;
    public Guid FormFieldId { get; set; }
    public FormField FormField { get; set; } = null!;
    public string? Value { get; set; }
    public string? Value2 { get; set; }
    public string? DefectNotes { get; set; }
    public bool IsFlagged { get; set; }
    public string? MediaAttachmentsJson { get; set; }
    public Guid SyncId { get; set; }
    public DateTimeOffset LastModifiedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<ResponseRevision> Revisions { get; set; } = [];
}

public class MediaAttachment : OrgScopedEntity
{
    public Guid? InspectionId { get; set; }
    public Guid? ResponseId { get; set; }
    public string BlobKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public decimal? GpsLat { get; set; }
    public decimal? GpsLng { get; set; }
    public string? WatermarkText { get; set; }
    public Guid SyncId { get; set; }
}

// ── Certificate ──────────────────────────────────────────────────────────

public class Certificate : OrgScopedEntity
{
    public Guid InspectionId { get; set; }
    public Inspection Inspection { get; set; } = null!;
    public Guid CertificateTemplateId { get; set; }
    public string CertificateNumber { get; set; } = string.Empty;
    public string BlobKey { get; set; } = string.Empty;
    public string DocumentHash { get; set; } = string.Empty;
    public DateTimeOffset IssuedAt { get; set; }
    public Guid IssuedById { get; set; }
    public ApplicationUser IssuedBy { get; set; } = null!;
    public bool IsSuperseded { get; set; }
    public ICollection<CertificateRevision> Revisions { get; set; } = [];
}

// ── Version Control ───────────────────────────────────────────────────────

public class InspectionRevision : BaseEntity
{
    public Guid InspectionId { get; set; }
    public Inspection Inspection { get; set; } = null!;
    public int RevisionNumber { get; set; }
    public InspectionStatus StatusBefore { get; set; }
    public InspectionStatus StatusAfter { get; set; }
    public InspectionOutcome OutcomeBefore { get; set; }
    public InspectionOutcome OutcomeAfter { get; set; }
    public string ChangeReason { get; set; } = string.Empty;
    public RevisionTrigger Trigger { get; set; }
    public Guid ChangedById { get; set; }
    public ApplicationUser ChangedBy { get; set; } = null!;
    public DateTimeOffset ChangedAt { get; set; }
    public string ResponsesSnapshotJson { get; set; } = "[]";
    public string? EditNotes { get; set; }
    public Guid? DeviceSyncId { get; set; }
    public string? DeviceInfo { get; set; }
    public ICollection<ResponseRevision> ResponseRevisions { get; set; } = [];
}

public class ResponseRevision : BaseEntity
{
    public Guid ResponseId { get; set; }
    public InspectionResponse Response { get; set; } = null!;
    public Guid InspectionRevisionId { get; set; }
    public InspectionRevision InspectionRevision { get; set; } = null!;
    public string? ValueBefore { get; set; }
    public string? ValueAfter { get; set; }
    public string? Value2Before { get; set; }
    public string? Value2After { get; set; }
    public bool? IsFlaggedBefore { get; set; }
    public bool? IsFlaggedAfter { get; set; }
    public string? DefectNotesBefore { get; set; }
    public string? DefectNotesAfter { get; set; }
}

public class CertificateRevision : BaseEntity
{
    public Guid CertificateId { get; set; }
    public Certificate Certificate { get; set; } = null!;
    public int Version { get; set; }
    public string BlobKey { get; set; } = string.Empty;
    public string DocumentHash { get; set; } = string.Empty;
    public string CertificateNumber { get; set; } = string.Empty;
    public string? SupersededReason { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public Guid? SupersededById { get; set; }
    public bool IsCurrent { get; set; } = true;
    public Guid IssuedById { get; set; }
    public ApplicationUser IssuedBy { get; set; } = null!;
    public DateTimeOffset IssuedAt { get; set; }
    public Guid? InspectionRevisionId { get; set; }
    public InspectionRevision? InspectionRevision { get; set; }
}

// ── Sync / Audit ─────────────────────────────────────────────────────────

public class SyncQueueEntry : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid DeviceSyncId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public bool IsProcessed { get; set; }
    public string? ProcessingError { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
}

public class AuditLog : BaseEntity
{
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string? OldValuesJson { get; set; }
    public string? NewValuesJson { get; set; }
    public string? IpAddress { get; set; }
}
