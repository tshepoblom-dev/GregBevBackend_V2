using System.ComponentModel.DataAnnotations;
using Gregbev.Domain.Enums;

namespace Gregbev.Application.DTOs;

// ── Auth ──────────────────────────────────────────────────────────────────
public record LoginRequest(string Email, string Password);
public record RefreshRequest(string RefreshToken);
public record LoginResponse(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, UserProfileDto User);
public record UserProfileDto(Guid Id, string FullName, string Email, UserRole Role, string? LmiNumber, string? EcsaNumber, Guid OrgId, string OrgName);

// ── Templates ─────────────────────────────────────────────────────────────
public record TemplateListDto(Guid Id, string Name, TemplateCategory Category, TemplateStatus Status, int Version, bool GeneratesCertificate, DateTimeOffset? PublishedAt, int SectionCount, int FieldCount);
public record TemplateDetailDto(Guid Id, string Name, string? Description, TemplateCategory Category, TemplateStatus Status, int Version, bool GeneratesCertificate, Guid? CertTemplateId, string ExpiryRulesJson, DateTimeOffset? PublishedAt, List<SectionDto> Sections);
public record SectionDto(Guid Id, string Title, string? Instruction, int SortOrder, bool IsRepeatable, List<FieldDto> Fields);
public record FieldDto(Guid Id, FieldType FieldType, string Label, string? HelpText, string? Unit, string? Unit2, bool IsRequired, int SortOrder, string? DefaultValue, string? DropdownOptionsJson, string? ValidationJson, string? ConditionalJson, bool IsDefectTrackable);
public record CreateTemplateRequest(string Name, string? Description, TemplateCategory Category, bool GeneratesCertificate, Guid? CertTemplateId, string ExpiryRulesJson);
public record SaveSectionsRequest(List<UpsertSectionRequest> Sections);
public record UpsertSectionRequest(Guid? Id, string Title, string? Instruction, int SortOrder, bool IsRepeatable, List<UpsertFieldRequest> Fields);
public record UpsertFieldRequest(Guid? Id, FieldType FieldType, string Label, string? HelpText, string? Unit, string? Unit2, bool IsRequired, int SortOrder, string? DefaultValue, string? DropdownOptionsJson, string? ValidationJson, string? ConditionalJson, bool IsDefectTrackable);

// ── Clients / Assets ──────────────────────────────────────────────────────
public record ClientListDto(Guid Id, string Name, string? ContactPerson, string? ContactNumber, string? Industry, int SiteCount, int AssetCount, int PendingInspections);
public record ClientDetailDto(Guid Id, string Name, string? ContactPerson, string? ContactNumber, string? Email, string? Address, string? Industry, List<SiteDto> Sites);
public record SiteDto(Guid Id, string Name, string? Address, List<AssetDto> Assets);
public record SiteListDto(Guid Id, Guid ClientId, string ClientName, string Name);
public record AssetDto(Guid Id, Guid SiteId, string SiteName, Guid ClientId, string ClientName, AssetType AssetType, string Name, string? Manufacturer, string? Model, string? SerialNumber, string? AssetFgNumber, decimal? SwlKg, string? QrCode, DateTimeOffset? LastInspectedAt, DateTimeOffset? NextDueAt, InspectionStatus? LastStatus);
public record AssetEditDto(Guid Id, Guid SiteId, string SiteName, Guid ClientId, string ClientName, AssetType AssetType, string Name, string? Manufacturer, string? Model, int? YearOfManufacture, string? SerialNumber, string? AssetFgNumber, decimal? SwlKg, string? RopeDiaMm, int? ReevingFalls, bool IsActive);
public record CreateAssetRequest(
    Guid SiteId,
    AssetType AssetType,
    [Required(ErrorMessage = "Asset name is required")] string Name,
    string? Manufacturer, string? Model, string? SerialNumber, string? AssetFgNumber,
    [Range(0, double.MaxValue, ErrorMessage = "SWL must be positive")] decimal? SwlKg,
    string? RopeDiaMm,
    [Range(1, int.MaxValue, ErrorMessage = "Reeving falls must be positive")] int? ReevingFalls);
public record UpdateAssetRequest(
    [Required(ErrorMessage = "Asset name is required")] string Name,
    AssetType AssetType, string? Manufacturer, string? Model,
    [Range(1900, 2100, ErrorMessage = "Enter a valid year")] int? YearOfManufacture,
    string? SerialNumber, string? AssetFgNumber,
    [Range(0, double.MaxValue, ErrorMessage = "SWL must be positive")] decimal? SwlKg,
    string? RopeDiaMm,
    [Range(1, int.MaxValue, ErrorMessage = "Reeving falls must be positive")] int? ReevingFalls,
    bool IsActive);
public record CreateClientRequest(
    [Required(ErrorMessage = "Client name is required")] string Name,
    string? ContactPerson, string? ContactNumber,
    [EmailAddress(ErrorMessage = "Enter a valid email address")] string? Email,
    string? Address, string? Industry);

// ── Work Orders ───────────────────────────────────────────────────────────
public record WorkOrderListDto(Guid Id, string Reference, string ClientName, string? SiteName, string AssignedToName, DateTimeOffset ScheduledDate, bool IsCompleted, bool IsCancelled, int InspectionCount, int CompletedCount);
public record CreateWorkOrderRequest(
    Guid ClientId, Guid? SiteId, Guid AssignedToId, DateTimeOffset ScheduledDate, string? Notes,
    [MinLength(1, ErrorMessage = "Select at least one asset")] List<Guid> AssetIds,
    Guid TemplateId);

// ── Inspections ───────────────────────────────────────────────────────────
public record InspectionListDto(Guid Id, Guid AssetId, string AssetName, string ClientName, string SiteName, string TemplateName, string InspectorName, InspectionStatus Status, InspectionOutcome Outcome, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, bool HasCertificate);

public record InspectionDetailDto(
    Guid Id, Guid AssetId, AssetDto Asset,
    Guid FormTemplateId, string TemplateName, int TemplateVersion,
    Guid AssignedInspectorId, string InspectorName, string? InspectorLmiNumber,
    InspectionStatus Status, InspectionOutcome Outcome,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    decimal? GpsLat, decimal? GpsLng, string? InspectorNotes,
    DateTimeOffset? Expiry6Monthly, DateTimeOffset? Expiry12Monthly,
    List<ResponseDto> Responses, List<CertSummaryDto> Certificates);

public record ResponseDto(Guid Id, Guid FormFieldId, string FieldLabel, FieldType FieldType, string? Value, string? Value2, string? DefectNotes, bool IsFlagged, List<string> MediaUrls);
public record CreateInspectionRequest(Guid AssetId, Guid FormTemplateId, Guid AssignedInspectorId, Guid? WorkOrderId, Guid SyncId);
public record SubmitInspectionRequest(InspectionOutcome Outcome, string? Notes, List<UpsertResponseRequest> Responses);
public record UpsertResponseRequest(Guid FormFieldId, string? Value, string? Value2, string? DefectNotes, bool IsFlagged, Guid SyncId);
public record ApproveRequest(bool Approve, string? RejectionReason);
public record EditInspectionRequest(InspectionOutcome? Outcome, string? InspectorNotes, List<UpsertResponseRequest> Responses, string EditReason, string? EditNotes);
public record ReopenRequest(string Reason, string? Notes);

// ── Sync ──────────────────────────────────────────────────────────────────
public record SyncPushRequest(List<SyncInspectionPayload> Inspections, List<SyncResponsePayload> Responses);
public record SyncInspectionPayload(Guid SyncId, Guid AssetId, Guid FormTemplateId, int TemplateVersion, InspectionStatus Status, InspectionOutcome Outcome, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, decimal? GpsLat, decimal? GpsLng, string? InspectorNotes, DateTimeOffset LastModifiedAt);
public record SyncResponsePayload(Guid SyncId, Guid InspectionSyncId, Guid FormFieldId, string? Value, string? Value2, string? DefectNotes, bool IsFlagged, DateTimeOffset LastModifiedAt);
public record SyncPushResult(int Processed, int Failed, List<SyncConflict> Conflicts);
public record SyncConflict(Guid SyncId, string Reason);
public record SyncPullResponse(DateTimeOffset PulledAt, List<InspectionDetailDto> UpdatedInspections, List<TemplateDetailDto> UpdatedTemplates, List<AssetDto> UpdatedAssets);

// ── Certificates ──────────────────────────────────────────────────────────
public record CertSummaryDto(Guid Id, string CertificateNumber, DateTimeOffset IssuedAt, string IssuedByName, string SignedUrl);
public record CertRevisionDto(int Version, string CertificateNumber, DateTimeOffset IssuedAt, string IssuedByName, bool IsCurrent, string? SupersededReason, DateTimeOffset? SupersededAt, string SignedUrl);

// ── Version History ───────────────────────────────────────────────────────
public record RevisionDto(int RevisionNumber, string StatusBefore, string StatusAfter, string OutcomeBefore, string OutcomeAfter, string Trigger, string ChangeReason, string? EditNotes, string ChangedByName, DateTimeOffset ChangedAt, bool IsFromMobile, List<FieldChangeSummary> FieldChanges);
public record FieldChangeSummary(string FieldLabel, string? ValueBefore, string? ValueAfter, bool? FlaggedBefore, bool? FlaggedAfter, string? DefectBefore, string? DefectAfter);

// ── Users ─────────────────────────────────────────────────────────────────
public record UserListDto(Guid Id, string FullName, string Email, string Role, string? LmiNumber, bool IsActive, DateTimeOffset? LastLoginAt);
public record CreateUserRequest(
    [Required(ErrorMessage = "First name is required")] string FirstName,
    [Required(ErrorMessage = "Last name is required")] string LastName,
    [Required(ErrorMessage = "Email is required"), EmailAddress(ErrorMessage = "Enter a valid email address")] string Email,
    [Required(ErrorMessage = "Password is required"), MinLength(8, ErrorMessage = "Password must be at least 8 characters"), RegularExpression(@"^(?=.*\d).+$", ErrorMessage = "Password must include at least one digit")] string Password,
    UserRole Role, string? LmiNumber, string? EcsaNumber);
public record UpdateUserRequest(
    [Required(ErrorMessage = "First name is required")] string FirstName,
    [Required(ErrorMessage = "Last name is required")] string LastName,
    UserRole Role, string? LmiNumber, bool IsActive);

// ── Paging ────────────────────────────────────────────────────────────────
public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

// ── Dashboard ─────────────────────────────────────────────────────────────
public record DashboardDto(int TotalAssets, int DueThisMonth, int Overdue, int PendingApprovals, int CertsThisMonth, List<ExpiryAlertDto> Alerts);
public record ExpiryAlertDto(Guid AssetId, string AssetName, string ClientName, DateTimeOffset ExpiryDate, int DaysUntilExpiry, string Level);
