using System.Text.Json;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Gregbev.Application.Common.Services;

public class VersioningService : IVersioningService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public VersioningService(IAppDbContext db, ICurrentUser user, IClock clock)
    { _db = db; _user = user; _clock = clock; }

    public async Task<InspectionRevision> SnapshotAsync(
        Inspection inspection, RevisionTrigger trigger,
        string reason, string? notes = null, Guid? deviceSyncId = null,
        CancellationToken ct = default)
    {
        var responses = await _db.InspectionResponses
            .Where(r => r.InspectionId == inspection.Id)
            .Include(r => r.FormField)
            .ToListAsync(ct);

        var snapshot = responses.Select(r => new
        {
            r.FormFieldId,
            Label    = r.FormField?.Label ?? "",
            Type     = r.FormField?.FieldType.ToString() ?? "",
            r.Value, r.Value2, r.IsFlagged, r.DefectNotes, r.MediaAttachmentsJson
        });

        var lastRev = await _db.InspectionRevisions
            .Where(r => r.InspectionId == inspection.Id)
            .MaxAsync(r => (int?)r.RevisionNumber, ct) ?? 0;

        var rev = new InspectionRevision
        {
            InspectionId          = inspection.Id,
            RevisionNumber        = lastRev + 1,
            StatusBefore          = inspection.Status,
            StatusAfter           = inspection.Status,
            OutcomeBefore         = inspection.Outcome,
            OutcomeAfter          = inspection.Outcome,
            Trigger               = trigger,
            ChangeReason          = reason,
            EditNotes             = notes,
            ChangedById           = _user.Id ?? inspection.AssignedInspectorId,
            ChangedAt             = _clock.UtcNow,
            ResponsesSnapshotJson = JsonSerializer.Serialize(snapshot),
            DeviceSyncId          = deviceSyncId,
        };
        _db.InspectionRevisions.Add(rev);
        return rev;
    }

    public async Task RecordDiffsAsync(
        InspectionRevision revision,
        IEnumerable<(InspectionResponse r, string? oldVal, string? oldVal2, bool? oldFlag, string? oldDefect)> changes,
        CancellationToken ct = default)
    {
        foreach (var (resp, ov, ov2, of, od) in changes)
        {
            if (resp.Value == ov && resp.Value2 == ov2
                && resp.IsFlagged == (of ?? false) && resp.DefectNotes == od)
                continue;

            _db.ResponseRevisions.Add(new ResponseRevision
            {
                ResponseId           = resp.Id,
                InspectionRevisionId = revision.Id,
                ValueBefore          = ov,    ValueAfter       = resp.Value,
                Value2Before         = ov2,   Value2After      = resp.Value2,
                IsFlaggedBefore      = of,    IsFlaggedAfter   = resp.IsFlagged,
                DefectNotesBefore    = od,    DefectNotesAfter = resp.DefectNotes,
            });
        }
        await Task.CompletedTask;
    }

    public async Task<CertificateRevision> NewCertRevisionAsync(
        Certificate cert, string blobKey, string hash, string number,
        Guid? inspRevisionId = null, CancellationToken ct = default)
    {
        var lastVer = await _db.CertificateRevisions
            .Where(r => r.CertificateId == cert.Id)
            .MaxAsync(r => (int?)r.Version, ct) ?? 0;

        var rev = new CertificateRevision
        {
            CertificateId        = cert.Id,
            Version              = lastVer + 1,
            BlobKey              = blobKey,
            DocumentHash         = hash,
            CertificateNumber    = number,
            IsCurrent            = true,
            IssuedById           = _user.Id!.Value,
            IssuedAt             = _clock.UtcNow,
            InspectionRevisionId = inspRevisionId,
        };
        _db.CertificateRevisions.Add(rev);
        return rev;
    }

    public async Task SupersedeCurrentCertRevisionAsync(
        Guid certId, string reason, CancellationToken ct = default)
    {
        var current = await _db.CertificateRevisions
            .Where(r => r.CertificateId == certId && r.IsCurrent)
            .ToListAsync(ct);
        foreach (var r in current)
        {
            r.IsCurrent       = false;
            r.SupersededAt    = _clock.UtcNow;
            r.SupersededById  = _user.Id;
            r.SupersededReason = reason;
        }
    }
}
