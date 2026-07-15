using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gregbev.Application.Common.Services;
using Gregbev.Application.DTOs;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;

namespace Gregbev.Application.Features;

// ════════════════════════════════════════════════════════════════════════════
// AUTH
// ════════════════════════════════════════════════════════════════════════════

public record LoginCommand(string Email, string Password) : IRequest<LoginResponse>;
public record RefreshTokenCommand(string Token) : IRequest<LoginResponse>;
public record RevokeTokenCommand(string Token) : IRequest<Unit>;

public class LoginHandler : IRequestHandler<LoginCommand, LoginResponse>
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly ITokenService _tokens;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public LoginHandler(UserManager<ApplicationUser> users, ITokenService tokens, IAppDbContext db, IClock clock)
    { _users = users; _tokens = tokens; _db = db; _clock = clock; }

    public async Task<LoginResponse> Handle(LoginCommand cmd, CancellationToken ct)
    {
        var user = await _users.Users.Include(u => u.Organisation)
            .FirstOrDefaultAsync(u => u.Email == cmd.Email.ToLower(), ct)
            ?? throw new UnauthorizedAccessException("Invalid credentials.");

        if (!user.IsActive) throw new UnauthorizedAccessException("Account is deactivated.");
        if (!await _users.CheckPasswordAsync(user, cmd.Password))
            throw new UnauthorizedAccessException("Invalid credentials.");

        var (access, expiry) = _tokens.GenerateAccessToken(user);
        var rawRefresh = _tokens.GenerateRefreshToken();
        user.RefreshTokens.Add(new RefreshToken
        {
            UserId    = user.Id,
            TokenHash = Hash(rawRefresh),
            ExpiresAt = _clock.UtcNow.AddDays(30),
        });
        user.LastLoginAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new LoginResponse(access, rawRefresh, expiry,
            new UserProfileDto(user.Id, user.FullName, user.Email!, user.Role,
                user.LmiNumber, user.EcsaNumber, user.OrganisationId, user.Organisation.Name));
    }

    private static string Hash(string t) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)));
}

public class RefreshTokenHandler : IRequestHandler<RefreshTokenCommand, LoginResponse>
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly ITokenService _tokens;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public RefreshTokenHandler(UserManager<ApplicationUser> users, ITokenService tokens, IAppDbContext db, IClock clock)
    { _users = users; _tokens = tokens; _db = db; _clock = clock; }

    public async Task<LoginResponse> Handle(RefreshTokenCommand cmd, CancellationToken ct)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cmd.Token)));
        var user = await _users.Users.Include(u => u.Organisation).Include(u => u.RefreshTokens)
            .FirstOrDefaultAsync(u => u.RefreshTokens.Any(r => r.TokenHash == hash && !r.IsRevoked), ct)
            ?? throw new UnauthorizedAccessException("Invalid refresh token.");

        var stored = user.RefreshTokens.First(r => r.TokenHash == hash);
        if (stored.ExpiresAt < _clock.UtcNow) throw new UnauthorizedAccessException("Refresh token expired.");

        stored.IsRevoked = true; stored.RevokedReason = "Rotated";
        var newRaw = _tokens.GenerateRefreshToken();
        user.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(newRaw))), ExpiresAt = _clock.UtcNow.AddDays(30) });
        var (access, expiry) = _tokens.GenerateAccessToken(user);
        await _db.SaveChangesAsync(ct);
        return new LoginResponse(access, newRaw, expiry,
            new UserProfileDto(user.Id, user.FullName, user.Email!, user.Role,
                user.LmiNumber, user.EcsaNumber, user.OrganisationId, user.Organisation.Name));
    }
}

// ════════════════════════════════════════════════════════════════════════════
// TEMPLATES
// ════════════════════════════════════════════════════════════════════════════

public record GetTemplatesQuery(TemplateCategory? Category, TemplateStatus? Status) : IRequest<List<TemplateListDto>>;
public record GetTemplateDetailQuery(Guid Id) : IRequest<TemplateDetailDto>;
public record CreateTemplateCommand(CreateTemplateRequest Request) : IRequest<Guid>;
public record SaveSectionsCommand(Guid TemplateId, List<UpsertSectionRequest> Sections) : IRequest<Unit>;
public record PublishTemplateCommand(Guid TemplateId) : IRequest<TemplateDetailDto>;
public record CloneTemplateCommand(Guid TemplateId, string NewName) : IRequest<Guid>;

public class GetTemplatesHandler : IRequestHandler<GetTemplatesQuery, List<TemplateListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetTemplatesHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<TemplateListDto>> Handle(GetTemplatesQuery q, CancellationToken ct)
    {
        var query = _db.FormTemplates.Where(t => t.OrganisationId == _user.OrgId && !t.IsDeleted);
        if (q.Category.HasValue) query = query.Where(t => t.Category == q.Category);
        if (q.Status.HasValue)   query = query.Where(t => t.Status == q.Status);
        return await query.OrderBy(t => t.Name)
            .Select(t => new TemplateListDto(t.Id, t.Name, t.Category, t.Status, t.Version,
            t.GeneratesCertificate, t.PublishedAt,
            t.Sections.Count(s => !s.IsDeleted), t.Sections.Where(s => !s.IsDeleted).SelectMany(s => s.Fields.Where(f => !f.IsDeleted)).Count()))
            .ToListAsync(ct);
    }
}

public class GetTemplateDetailHandler : IRequestHandler<GetTemplateDetailQuery, TemplateDetailDto>
{
    private readonly IAppDbContext _db;
    public GetTemplateDetailHandler(IAppDbContext db) => _db = db;

    public async Task<TemplateDetailDto> Handle(GetTemplateDetailQuery q, CancellationToken ct)
    {
        var t = await _db.FormTemplates
            .Include(x => x.Sections.OrderBy(s => s.SortOrder))
                .ThenInclude(s => s.Fields.OrderBy(f => f.SortOrder))
            .FirstOrDefaultAsync(x => x.Id == q.Id && !x.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Template {q.Id} not found.");
        return Map(t);
    }

    public static TemplateDetailDto Map(FormTemplate t) => new(
        t.Id, t.Name, t.Description, t.Category, t.Status, t.Version,
        t.GeneratesCertificate, t.CertificateTemplateId, t.ExpiryRulesJson, t.PublishedAt,
        t.Sections.Select(s => new SectionDto(s.Id, s.Title, s.Instruction, s.SortOrder, s.IsRepeatable,
            s.Fields.Select(f => new FieldDto(f.Id, f.FieldType, f.Label, f.HelpText, f.Unit, f.Unit2,
                f.IsRequired, f.SortOrder, f.DefaultValue, f.DropdownOptionsJson,
                f.ValidationJson, f.ConditionalJson, f.IsDefectTrackable)).ToList())).ToList());
}

public class CreateTemplateHandler : IRequestHandler<CreateTemplateCommand, Guid>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public CreateTemplateHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<Guid> Handle(CreateTemplateCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var t = new FormTemplate { Name = r.Name, Description = r.Description, Category = r.Category,
            GeneratesCertificate = r.GeneratesCertificate, CertificateTemplateId = r.CertTemplateId,
            ExpiryRulesJson = r.ExpiryRulesJson, OrganisationId = _user.OrgId!.Value };
        _db.FormTemplates.Add(t);
        await _db.SaveChangesAsync(ct);
        return t.Id;
    }
}

public class SaveSectionsHandler : IRequestHandler<SaveSectionsCommand, Unit>
{
    private readonly IAppDbContext _db;
    public SaveSectionsHandler(IAppDbContext db) => _db = db;

    public async Task<Unit> Handle(SaveSectionsCommand cmd, CancellationToken ct)
    {
        var t = await _db.FormTemplates.Include(x => x.Sections).ThenInclude(s => s.Fields)
            .FirstOrDefaultAsync(x => x.Id == cmd.TemplateId, ct) ?? throw new KeyNotFoundException();
        if (t.Status == TemplateStatus.Active)
            throw new InvalidOperationException("Cannot edit a published template. Clone it first.");

        var inIds = cmd.Sections.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToHashSet();
        foreach (var s in t.Sections.Where(s => !inIds.Contains(s.Id)).ToList())
            _db.FormSections.Remove(s);

        for (int si = 0; si < cmd.Sections.Count; si++)
        {
            var sr = cmd.Sections[si];
            var section = sr.Id.HasValue ? t.Sections.First(s => s.Id == sr.Id)
                : new FormSection { FormTemplateId = t.Id };
            section.Title = sr.Title; section.Instruction = sr.Instruction;
            section.SortOrder = si; section.IsRepeatable = sr.IsRepeatable;
            if (!sr.Id.HasValue) _db.FormSections.Add(section);

            var inFids = sr.Fields.Where(f => f.Id.HasValue).Select(f => f.Id!.Value).ToHashSet();
            foreach (var f in section.Fields.Where(f => !inFids.Contains(f.Id)).ToList())
                _db.FormFields.Remove(f);

            for (int fi = 0; fi < sr.Fields.Count; fi++)
            {
                var fr = sr.Fields[fi];
                var field = fr.Id.HasValue ? section.Fields.First(f => f.Id == fr.Id)
                    : new FormField { FormSectionId = section.Id };
                field.FieldType = fr.FieldType; field.Label = fr.Label; field.HelpText = fr.HelpText;
                field.Unit = fr.Unit; field.Unit2 = fr.Unit2; field.IsRequired = fr.IsRequired;
                field.SortOrder = fi; field.DefaultValue = fr.DefaultValue;
                field.DropdownOptionsJson = fr.DropdownOptionsJson; field.ValidationJson = fr.ValidationJson;
                field.ConditionalJson = fr.ConditionalJson; field.IsDefectTrackable = fr.IsDefectTrackable;
                if (!fr.Id.HasValue) _db.FormFields.Add(field);
            }
        }
        await _db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public class PublishTemplateHandler : IRequestHandler<PublishTemplateCommand, TemplateDetailDto>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user; private readonly IClock _clock;
    public PublishTemplateHandler(IAppDbContext db, ICurrentUser user, IClock clock) { _db = db; _user = user; _clock = clock; }

    public async Task<TemplateDetailDto> Handle(PublishTemplateCommand cmd, CancellationToken ct)
    {
        var t = await _db.FormTemplates.Include(x => x.Sections).ThenInclude(s => s.Fields)
            .FirstOrDefaultAsync(x => x.Id == cmd.TemplateId, ct) ?? throw new KeyNotFoundException();
        if (!t.Sections.Any() || !t.Sections.SelectMany(s => s.Fields).Any())
            throw new InvalidOperationException("Template must have at least one field before publishing.");
        t.Status = TemplateStatus.Active; t.PublishedAt = _clock.UtcNow;
        t.PublishedById = _user.Id.ToString();
        await _db.SaveChangesAsync(ct);
        return GetTemplateDetailHandler.Map(t);
    }
}

public class CloneTemplateHandler : IRequestHandler<CloneTemplateCommand, Guid>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public CloneTemplateHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<Guid> Handle(CloneTemplateCommand cmd, CancellationToken ct)
    {
        var src = await _db.FormTemplates.Include(t => t.Sections).ThenInclude(s => s.Fields)
            .FirstOrDefaultAsync(t => t.Id == cmd.TemplateId, ct) ?? throw new KeyNotFoundException();
        var clone = new FormTemplate
        {
            OrganisationId = _user.OrgId!.Value, Name = cmd.NewName, Description = src.Description,
            Category = src.Category, Status = TemplateStatus.Draft, Version = 1,
            GeneratesCertificate = src.GeneratesCertificate, CertificateTemplateId = src.CertificateTemplateId,
            ExpiryRulesJson = src.ExpiryRulesJson,
            Sections = src.Sections.Select(s => new FormSection
            {
                Title = s.Title, Instruction = s.Instruction, SortOrder = s.SortOrder, IsRepeatable = s.IsRepeatable,
                Fields = s.Fields.Select(f => new FormField
                {
                    FieldType = f.FieldType, Label = f.Label, HelpText = f.HelpText, Unit = f.Unit, Unit2 = f.Unit2,
                    IsRequired = f.IsRequired, SortOrder = f.SortOrder, DefaultValue = f.DefaultValue,
                    DropdownOptionsJson = f.DropdownOptionsJson, ValidationJson = f.ValidationJson,
                    ConditionalJson = f.ConditionalJson, IsDefectTrackable = f.IsDefectTrackable
                }).ToList()
            }).ToList()
        };
        _db.FormTemplates.Add(clone);
        await _db.SaveChangesAsync(ct);
        return clone.Id;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// INSPECTIONS
// ════════════════════════════════════════════════════════════════════════════

public record GetInspectionsQuery(Guid? AssetId, InspectionStatus? Status, Guid? InspectorId, int Page = 1, int PageSize = 30) : IRequest<List<InspectionListDto>>;
public record GetInspectionDetailQuery(Guid Id) : IRequest<InspectionDetailDto>;
public record CreateInspectionCommand(CreateInspectionRequest Request) : IRequest<Guid>;
public record SubmitInspectionCommand(Guid Id, SubmitInspectionRequest Request) : IRequest<Unit>;
public record ApproveInspectionCommand(Guid Id, ApproveRequest Request) : IRequest<Unit>;
public record EditInspectionCommand(Guid Id, EditInspectionRequest Request) : IRequest<Unit>;
public record ReopenInspectionCommand(Guid Id, ReopenRequest Request) : IRequest<Unit>;
public record GetInspectionHistoryQuery(Guid InspectionId) : IRequest<List<RevisionDto>>;
public record GetRevisionSnapshotQuery(Guid InspectionId, int RevisionNumber) : IRequest<InspectionDetailDto>;
public record GetCertHistoryQuery(Guid InspectionId) : IRequest<List<CertRevisionDto>>;

public class GetInspectionsHandler : IRequestHandler<GetInspectionsQuery, List<InspectionListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetInspectionsHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<InspectionListDto>> Handle(GetInspectionsQuery q, CancellationToken ct)
    {
        var query = _db.Inspections.Where(i => i.OrganisationId == _user.OrgId && !i.IsDeleted);
        if (_user.Role is "Inspector" or "Technician") query = query.Where(i => i.AssignedInspectorId == _user.Id);
        if (q.AssetId.HasValue) query = query.Where(i => i.AssetId == q.AssetId);
        if (q.Status.HasValue)  query = query.Where(i => i.Status == q.Status);
        if (q.InspectorId.HasValue) query = query.Where(i => i.AssignedInspectorId == q.InspectorId);
        return await query.OrderByDescending(i => i.CreatedAt).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(i => new InspectionListDto(i.Id, i.AssetId, i.Asset.Name, i.Asset.Site.Client.Name,
                i.Asset.Site.Name, i.FormTemplate.Name,
                i.AssignedInspector.FirstName + " " + i.AssignedInspector.LastName,
                i.Status, i.Outcome, i.StartedAt, i.CompletedAt, i.Certificates.Any()))
            .ToListAsync(ct);
    }
}

public class GetInspectionDetailHandler : IRequestHandler<GetInspectionDetailQuery, InspectionDetailDto>
{
    private readonly IAppDbContext _db; private readonly IBlobStorage _blob;
    public GetInspectionDetailHandler(IAppDbContext db, IBlobStorage blob) { _db = db; _blob = blob; }

    public async Task<InspectionDetailDto> Handle(GetInspectionDetailQuery q, CancellationToken ct)
    {
        var i = await _db.Inspections
            .Include(x => x.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
            .Include(x => x.AssignedInspector)
            .Include(x => x.FormTemplate)
            .Include(x => x.Responses).ThenInclude(r => r.FormField).ThenInclude(f => f.FormSection)
            .Include(x => x.Certificates)
            .FirstOrDefaultAsync(x => x.Id == q.Id && !x.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Inspection {q.Id} not found.");

        var asset = new AssetDto(i.Asset.Id, i.Asset.SiteId, i.Asset.Site.Name, i.Asset.Site.ClientId, i.Asset.Site.Client.Name,
            i.Asset.AssetType, i.Asset.Name, i.Asset.Manufacturer, i.Asset.Model,
            i.Asset.SerialNumber, i.Asset.AssetFgNumber, i.Asset.SwlKg, i.Asset.QrCode, null, null, null);

        // Group responses by section, inject Header pseudo-rows
        var responseDtos = new List<ResponseDto>();
        var sections = i.Responses.Where(r => r.FormField?.FormSection != null)
            .GroupBy(r => r.FormField!.FormSection).OrderBy(g => g.Key?.SortOrder ?? 0);

        foreach (var section in sections)
        {
            responseDtos.Add(new ResponseDto(Guid.Empty, Guid.Empty, section.Key?.Title ?? "Section",
                FieldType.Header, null, null, null, false, []));
            foreach (var r in section.OrderBy(r => r.FormField?.SortOrder ?? 0))
            {
                var mediaUrls = new List<string>();
                if (!string.IsNullOrEmpty(r.MediaAttachmentsJson))
                    foreach (var key in JsonSerializer.Deserialize<List<string>>(r.MediaAttachmentsJson) ?? [])
                        try { mediaUrls.Add(await _blob.SignedUrlAsync(key, TimeSpan.FromHours(2), ct)); } catch { }

                responseDtos.Add(new ResponseDto(r.Id, r.FormFieldId, r.FormField?.Label ?? "",
                    r.FormField?.FieldType ?? FieldType.Text, r.Value, r.Value2, r.DefectNotes, r.IsFlagged, mediaUrls));
            }
        }

        var certDtos = new List<CertSummaryDto>();
        foreach (var c in i.Certificates.Where(c => !c.IsSuperseded))
            try { certDtos.Add(new CertSummaryDto(c.Id, c.CertificateNumber, c.IssuedAt, c.IssuedBy?.FullName ?? "", await _blob.SignedUrlAsync(c.BlobKey, TimeSpan.FromHours(2), ct))); } catch { }

        return new InspectionDetailDto(i.Id, i.AssetId, asset, i.FormTemplateId, i.FormTemplate.Name,
            i.TemplateVersion, i.AssignedInspectorId, i.AssignedInspector.FullName,
            i.AssignedInspector.LmiNumber, i.Status, i.Outcome, i.StartedAt, i.CompletedAt,
            i.GpsLat, i.GpsLng, i.InspectorNotes, i.Expiry6Monthly, i.Expiry12Monthly,
            responseDtos, certDtos);
    }
}

public class CreateInspectionHandler : IRequestHandler<CreateInspectionCommand, Guid>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public CreateInspectionHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<Guid> Handle(CreateInspectionCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var existing = await _db.Inspections.FirstOrDefaultAsync(i => i.SyncId == r.SyncId, ct);
        if (existing != null) return existing.Id;
        var template = await _db.FormTemplates.FindAsync([r.FormTemplateId], ct) ?? throw new KeyNotFoundException();
        var insp = new Inspection { AssetId = r.AssetId, FormTemplateId = r.FormTemplateId,
            TemplateVersion = template.Version, AssignedInspectorId = r.AssignedInspectorId,
            WorkOrderId = r.WorkOrderId, OrganisationId = _user.OrgId!.Value, SyncId = r.SyncId };
        _db.Inspections.Add(insp);
        await _db.SaveChangesAsync(ct);
        return insp.Id;
    }
}

public class SubmitInspectionHandler : IRequestHandler<SubmitInspectionCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly INotifier _notify;
    public SubmitInspectionHandler(IAppDbContext db, ICurrentUser user, IClock clock, INotifier notify)
    { _db = db; _user = user; _clock = clock; _notify = notify; }

    public async Task<Unit> Handle(SubmitInspectionCommand cmd, CancellationToken ct)
    {
        var insp = await _db.Inspections.Include(i => i.Responses)
            .FirstOrDefaultAsync(i => i.Id == cmd.Id, ct) ?? throw new KeyNotFoundException();
        var r = cmd.Request;
        foreach (var rr in r.Responses)
        {
            var ex = insp.Responses.FirstOrDefault(x => x.SyncId == rr.SyncId || x.FormFieldId == rr.FormFieldId);
            if (ex != null) { ex.Value = rr.Value; ex.Value2 = rr.Value2; ex.DefectNotes = rr.DefectNotes; ex.IsFlagged = rr.IsFlagged; ex.LastModifiedAt = _clock.UtcNow; }
            else insp.Responses.Add(new InspectionResponse { InspectionId = insp.Id, FormFieldId = rr.FormFieldId, Value = rr.Value, Value2 = rr.Value2, DefectNotes = rr.DefectNotes, IsFlagged = rr.IsFlagged, SyncId = rr.SyncId, LastModifiedAt = _clock.UtcNow });
        }
        insp.Outcome = r.Outcome; insp.InspectorNotes = r.Notes;
        insp.Status = InspectionStatus.PendingReview; insp.CompletedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        var mgrs = await _db.Users.Where(u => u.OrganisationId == _user.OrgId && (u.Role == UserRole.Manager || u.Role == UserRole.SuperAdmin)).ToListAsync(ct);
        foreach (var m in mgrs)
            await _notify.PushAsync(m.Id, "Inspection ready for review", $"Submitted by {_user.Name}. Outcome: {r.Outcome}", new { inspectionId = insp.Id }, ct);
        return Unit.Value;
    }
}

public class ApproveInspectionHandler : IRequestHandler<ApproveInspectionCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly INotifier _notify;
    private readonly IVersioningService _versioning;
    public ApproveInspectionHandler(IAppDbContext db, ICurrentUser user, IClock clock, INotifier notify, IVersioningService versioning)
    { _db = db; _user = user; _clock = clock; _notify = notify; _versioning = versioning; }

    public async Task<Unit> Handle(ApproveInspectionCommand cmd, CancellationToken ct)
    {
        var insp = await _db.Inspections.Include(i => i.FormTemplate)
            .FirstOrDefaultAsync(i => i.Id == cmd.Id, ct) ?? throw new KeyNotFoundException();
        var r = cmd.Request;
        var rev = await _versioning.SnapshotAsync(insp, r.Approve ? RevisionTrigger.Approved : RevisionTrigger.Rejected, r.Approve ? "Approved" : (r.RejectionReason ?? "Rejected"), ct: ct);
        if (r.Approve)
        {
            insp.Status = InspectionStatus.Approved; insp.ApprovedAt = _clock.UtcNow; insp.ApprovedById = _user.Id;
            var rules = JsonSerializer.Deserialize<ExpiryRules>(insp.FormTemplate.ExpiryRulesJson) ?? new();
            var base_ = insp.CompletedAt ?? _clock.UtcNow;
            if (rules.Has6Monthly)  insp.Expiry6Monthly  = base_.AddMonths(6);
            if (rules.Has12Monthly) insp.Expiry12Monthly = base_.AddMonths(12);
            if (rules.HasManRiding) insp.ExpiryManRiding = base_.AddMonths(12);
        }
        else { insp.Status = InspectionStatus.Rejected; insp.RejectionReason = r.RejectionReason; }
        rev.StatusAfter = insp.Status;
        await _db.SaveChangesAsync(ct);
        await _notify.PushAsync(insp.AssignedInspectorId, r.Approve ? "Inspection approved ✓" : "Inspection rejected",
            r.Approve ? "Your inspection has been approved." : $"Reason: {r.RejectionReason}", new { inspectionId = insp.Id }, ct);
        return Unit.Value;
    }
    private record ExpiryRules(bool Has6Monthly = false, bool Has12Monthly = false, bool HasManRiding = false);
}

public class EditInspectionHandler : IRequestHandler<EditInspectionCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly IVersioningService _versioning;
    public EditInspectionHandler(IAppDbContext db, ICurrentUser user, IClock clock, IVersioningService versioning)
    { _db = db; _user = user; _clock = clock; _versioning = versioning; }

    public async Task<Unit> Handle(EditInspectionCommand cmd, CancellationToken ct)
    {
        var insp = await _db.Inspections.Include(i => i.Responses)
            .FirstOrDefaultAsync(i => i.Id == cmd.Id, ct) ?? throw new KeyNotFoundException();
        var role = Enum.Parse<UserRole>(_user.Role ?? "Inspector");
        if (!insp.IsEditableBy(role)) throw new InvalidOperationException($"Inspection in status '{insp.Status}' cannot be edited by role '{role}'.");
        var r = cmd.Request;
        var rev = await _versioning.SnapshotAsync(insp, role >= UserRole.Manager ? RevisionTrigger.AdminOverride : RevisionTrigger.FieldEdited, r.EditReason, r.EditNotes, ct: ct);
        var diffs = new List<(InspectionResponse, string?, string?, bool?, string?)>();
        foreach (var rr in r.Responses)
        {
            var ex = insp.Responses.FirstOrDefault(x => x.FormFieldId == rr.FormFieldId);
            if (ex != null)
            {
                diffs.Add((ex, ex.Value, ex.Value2, ex.IsFlagged, ex.DefectNotes));
                ex.Value = rr.Value; ex.Value2 = rr.Value2; ex.DefectNotes = rr.DefectNotes;
                ex.IsFlagged = rr.IsFlagged; ex.LastModifiedAt = _clock.UtcNow;
            }
            else
            {
                var newR = new InspectionResponse { InspectionId = insp.Id, FormFieldId = rr.FormFieldId, Value = rr.Value, Value2 = rr.Value2, DefectNotes = rr.DefectNotes, IsFlagged = rr.IsFlagged, SyncId = rr.SyncId, LastModifiedAt = _clock.UtcNow };
                insp.Responses.Add(newR); diffs.Add((newR, null, null, null, null));
            }
        }
        await _versioning.RecordDiffsAsync(rev, diffs, ct);
        if (r.Outcome.HasValue) { rev.OutcomeBefore = insp.Outcome; insp.Outcome = r.Outcome.Value; rev.OutcomeAfter = r.Outcome.Value; }
        if (r.InspectorNotes != null) insp.InspectorNotes = r.InspectorNotes;
        insp.LastModifiedAt = _clock.UtcNow; rev.StatusAfter = insp.Status;
        await _db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public class ReopenInspectionHandler : IRequestHandler<ReopenInspectionCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly IVersioningService _versioning; private readonly INotifier _notify;
    public ReopenInspectionHandler(IAppDbContext db, ICurrentUser user, IClock clock, IVersioningService versioning, INotifier notify)
    { _db = db; _user = user; _clock = clock; _versioning = versioning; _notify = notify; }

    public async Task<Unit> Handle(ReopenInspectionCommand cmd, CancellationToken ct)
    {
        var role = Enum.Parse<UserRole>(_user.Role ?? "Inspector");
        if (role < UserRole.Manager) throw new UnauthorizedAccessException("Only managers can reopen inspections.");
        var insp = await _db.Inspections.Include(i => i.Responses).Include(i => i.Certificates)
            .FirstOrDefaultAsync(i => i.Id == cmd.Id, ct) ?? throw new KeyNotFoundException();
        if (!insp.CanBeReopened()) throw new InvalidOperationException($"Inspection in '{insp.Status}' cannot be reopened.");
        var r = cmd.Request;
        var rev = await _versioning.SnapshotAsync(insp, RevisionTrigger.ReopenedForEdit, r.Reason, r.Notes, ct: ct);
        rev.StatusBefore = insp.Status;
        foreach (var c in insp.Certificates.Where(c => !c.IsSuperseded))
        { c.IsSuperseded = true; await _versioning.SupersedeCurrentCertRevisionAsync(c.Id, $"Reopened: {r.Reason}", ct); }
        insp.Status = InspectionStatus.InProgress; insp.ApprovedAt = null; insp.ApprovedById = null;
        insp.Expiry6Monthly = insp.Expiry12Monthly = insp.ExpiryManRiding = null;
        insp.LastModifiedAt = _clock.UtcNow; rev.StatusAfter = InspectionStatus.InProgress;
        await _db.SaveChangesAsync(ct);
        await _notify.PushAsync(insp.AssignedInspectorId, "Inspection reopened", $"Reason: {r.Reason}", new { inspectionId = insp.Id }, ct);
        return Unit.Value;
    }
}

public class GetInspectionHistoryHandler : IRequestHandler<GetInspectionHistoryQuery, List<RevisionDto>>
{
    private readonly IAppDbContext _db;
    public GetInspectionHistoryHandler(IAppDbContext db) => _db = db;

    public async Task<List<RevisionDto>> Handle(GetInspectionHistoryQuery q, CancellationToken ct)
    {
        var revs = await _db.InspectionRevisions
            .Include(r => r.ChangedBy)
            .Include(r => r.ResponseRevisions).ThenInclude(rr => rr.Response).ThenInclude(resp => resp.FormField)
            .Where(r => r.InspectionId == q.InspectionId)
            .OrderBy(r => r.RevisionNumber).ToListAsync(ct);
        return revs.Select(r => new RevisionDto(r.RevisionNumber, r.StatusBefore.ToString(), r.StatusAfter.ToString(),
            r.OutcomeBefore.ToString(), r.OutcomeAfter.ToString(), r.Trigger.ToString(), r.ChangeReason, r.EditNotes,
            r.ChangedBy?.FullName ?? "System", r.ChangedAt, r.DeviceSyncId.HasValue,
            r.ResponseRevisions.Select(rr => new FieldChangeSummary(rr.Response?.FormField?.Label ?? "",
                rr.ValueBefore, rr.ValueAfter, rr.IsFlaggedBefore, rr.IsFlaggedAfter,
                rr.DefectNotesBefore, rr.DefectNotesAfter)).ToList())).ToList();
    }
}

public class GetCertHistoryHandler : IRequestHandler<GetCertHistoryQuery, List<CertRevisionDto>>
{
    private readonly IAppDbContext _db; private readonly IBlobStorage _blob;
    public GetCertHistoryHandler(IAppDbContext db, IBlobStorage blob) { _db = db; _blob = blob; }

    public async Task<List<CertRevisionDto>> Handle(GetCertHistoryQuery q, CancellationToken ct)
    {
        var certs = await _db.Certificates.Where(c => c.InspectionId == q.InspectionId).ToListAsync(ct);
        var result = new List<CertRevisionDto>();
        foreach (var cert in certs)
        {
            var revs = await _db.CertificateRevisions.Include(r => r.IssuedBy)
                .Where(r => r.CertificateId == cert.Id).OrderByDescending(r => r.Version).ToListAsync(ct);
            foreach (var rev in revs)
            {
                try { var url = await _blob.SignedUrlAsync(rev.BlobKey, TimeSpan.FromHours(1), ct);
                    result.Add(new CertRevisionDto(rev.Version, rev.CertificateNumber, rev.IssuedAt,
                        rev.IssuedBy?.FullName ?? "", rev.IsCurrent, rev.SupersededReason, rev.SupersededAt, url)); }
                catch { }
            }
        }
        return result.OrderByDescending(r => r.IssuedAt).ToList();
    }
}

// ════════════════════════════════════════════════════════════════════════════
// CERTIFICATES
// ════════════════════════════════════════════════════════════════════════════

public record GenerateCertCommand(Guid InspectionId, Guid CertTemplateId) : IRequest<Unit>;
public record GetCertUrlQuery(Guid InspectionId) : IRequest<string>;

public class GenerateCertHandler : IRequestHandler<GenerateCertCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly IPdfGenerator _pdf;
    private readonly IBlobStorage _blob; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly INotifier _notify;
    private readonly IVersioningService _versioning;
    public GenerateCertHandler(IAppDbContext db, IPdfGenerator pdf, IBlobStorage blob, ICurrentUser user, IClock clock, INotifier notify, IVersioningService versioning)
    { _db = db; _pdf = pdf; _blob = blob; _user = user; _clock = clock; _notify = notify; _versioning = versioning; }

    public async Task<Unit> Handle(GenerateCertCommand cmd, CancellationToken ct)
    {
        var insp = await _db.Inspections.Include(i => i.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
            .Include(i => i.AssignedInspector).Include(i => i.FormTemplate).Include(i => i.Certificates)
            .FirstOrDefaultAsync(i => i.Id == cmd.InspectionId, ct) ?? throw new KeyNotFoundException();
        if (insp.Status != InspectionStatus.Approved && insp.Status != InspectionStatus.CertificateIssued)
            throw new InvalidOperationException("Inspection must be approved before generating a certificate.");

        var pdfBytes = await _pdf.GenerateCertificateAsync(cmd.InspectionId, cmd.CertTemplateId, ct);
        var hash     = Convert.ToHexString(SHA256.HashData(pdfBytes));
        var number   = await NextCertNumber(ct);
        using var stream = new MemoryStream(pdfBytes);
        var blobKey = await _blob.UploadAsync(stream, $"certificates/{number}.pdf", "application/pdf", ct);

        var cert = insp.Certificates.FirstOrDefault(c => !c.IsSuperseded);
        if (cert == null)
        {
            cert = new Certificate { InspectionId = insp.Id, CertificateTemplateId = cmd.CertTemplateId,
                OrganisationId = _user.OrgId!.Value, CertificateNumber = number, BlobKey = blobKey,
                DocumentHash = hash, IssuedAt = _clock.UtcNow, IssuedById = _user.Id!.Value };
            _db.Certificates.Add(cert);
        }
        else
        {
            await _versioning.SupersedeCurrentCertRevisionAsync(cert.Id, "Regenerated after edit", ct);
            cert.CertificateNumber = number; cert.BlobKey = blobKey;
            cert.DocumentHash = hash; cert.IssuedAt = _clock.UtcNow; cert.IssuedById = _user.Id!.Value;
        }
        var inspRev = await _versioning.SnapshotAsync(insp, RevisionTrigger.CertificateIssued, $"Certificate {number} generated", ct: ct);
        await _db.SaveChangesAsync(ct);
        await _versioning.NewCertRevisionAsync(cert, blobKey, hash, number, inspRev.Id, ct);
        insp.Status = InspectionStatus.CertificateIssued; inspRev.StatusAfter = InspectionStatus.CertificateIssued;
        await _db.SaveChangesAsync(ct);
        await _notify.PushAsync(insp.AssignedInspectorId, "Certificate issued", $"Certificate {number} for {insp.Asset.Name} is ready.", new { inspectionId = insp.Id }, ct);
        return Unit.Value;
    }

    private async Task<string> NextCertNumber(CancellationToken ct)
    {
        var year = _clock.UtcNow.Year;
        var count = await _db.Certificates.CountAsync(c => c.IssuedAt.Year == year, ct);
        return $"GB-{year}-{(count + 1):D5}";
    }
}

// ════════════════════════════════════════════════════════════════════════════
// SYNC
// ════════════════════════════════════════════════════════════════════════════

public record SyncPushCommand(SyncPushRequest Request) : IRequest<SyncPushResult>;
public record SyncPullQuery(DateTimeOffset Since) : IRequest<SyncPullResponse>;

public class SyncPushHandler : IRequestHandler<SyncPushCommand, SyncPushResult>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly IMediator _mediator;
    public SyncPushHandler(IAppDbContext db, ICurrentUser user, IClock clock, IMediator mediator)
    { _db = db; _user = user; _clock = clock; _mediator = mediator; }

    public async Task<SyncPushResult> Handle(SyncPushCommand cmd, CancellationToken ct)
    {
        int processed = 0, failed = 0;
        var conflicts = new List<SyncConflict>();

        foreach (var p in cmd.Request.Inspections)
        {
            try
            {
                var ex = await _db.Inspections.FirstOrDefaultAsync(i => i.SyncId == p.SyncId, ct);
                if (ex == null) { await _mediator.Send(new CreateInspectionCommand(new CreateInspectionRequest(p.AssetId, p.FormTemplateId, _user.Id!.Value, null, p.SyncId)), ct); processed++; }
                else if (ex.Status >= InspectionStatus.Approved) { conflicts.Add(new SyncConflict(p.SyncId, "Already approved.")); }
                else { if (p.LastModifiedAt > ex.LastModifiedAt) { ex.Outcome = p.Outcome; ex.GpsLat = p.GpsLat; ex.GpsLng = p.GpsLng; ex.InspectorNotes = p.InspectorNotes; ex.LastModifiedAt = p.LastModifiedAt; ex.StartedAt ??= p.StartedAt; } processed++; }
            }
            catch (Exception e) { conflicts.Add(new SyncConflict(p.SyncId, e.Message)); failed++; }
        }

        foreach (var rp in cmd.Request.Responses)
        {
            try
            {
                var insp = await _db.Inspections.Include(i => i.Responses).FirstOrDefaultAsync(i => i.SyncId == rp.InspectionSyncId, ct);
                if (insp == null) { failed++; continue; }
                if (insp.Status >= InspectionStatus.Approved) { conflicts.Add(new SyncConflict(rp.SyncId, "Parent approved.")); continue; }
                var ex = insp.Responses.FirstOrDefault(r => r.SyncId == rp.SyncId);
                if (ex == null) insp.Responses.Add(new InspectionResponse { InspectionId = insp.Id, FormFieldId = rp.FormFieldId, Value = rp.Value, Value2 = rp.Value2, DefectNotes = rp.DefectNotes, IsFlagged = rp.IsFlagged, SyncId = rp.SyncId, LastModifiedAt = rp.LastModifiedAt });
                else if (rp.LastModifiedAt > ex.LastModifiedAt) { ex.Value = rp.Value; ex.Value2 = rp.Value2; ex.DefectNotes = rp.DefectNotes; ex.IsFlagged = rp.IsFlagged; ex.LastModifiedAt = rp.LastModifiedAt; }
                processed++;
            }
            catch (Exception e) { conflicts.Add(new SyncConflict(rp.SyncId, e.Message)); failed++; }
        }
        await _db.SaveChangesAsync(ct);
        return new SyncPushResult(processed, failed, conflicts);
    }
}

// ════════════════════════════════════════════════════════════════════════════
// DASHBOARD
// ════════════════════════════════════════════════════════════════════════════

public record GetDashboardQuery : IRequest<DashboardDto>;

public class GetDashboardHandler : IRequestHandler<GetDashboardQuery, DashboardDto>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user; private readonly IClock _clock;
    public GetDashboardHandler(IAppDbContext db, ICurrentUser user, IClock clock) { _db = db; _user = user; _clock = clock; }

    public async Task<DashboardDto> Handle(GetDashboardQuery _, CancellationToken ct)
    {
        var orgId = _user.OrgId!.Value; var now = _clock.UtcNow;
        var mStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset);
        var totalAssets   = await _db.Assets.CountAsync(a => a.OrganisationId == orgId && a.IsActive, ct);
        var pendingApproval = await _db.Inspections.CountAsync(i => i.OrganisationId == orgId && i.Status == InspectionStatus.PendingReview, ct);
        var certsMonth    = await _db.Certificates.CountAsync(c => c.OrganisationId == orgId && c.IssuedAt >= mStart, ct);
        var thirtyOut     = now.AddDays(30);

        var expiring = await _db.Inspections
            .Where(i => i.OrganisationId == orgId && i.Status == InspectionStatus.CertificateIssued &&
                (i.Expiry6Monthly <= thirtyOut || i.Expiry12Monthly <= thirtyOut))
            .Include(i => i.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
            .OrderBy(i => i.Expiry6Monthly ?? i.Expiry12Monthly).Take(50).ToListAsync(ct);

        var dueMonth = expiring.Count(i => { var d = (i.Expiry6Monthly ?? i.Expiry12Monthly)!.Value; return d >= now && d < mStart.AddMonths(1); });
        var overdue  = expiring.Count(i => (i.Expiry6Monthly ?? i.Expiry12Monthly)!.Value < now);

        var alerts = expiring.Select(i => {
            var exp  = (i.Expiry6Monthly ?? i.Expiry12Monthly)!.Value;
            var days = (int)(exp - now).TotalDays;
            return new ExpiryAlertDto(i.AssetId, i.Asset.Name, i.Asset.Site.Client.Name, exp, days,
                days < 0 ? "danger" : days <= 7 ? "danger" : days <= 14 ? "warning" : "info");
        }).ToList();

        return new DashboardDto(totalAssets, dueMonth, overdue, pendingApproval, certsMonth, alerts);
    }
}

// ════════════════════════════════════════════════════════════════════════════
// ASSETS
// ════════════════════════════════════════════════════════════════════════════

public record GetAssetsQuery(Guid? ClientId) : IRequest<List<AssetDto>>;
public record GetAssetByQrQuery(string QrCode) : IRequest<AssetDto>;
public record CreateAssetCommand(CreateAssetRequest Request) : IRequest<Guid>;

public class GetAssetsHandler : IRequestHandler<GetAssetsQuery, List<AssetDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetAssetsHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<AssetDto>> Handle(GetAssetsQuery q, CancellationToken ct)
    {
        var query = _db.Assets.Where(a => a.OrganisationId == _user.OrgId && a.IsActive);
        if (q.ClientId.HasValue) query = query.Where(a => a.Site.Client.Id == q.ClientId);
        return await query.OrderBy(a => a.Name)
            .Select(a => new AssetDto(a.Id, a.SiteId, a.Site.Name, a.Site.ClientId, a.Site.Client.Name,
            a.AssetType, a.Name, a.Manufacturer, a.Model, a.SerialNumber, a.AssetFgNumber, a.SwlKg, a.QrCode,
            a.Inspections.Where(i => !i.IsDeleted && i.Status == InspectionStatus.CertificateIssued).OrderByDescending(i => i.CompletedAt).Select(i => i.CompletedAt).FirstOrDefault(),
            a.Inspections.Where(i => !i.IsDeleted && i.Status == InspectionStatus.CertificateIssued).OrderByDescending(i => i.CompletedAt).Select(i => i.Expiry6Monthly < i.Expiry12Monthly ? i.Expiry6Monthly : i.Expiry12Monthly).FirstOrDefault(),
            a.Inspections.Where(i => !i.IsDeleted).OrderByDescending(i => i.CreatedAt).Select(i => (InspectionStatus?)i.Status).FirstOrDefault()))
            .ToListAsync(ct);
    }
}

// Web-only paginated variant — keeps GetAssetsQuery (used by the mobile API
// and other internal callers that expect the full unpaged list) untouched.
public record GetAssetsPagedQuery(Guid? ClientId, int Page, int PageSize) : IRequest<PagedResult<AssetDto>>;

public class GetAssetsPagedHandler : IRequestHandler<GetAssetsPagedQuery, PagedResult<AssetDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetAssetsPagedHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<PagedResult<AssetDto>> Handle(GetAssetsPagedQuery q, CancellationToken ct)
    {
        var query = _db.Assets.Where(a => a.OrganisationId == _user.OrgId && a.IsActive);
        if (q.ClientId.HasValue) query = query.Where(a => a.Site.Client.Id == q.ClientId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(a => a.Name)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(a => new AssetDto(a.Id, a.SiteId, a.Site.Name, a.Site.ClientId, a.Site.Client.Name,
            a.AssetType, a.Name, a.Manufacturer, a.Model, a.SerialNumber, a.AssetFgNumber, a.SwlKg, a.QrCode,
            a.Inspections.Where(i => !i.IsDeleted && i.Status == InspectionStatus.CertificateIssued).OrderByDescending(i => i.CompletedAt).Select(i => i.CompletedAt).FirstOrDefault(),
            a.Inspections.Where(i => !i.IsDeleted && i.Status == InspectionStatus.CertificateIssued).OrderByDescending(i => i.CompletedAt).Select(i => i.Expiry6Monthly < i.Expiry12Monthly ? i.Expiry6Monthly : i.Expiry12Monthly).FirstOrDefault(),
            a.Inspections.Where(i => !i.IsDeleted).OrderByDescending(i => i.CreatedAt).Select(i => (InspectionStatus?)i.Status).FirstOrDefault()))
            .ToListAsync(ct);
        return new PagedResult<AssetDto>(items, q.Page, q.PageSize, total);
    }
}

public class GetAssetByQrHandler : IRequestHandler<GetAssetByQrQuery, AssetDto>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetAssetByQrHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<AssetDto> Handle(GetAssetByQrQuery q, CancellationToken ct)
    {
        var a = await _db.Assets.Include(x => x.Site).ThenInclude(s => s.Client).Include(x => x.Inspections)
            .FirstOrDefaultAsync(x => x.QrCode == q.QrCode && x.OrganisationId == _user.OrgId, ct)
            ?? throw new KeyNotFoundException($"No asset found for QR: {q.QrCode}");
        return new AssetDto(a.Id, a.SiteId, a.Site.Name, a.Site.ClientId, a.Site.Client.Name, a.AssetType, a.Name,
            a.Manufacturer, a.Model, a.SerialNumber, a.AssetFgNumber, a.SwlKg, a.QrCode, null, null, null);
    }
}

// ════════════════════════════════════════════════════════════════════════════
// CLIENTS
// ════════════════════════════════════════════════════════════════════════════

public record GetClientsQuery(string? Search = null) : IRequest<List<ClientListDto>>;
public record CreateClientCommand(CreateClientRequest Request) : IRequest<Guid>;

public class GetClientsHandler : IRequestHandler<GetClientsQuery, List<ClientListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetClientsHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<ClientListDto>> Handle(GetClientsQuery q, CancellationToken ct)
    {
        var query = _db.Clients.Where(c => c.OrganisationId == _user.OrgId && c.IsActive);
        if (!string.IsNullOrWhiteSpace(q.Search)) query = query.Where(c => c.Name.Contains(q.Search));
        return await query.OrderBy(c => c.Name)
            .Select(c => new ClientListDto(c.Id, c.Name, c.ContactPerson, c.ContactNumber, c.Industry,
            c.Sites.Count(s => !s.IsDeleted),
            c.Sites.Where(s => !s.IsDeleted).SelectMany(s => s.Assets.Where(a => !a.IsDeleted && a.IsActive)).Count(),
            c.Sites.Where(s => !s.IsDeleted).SelectMany(s => s.Assets.Where(a => !a.IsDeleted))
                .SelectMany(a => a.Inspections.Where(i => !i.IsDeleted))
                .Count(i => i.Status == InspectionStatus.PendingReview)))
            .ToListAsync(ct);
    }
}

// ════════════════════════════════════════════════════════════════════════════
// USERS
// ════════════════════════════════════════════════════════════════════════════

public record GetUsersQuery : IRequest<List<UserListDto>>;
public record CreateUserCommand(CreateUserRequest Request) : IRequest<Guid>;

public class GetUsersHandler : IRequestHandler<GetUsersQuery, List<UserListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetUsersHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<UserListDto>> Handle(GetUsersQuery _, CancellationToken ct) =>
        await _db.Users.Where(u => u.OrganisationId == _user.OrgId)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .Select(u => new UserListDto(u.Id, u.FirstName + " " + u.LastName, u.Email!,
                u.Role.ToString(), u.LmiNumber, u.IsActive, u.LastLoginAt))
            .ToListAsync(ct);
}

// Web-only paginated variant — keeps GetUsersQuery (used by the mobile API
// and other internal callers that expect the full unpaged list) untouched.
public record GetUsersPagedQuery(int Page, int PageSize) : IRequest<PagedResult<UserListDto>>;

public class GetUsersPagedHandler : IRequestHandler<GetUsersPagedQuery, PagedResult<UserListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetUsersPagedHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<PagedResult<UserListDto>> Handle(GetUsersPagedQuery q, CancellationToken ct)
    {
        var query = _db.Users.Where(u => u.OrganisationId == _user.OrgId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(u => new UserListDto(u.Id, u.FirstName + " " + u.LastName, u.Email!,
                u.Role.ToString(), u.LmiNumber, u.IsActive, u.LastLoginAt))
            .ToListAsync(ct);
        return new PagedResult<UserListDto>(items, q.Page, q.PageSize, total);
    }
}

public class CreateUserHandler : IRequestHandler<CreateUserCommand, Guid>
{
    private readonly UserManager<ApplicationUser> _users; private readonly ICurrentUser _user;
    public CreateUserHandler(UserManager<ApplicationUser> users, ICurrentUser user) { _users = users; _user = user; }

    public async Task<Guid> Handle(CreateUserCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var u = new ApplicationUser { UserName = r.Email.ToLower(), Email = r.Email.ToLower(),
            FirstName = r.FirstName, LastName = r.LastName, Role = r.Role, LmiNumber = r.LmiNumber,
            EcsaNumber = r.EcsaNumber, OrganisationId = _user.OrgId!.Value, IsActive = true, EmailConfirmed = true };
        var result = await _users.CreateAsync(u, r.Password);
        if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        return u.Id;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// WORK ORDERS
// ════════════════════════════════════════════════════════════════════════════

public record GetWorkOrdersQuery(bool? Completed = null) : IRequest<List<WorkOrderListDto>>;
public record CreateWorkOrderCommand(CreateWorkOrderRequest Request) : IRequest<Guid>;
public record CancelWorkOrderCommand(Guid Id) : IRequest<Unit>;

public class GetWorkOrdersHandler : IRequestHandler<GetWorkOrdersQuery, List<WorkOrderListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetWorkOrdersHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<WorkOrderListDto>> Handle(GetWorkOrdersQuery q, CancellationToken ct)
    {
        var query = _db.WorkOrders.Where(w => w.OrganisationId == _user.OrgId);
        if (_user.Role is "Inspector" or "Technician") query = query.Where(w => w.AssignedToId == _user.Id);
        if (q.Completed.HasValue) query = query.Where(w => w.IsCompleted == q.Completed);
        return await query.OrderByDescending(w => w.ScheduledDate)
            .Select(w => new WorkOrderListDto(w.Id, w.Reference, w.Client.Name, w.Site != null ? w.Site.Name : null,
                w.AssignedTo.FirstName + " " + w.AssignedTo.LastName, w.ScheduledDate, w.IsCompleted, w.IsCancelled,
                w.Inspections.Count, w.Inspections.Count(i => i.Status == InspectionStatus.CertificateIssued || i.Status == InspectionStatus.Approved)))
            .ToListAsync(ct);
    }
}

public class CancelWorkOrderHandler : IRequestHandler<CancelWorkOrderCommand, Unit>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public CancelWorkOrderHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<Unit> Handle(CancelWorkOrderCommand cmd, CancellationToken ct)
    {
        var wo = await _db.WorkOrders.FirstOrDefaultAsync(w => w.Id == cmd.Id && w.OrganisationId == _user.OrgId, ct)
            ?? throw new KeyNotFoundException($"Work order {cmd.Id} not found.");
        if (!wo.IsCompleted && !wo.IsCancelled) wo.IsCancelled = true;
        await _db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public class CreateWorkOrderHandler : IRequestHandler<CreateWorkOrderCommand, Guid>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    private readonly IClock _clock; private readonly INotifier _notify;
    public CreateWorkOrderHandler(IAppDbContext db, ICurrentUser user, IClock clock, INotifier notify)
    { _db = db; _user = user; _clock = clock; _notify = notify; }

    public async Task<Guid> Handle(CreateWorkOrderCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var year = _clock.UtcNow.Year;
        var count = await _db.WorkOrders.CountAsync(w => w.OrganisationId == _user.OrgId && w.CreatedAt.Year == year, ct);
        var wo = new WorkOrder { OrganisationId = _user.OrgId!.Value, Reference = $"WO-{year}-{(count+1):D4}",
            ClientId = r.ClientId, SiteId = r.SiteId, AssignedToId = r.AssignedToId,
            ScheduledDate = r.ScheduledDate, Notes = r.Notes };
        foreach (var assetId in r.AssetIds)
            wo.Inspections.Add(new Inspection { AssetId = assetId, FormTemplateId = r.TemplateId,
                TemplateVersion = 1, AssignedInspectorId = r.AssignedToId,
                OrganisationId = _user.OrgId!.Value, SyncId = Guid.NewGuid() });
        _db.WorkOrders.Add(wo);
        await _db.SaveChangesAsync(ct);
        await _notify.PushAsync(r.AssignedToId, $"New work order: {wo.Reference}",
            $"Scheduled for {r.ScheduledDate:dd MMM yyyy} — {wo.Inspections.Count} inspection(s)",
            new { workOrderId = wo.Id }, ct);
        return wo.Id;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// SITES
// ════════════════════════════════════════════════════════════════════════════

public record GetAllSitesQuery : IRequest<List<SiteListDto>>;
public record GetSitesByClientQuery(Guid ClientId) : IRequest<List<SiteListDto>>;

public class GetAllSitesHandler : IRequestHandler<GetAllSitesQuery, List<SiteListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetAllSitesHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<SiteListDto>> Handle(GetAllSitesQuery _, CancellationToken ct) =>
        await _db.Sites.Where(s => s.OrganisationId == _user.OrgId)
            .OrderBy(s => s.Client.Name).ThenBy(s => s.Name)
            .Select(s => new SiteListDto(s.Id, s.ClientId, s.Client.Name, s.Name))
            .ToListAsync(ct);
}

public class GetSitesByClientHandler : IRequestHandler<GetSitesByClientQuery, List<SiteListDto>>
{
    private readonly IAppDbContext _db; private readonly ICurrentUser _user;
    public GetSitesByClientHandler(IAppDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<List<SiteListDto>> Handle(GetSitesByClientQuery q, CancellationToken ct) =>
        await _db.Sites.Where(s => s.ClientId == q.ClientId && s.OrganisationId == _user.OrgId)
            .OrderBy(s => s.Name)
            .Select(s => new SiteListDto(s.Id, s.ClientId, s.Client.Name, s.Name))
            .ToListAsync(ct);
}

// ════════════════════════════════════════════════════════════════════════════
// ASSET ADMIN
// ════════════════════════════════════════════════════════════════════════════

public record GetAssetForEditQuery(Guid Id) : IRequest<AssetEditDto>;
public record UpdateAssetCommand(Guid AssetId, UpdateAssetRequest Request) : IRequest<Unit>;

public class GetAssetForEditHandler : IRequestHandler<GetAssetForEditQuery, AssetEditDto>
{
    private readonly IAppDbContext _db;
    public GetAssetForEditHandler(IAppDbContext db) => _db = db;

    public async Task<AssetEditDto> Handle(GetAssetForEditQuery q, CancellationToken ct)
    {
        var a = await _db.Assets.Include(x => x.Site).ThenInclude(s => s.Client)
            .FirstOrDefaultAsync(x => x.Id == q.Id, ct)
            ?? throw new KeyNotFoundException($"Asset {q.Id} not found.");
        return new AssetEditDto(a.Id, a.SiteId, a.Site.Name, a.Site.ClientId, a.Site.Client.Name,
            a.AssetType, a.Name, a.Manufacturer, a.Model, a.YearOfManufacture,
            a.SerialNumber, a.AssetFgNumber, a.SwlKg, a.RopeDiaMm, a.ReevingFalls, a.IsActive);
    }
}

public class UpdateAssetHandler : IRequestHandler<UpdateAssetCommand, Unit>
{
    private readonly IAppDbContext _db;
    public UpdateAssetHandler(IAppDbContext db) => _db = db;

    public async Task<Unit> Handle(UpdateAssetCommand cmd, CancellationToken ct)
    {
        var a = await _db.Assets.FindAsync([cmd.AssetId], ct)
            ?? throw new KeyNotFoundException($"Asset {cmd.AssetId} not found.");
        var r = cmd.Request;
        a.Name = r.Name; a.AssetType = r.AssetType;
        a.Manufacturer = r.Manufacturer; a.Model = r.Model;
        a.YearOfManufacture = r.YearOfManufacture;
        a.SerialNumber = r.SerialNumber; a.AssetFgNumber = r.AssetFgNumber;
        a.SwlKg = r.SwlKg; a.RopeDiaMm = r.RopeDiaMm;
        a.ReevingFalls = r.ReevingFalls; a.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// USER ADMIN
// ════════════════════════════════════════════════════════════════════════════

public record UpdateUserCommand(Guid UserId, UpdateUserRequest Request) : IRequest<Unit>;

public class UpdateUserHandler : IRequestHandler<UpdateUserCommand, Unit>
{
    private readonly UserManager<ApplicationUser> _users;
    public UpdateUserHandler(UserManager<ApplicationUser> users) => _users = users;

    public async Task<Unit> Handle(UpdateUserCommand cmd, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(cmd.UserId.ToString())
            ?? throw new KeyNotFoundException($"User {cmd.UserId} not found.");
        var r = cmd.Request;
        user.FirstName = r.FirstName;
        user.LastName  = r.LastName;
        user.Role      = r.Role;
        user.LmiNumber = r.LmiNumber;
        user.IsActive  = r.IsActive;
        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        return Unit.Value;
    }
}
