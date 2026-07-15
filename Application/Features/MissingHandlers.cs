using System.Text.Json;
using Gregbev.Application.DTOs;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Gregbev.Application.Features;

// ─── Auth: Revoke refresh token ───────────────────────────────────────────

public class RevokeTokenHandler : IRequestHandler<RevokeTokenCommand, Unit>
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public RevokeTokenHandler(IAppDbContext db, IClock clock)
    { _db = db; _clock = clock; }

    public async Task<Unit> Handle(RevokeTokenCommand cmd, CancellationToken ct)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(
            sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(cmd.Token)));

        var token = await _db.RefreshTokens
            .FirstOrDefaultAsync(r => r.TokenHash == hash, ct);

        if (token != null)
        {
            token.IsRevoked     = true;
            token.RevokedReason = "Explicit revoke (logout)";
            await _db.SaveChangesAsync(ct);
        }

        return Unit.Value;
    }
}

// ─── Revision snapshot ────────────────────────────────────────────────────
// Reconstructs the inspection as it looked at a specific revision number
// by deserialising the stored ResponsesSnapshotJson.

public class GetRevisionSnapshotHandler
    : IRequestHandler<GetRevisionSnapshotQuery, InspectionDetailDto>
{
    private readonly IAppDbContext _db;

    public GetRevisionSnapshotHandler(IAppDbContext db) => _db = db;

    public async Task<InspectionDetailDto> Handle(
        GetRevisionSnapshotQuery q, CancellationToken ct)
    {
        var revision = await _db.InspectionRevisions
            .Include(r => r.ChangedBy)
            .Include(r => r.Inspection)
                .ThenInclude(i => i.Asset)
                    .ThenInclude(a => a.Site)
                        .ThenInclude(s => s.Client)
            .Include(r => r.Inspection)
                .ThenInclude(i => i.AssignedInspector)
            .Include(r => r.Inspection)
                .ThenInclude(i => i.FormTemplate)
            .Where(r => r.InspectionId == q.InspectionId
                        && r.RevisionNumber == q.RevisionNumber)
            .FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException(
                $"Revision {q.RevisionNumber} not found for inspection {q.InspectionId}.");

        var i = revision.Inspection;

        var assetDto = new AssetDto(
            i.Asset.Id, i.Asset.SiteId, i.Asset.Site.Name,
            i.Asset.Site.ClientId, i.Asset.Site.Client.Name, i.Asset.AssetType, i.Asset.Name,
            i.Asset.Manufacturer, i.Asset.Model, i.Asset.SerialNumber,
            i.Asset.AssetFgNumber, i.Asset.SwlKg, i.Asset.QrCode,
            null, null, null);

        // Reconstruct responses from the snapshot JSON
        var snapshots = new List<SnapshotEntry>();
        try
        {
            snapshots = JsonSerializer.Deserialize<List<SnapshotEntry>>(
                revision.ResponsesSnapshotJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? [];
        }
        catch { /* malformed snapshot — return empty responses */ }

        var responseDtos = snapshots.Select(s => new ResponseDto(
            Guid.Empty,
            s.FieldId,
            s.FieldLabel,
            Enum.TryParse<FieldType>(s.FieldType, out var ft) ? ft : FieldType.Text,
            s.Value,
            s.Value2,
            s.DefectNotes,
            s.IsFlagged,
            new List<string>()
        )).ToList();

        return new InspectionDetailDto(
            i.Id, i.AssetId, assetDto,
            i.FormTemplateId, i.FormTemplate.Name,
            revision.RevisionNumber,
            i.AssignedInspectorId,
            i.AssignedInspector.FullName,
            i.AssignedInspector.LmiNumber,
            revision.StatusAfter,
            revision.OutcomeAfter,
            i.StartedAt, i.CompletedAt,
            i.GpsLat, i.GpsLng,
            i.InspectorNotes,
            null, null,          // expiry dates not relevant for a snapshot
            responseDtos,
            new List<CertSummaryDto>());
    }

    // Matches the anonymous object serialised in VersioningService.SnapshotAsync
    private sealed record SnapshotEntry(
        Guid FieldId,
        string FieldLabel,
        string FieldType,
        string? Value,
        string? Value2,
        bool IsFlagged,
        string? DefectNotes,
        string? MediaAttachmentsJson);
}

// ─── Certificate signed URL ───────────────────────────────────────────────

public class GetCertUrlHandler : IRequestHandler<GetCertUrlQuery, string>
{
    private readonly IAppDbContext _db;
    private readonly IBlobStorage _blob;

    public GetCertUrlHandler(IAppDbContext db, IBlobStorage blob)
    { _db = db; _blob = blob; }

    public async Task<string> Handle(GetCertUrlQuery q, CancellationToken ct)
    {
        var cert = await _db.Certificates
            .Where(c => c.InspectionId == q.InspectionId && !c.IsSuperseded)
            .OrderByDescending(c => c.IssuedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException(
                "No active certificate found for this inspection.");

        return await _blob.SignedUrlAsync(cert.BlobKey, TimeSpan.FromHours(1), ct);
    }
}

// ─── Sync Pull ────────────────────────────────────────────────────────────
// Returns changed records since the given timestamp, scoped to the
// calling inspector's assigned work.

public class SyncPullHandler : IRequestHandler<SyncPullQuery, SyncPullResponse>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public SyncPullHandler(IAppDbContext db, ICurrentUser user, IClock clock)
    { _db = db; _user = user; _clock = clock; }

    public async Task<SyncPullResponse> Handle(
        SyncPullQuery q, CancellationToken ct)
    {
        var orgId  = _user.OrgId!.Value;
        var userId = _user.Id!.Value;
        var since  = q.Since;

        // Templates updated since last pull
        var templates = await _db.FormTemplates
            .Include(t => t.Sections.OrderBy(s => s.SortOrder))
                .ThenInclude(s => s.Fields.OrderBy(f => f.SortOrder))
            .Where(t => t.OrganisationId == orgId
                        && t.Status == TemplateStatus.Active
                        && t.UpdatedAt > since)
            .ToListAsync(ct);

        var templateDtos = templates
            .Select(GetTemplateDetailHandler.Map)
            .ToList();

        // Assets updated since last pull (accessible to this user)
        var assets = await _db.Assets
            .Include(a => a.Site).ThenInclude(s => s.Client)
            .Include(a => a.Inspections)
            .Where(a => a.OrganisationId == orgId
                        && a.IsActive
                        && a.UpdatedAt > since)
            .ToListAsync(ct);

        var assetDtos = assets.Select(a => new AssetDto(
            a.Id, a.SiteId, a.Site.Name, a.Site.ClientId, a.Site.Client.Name,
            a.AssetType, a.Name, a.Manufacturer, a.Model,
            a.SerialNumber, a.AssetFgNumber, a.SwlKg, a.QrCode,
            a.Inspections
                .Where(i => i.Status == InspectionStatus.CertificateIssued)
                .OrderByDescending(i => i.CompletedAt)
                .Select(i => i.CompletedAt)
                .FirstOrDefault(),
            null, null)).ToList();

        // Inspector's own inspections updated since last pull
        // Managers receive all org inspections; inspectors only their own
        var inspQuery = _db.Inspections
            .Include(i => i.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
            .Include(i => i.AssignedInspector)
            .Include(i => i.FormTemplate)
            .Include(i => i.Responses).ThenInclude(r => r.FormField)
                .ThenInclude(f => f.FormSection)
            .Include(i => i.Certificates)
            .Where(i => i.OrganisationId == orgId
                        && i.UpdatedAt > since
                        && !i.IsDeleted);

        if (_user.Role is "Inspector" or "Technician")
            inspQuery = inspQuery.Where(i => i.AssignedInspectorId == userId);

        var inspections = await inspQuery.Take(200).ToListAsync(ct);

        // Convert inspections to detail DTOs (without signed media URLs for perf)
        var inspDtos = inspections.Select(i =>
        {
            var assetDto = new AssetDto(
                i.Asset.Id, i.Asset.SiteId, i.Asset.Site.Name,
                i.Asset.Site.ClientId, i.Asset.Site.Client.Name, i.Asset.AssetType, i.Asset.Name,
                i.Asset.Manufacturer, i.Asset.Model, i.Asset.SerialNumber,
                i.Asset.AssetFgNumber, i.Asset.SwlKg, i.Asset.QrCode,
                null, null, null);

            var responses = new List<ResponseDto>();
            foreach (var section in i.Responses
                .Where(r => r.FormField?.FormSection != null)
                .GroupBy(r => r.FormField!.FormSection)
                .OrderBy(g => g.Key?.SortOrder ?? 0))
            {
                responses.Add(new ResponseDto(Guid.Empty, Guid.Empty,
                    section.Key?.Title ?? "", FieldType.Header,
                    null, null, null, false, []));
                foreach (var r in section.OrderBy(r => r.FormField?.SortOrder ?? 0))
                    responses.Add(new ResponseDto(r.Id, r.FormFieldId,
                        r.FormField?.Label ?? "", r.FormField?.FieldType ?? FieldType.Text,
                        r.Value, r.Value2, r.DefectNotes, r.IsFlagged, []));
            }

            return new InspectionDetailDto(
                i.Id, i.AssetId, assetDto,
                i.FormTemplateId, i.FormTemplate.Name, i.TemplateVersion,
                i.AssignedInspectorId, i.AssignedInspector.FullName,
                i.AssignedInspector.LmiNumber,
                i.Status, i.Outcome,
                i.StartedAt, i.CompletedAt,
                i.GpsLat, i.GpsLng, i.InspectorNotes,
                i.Expiry6Monthly, i.Expiry12Monthly,
                responses, []);
        }).ToList();

        return new SyncPullResponse(
            PulledAt:            _clock.UtcNow,
            UpdatedInspections:  inspDtos,
            UpdatedTemplates:    templateDtos,
            UpdatedAssets:       assetDtos);
    }
}

// ─── Create Asset ─────────────────────────────────────────────────────────

public class CreateAssetHandler : IRequestHandler<CreateAssetCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _user;

    public CreateAssetHandler(IAppDbContext db, ICurrentUser user)
    { _db = db; _user = user; }

    public async Task<Guid> Handle(CreateAssetCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var asset = new Asset
        {
            OrganisationId = _user.OrgId!.Value,
            SiteId         = r.SiteId,
            AssetType      = r.AssetType,
            Name           = r.Name,
            Manufacturer   = r.Manufacturer,
            Model          = r.Model,
            SerialNumber   = r.SerialNumber,
            AssetFgNumber  = r.AssetFgNumber,
            SwlKg          = r.SwlKg,
            RopeDiaMm      = r.RopeDiaMm,
            ReevingFalls   = r.ReevingFalls,
            QrCode         = Guid.NewGuid().ToString("N")[..12].ToUpper(),
        };
        _db.Assets.Add(asset);
        await _db.SaveChangesAsync(ct);
        return asset.Id;
    }
}

// ─── Create Client ────────────────────────────────────────────────────────

public class CreateClientHandler : IRequestHandler<CreateClientCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _user;

    public CreateClientHandler(IAppDbContext db, ICurrentUser user)
    { _db = db; _user = user; }

    public async Task<Guid> Handle(CreateClientCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var client = new Client
        {
            OrganisationId = _user.OrgId!.Value,
            Name           = r.Name,
            ContactPerson  = r.ContactPerson,
            ContactNumber  = r.ContactNumber,
            Email          = r.Email,
            Address        = r.Address,
            Industry       = r.Industry,
        };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync(ct);
        return client.Id;
    }
}
