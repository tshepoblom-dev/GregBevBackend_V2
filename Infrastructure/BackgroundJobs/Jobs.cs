using Gregbev.Application.Interfaces;
using Gregbev.Domain.Enums;
using Gregbev.Infrastructure.Persistence;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gregbev.Infrastructure.BackgroundJobs;

public static class JobRegistry
{
    public static void Register(IRecurringJobManager jobs)
    {
        jobs.AddOrUpdate<ExpiryAlertJob>("expiry-alerts",      j => j.RunAsync(CancellationToken.None), "0 6 * * *");
        jobs.AddOrUpdate<SyncRetryJob>  ("sync-retry",         j => j.RunAsync(CancellationToken.None), "*/15 * * * *");
        jobs.AddOrUpdate<WeeklyReportJob>("weekly-report",     j => j.RunAsync(CancellationToken.None), "0 7 * * 1");
    }
}

public class ExpiryAlertJob
{
    private readonly AppDbContext _db;
    private readonly INotifier _notify;
    private readonly IClock _clock;
    private readonly ILogger<ExpiryAlertJob> _log;

    public ExpiryAlertJob(AppDbContext db, INotifier notify, IClock clock, ILogger<ExpiryAlertJob> log)
    { _db = db; _notify = notify; _clock = clock; _log = log; }

    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        foreach (var days in new[] { 30, 14, 7, 1 })
        {
            var windowStart = now.AddDays(days - 1);
            var windowEnd   = now.AddDays(days);

            var expiring = await _db.Inspections
                .Where(i => i.Status == InspectionStatus.CertificateIssued &&
                    ((i.Expiry6Monthly  >= windowStart && i.Expiry6Monthly  < windowEnd) ||
                     (i.Expiry12Monthly >= windowStart && i.Expiry12Monthly < windowEnd)))
                .Include(i => i.Asset).ThenInclude(a => a.Site).ThenInclude(s => s.Client)
                .Include(i => i.AssignedInspector)
                .ToListAsync(ct);

            foreach (var insp in expiring)
            {
                var exp = new[] { insp.Expiry6Monthly, insp.Expiry12Monthly }
                    .Where(d => d.HasValue && d.Value >= windowStart && d.Value < windowEnd)
                    .Min()!.Value;

                var subject = days == 1
                    ? $"⚠ URGENT: Certificate expires TOMORROW — {insp.Asset.Name}"
                    : $"Inspection expiry in {days} days — {insp.Asset.Name}";

                var body = $"""
                    <h2>Inspection Certificate Expiry Notice</h2>
                    <p>The certificate for <strong>{insp.Asset.Name}</strong> ({insp.Asset.Site.Client.Name})
                    expires in <strong>{days} day{(days > 1 ? "s" : "")}</strong> on {exp:dd MMM yyyy}.</p>
                    <p>Inspector: {insp.AssignedInspector.FullName}</p>
                    """;

                if (!string.IsNullOrWhiteSpace(insp.Asset.Site.Client.Email))
                    await _notify.EmailAsync(insp.Asset.Site.Client.Email, subject, body, ct);

                await _notify.PushAsync(insp.AssignedInspectorId,
                    $"Certificate expires in {days}d", $"{insp.Asset.Name} — {insp.Asset.Site.Client.Name}",
                    new { inspectionId = insp.Id }, ct);

                _log.LogInformation("Expiry alert sent: {Asset} in {Days}d", insp.Asset.Name, days);
            }
        }
    }
}

public class SyncRetryJob
{
    private readonly AppDbContext _db;
    private readonly ILogger<SyncRetryJob> _log;
    public SyncRetryJob(AppDbContext db, ILogger<SyncRetryJob> log) { _db = db; _log = log; }

    public async Task RunAsync(CancellationToken ct)
    {
        var stuck = await _db.SyncQueueEntries
            .Where(e => !e.IsProcessed && e.Attempts < 5 && e.CreatedAt < DateTimeOffset.UtcNow.AddMinutes(-30))
            .ToListAsync(ct);

        if (!stuck.Any()) return;
        foreach (var e in stuck)
        {
            e.Attempts++;
            if (e.Attempts >= 5) e.ProcessingError = "Max retries reached.";
        }
        await _db.SaveChangesAsync(ct);
        _log.LogWarning("Sync retry: {Count} stuck entries updated", stuck.Count);
    }
}

public class WeeklyReportJob
{
    private readonly AppDbContext _db;
    private readonly INotifier _notify;
    private readonly IClock _clock;
    private readonly ILogger<WeeklyReportJob> _log;
    public WeeklyReportJob(AppDbContext db, INotifier notify, IClock clock, ILogger<WeeklyReportJob> log)
    { _db = db; _notify = notify; _clock = clock; _log = log; }

    public async Task RunAsync(CancellationToken ct)
    {
        var now       = _clock.UtcNow;
        var weekStart = now.AddDays(-7);
        var managers  = await _db.Users
            .Where(u => u.Role == UserRole.Manager || u.Role == UserRole.SuperAdmin)
            .ToListAsync(ct);

        foreach (var orgGroup in managers.GroupBy(m => m.OrganisationId))
        {
            var orgId = orgGroup.Key;
            var certsIssued   = await _db.Certificates.CountAsync(c => c.OrganisationId == orgId && c.IssuedAt >= weekStart, ct);
            var inspCompleted = await _db.Inspections.CountAsync(i => i.OrganisationId == orgId && i.CompletedAt >= weekStart, ct);
            var overdue       = await _db.Inspections.CountAsync(i => i.OrganisationId == orgId && i.Status == InspectionStatus.CertificateIssued && (i.Expiry6Monthly < now || i.Expiry12Monthly < now), ct);
            var pending       = await _db.Inspections.CountAsync(i => i.OrganisationId == orgId && i.Status == InspectionStatus.PendingReview, ct);

            var body = $"""
                <h2>Weekly Compliance Summary — {now:dd MMM yyyy}</h2>
                <table border="1" cellpadding="8" style="border-collapse:collapse">
                  <tr><th>Metric</th><th>Count</th></tr>
                  <tr><td>Inspections completed this week</td><td>{inspCompleted}</td></tr>
                  <tr><td>Certificates issued this week</td><td>{certsIssued}</td></tr>
                  <tr><td style="color:orange">Pending approvals</td><td style="color:orange;font-weight:bold">{pending}</td></tr>
                  <tr><td style="color:red">Overdue certificates</td><td style="color:red;font-weight:bold">{overdue}</td></tr>
                </table>
                """;

            foreach (var mgr in orgGroup)
                if (!string.IsNullOrWhiteSpace(mgr.Email))
                    await _notify.EmailAsync(mgr.Email, "Weekly Compliance Report — Gregbev", body, ct);
        }
        _log.LogInformation("Weekly reports sent for {Count} organisations", managers.GroupBy(m => m.OrganisationId).Count());
    }
}
