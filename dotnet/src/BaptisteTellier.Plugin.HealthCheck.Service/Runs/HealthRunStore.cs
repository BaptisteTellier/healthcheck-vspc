using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaptisteTellier.Plugin.HealthCheck.Analysis;
using BaptisteTellier.Plugin.HealthCheck.Vspc;
using Microsoft.EntityFrameworkCore;

namespace BaptisteTellier.Plugin.HealthCheck.Runs;

/// <summary>The last run of a server, and the last one that gave a report. They differ after a failure.</summary>
public sealed record ServerRuns(HealthRun Latest, HealthRun? LatestCompleted);

public sealed class HealthRunStore
{
    private const int MaxErrorLength = 1000;

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly IDbContextFactory<HealthDbContext> _contexts;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _creating = new(1, 1);

    public HealthRunStore(IDbContextFactory<HealthDbContext> contexts, TimeProvider clock)
    {
        _contexts = contexts;
        _clock = clock;
    }

    /// <summary>Queues a run for each server that has none in progress, and returns the new runs.</summary>
    public async Task<IReadOnlyList<HealthRun>> QueueAsync(IReadOnlyCollection<ManagedBackupServer> servers, RunTrigger trigger, CancellationToken ct)
    {
        // One caller at a time: two clicks must not queue the same server twice.
        await _creating.WaitAsync(ct);
        try
        {
            await using var db = await _contexts.CreateDbContextAsync(ct);
            var busy = (await db.Runs.AsNoTracking()
                .Where(run => run.State == RunState.Queued || run.State == RunState.Running)
                .Select(run => run.BackupServerUid)
                .ToListAsync(ct)).ToHashSet();

            var now = _clock.GetUtcNow();
            var runs = servers.Where(server => busy.Add(server.Uid)).Select(server => new HealthRun
            {
                Id = Guid.NewGuid(),
                BackupServerUid = server.Uid,
                AgentUid = server.AgentUid,
                OrganizationUid = server.OrganizationUid,
                ServerName = server.Name,
                CompanyName = server.CompanyName,
                Trigger = trigger,
                CreatedAt = now,
                State = RunState.Queued,
            }).ToList();

            db.Runs.AddRange(runs);
            await db.SaveChangesAsync(ct);
            return runs;
        }
        finally
        {
            _creating.Release();
        }
    }

    public async Task MarkRunningAsync(HealthRun run, CancellationToken ct)
    {
        run.State = RunState.Running;
        await using var db = await _contexts.CreateDbContextAsync(ct);
        await db.Runs.Where(item => item.Id == run.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.State, RunState.Running), ct);
    }

    public async Task CompleteAsync(HealthRun run, HealthReport report, int keep, CancellationToken ct)
    {
        run.State = RunState.Completed;
        run.FinishedAt = _clock.GetUtcNow();
        run.Score = report.Score;
        run.Criticals = report.Count(Severity.Critical);
        run.Warnings = report.Count(Severity.Warning);
        run.Infos = report.Count(Severity.Info);
        run.Jobs = report.Metrics.Jobs;
        run.FailedJobs = report.Metrics.FailedJobs;
        run.SessionSuccessPercent = report.Metrics.SessionSuccessPercent;
        run.CapacityGb = report.Metrics.CapacityGb;
        run.FreeGb = report.Metrics.FreeGb;
        run.LicenseUsedPercent = report.Metrics.LicenseUsedPercent;
        run.LicenseDaysLeft = report.Metrics.LicenseDaysLeft;
        run.CompliancePercent = report.Metrics.CompliancePercent;

        await using var db = await _contexts.CreateDbContextAsync(ct);
        db.Runs.Update(run);
        var titles = report.Checks.ToDictionary(check => check.Id, check => check.Title);
        db.Findings.AddRange(report.Findings.Select(finding => new HealthRunFinding
        {
            RunId = run.Id,
            CheckId = finding.Id,
            CheckTitle = titles[finding.Id],
            Critical = finding.Severity == Severity.Critical,
            Warning = finding.Severity == Severity.Warning,
        }));
        db.Reports.Add(new HealthRunReport { RunId = run.Id, Content = Pack(report) });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await PruneAsync(db, run.BackupServerUid, keep, ct);
    }

    public async Task FailAsync(HealthRun run, string error, int keep, CancellationToken ct)
    {
        run.State = RunState.Failed;
        run.FinishedAt = _clock.GetUtcNow();
        run.Error = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;

        await using var db = await _contexts.CreateDbContextAsync(ct);
        db.Runs.Update(run);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await PruneAsync(db, run.BackupServerUid, keep, ct);
    }

    /// <summary>A run that was open when the service stopped will never end. Called once, at start.</summary>
    public async Task<int> FailInterruptedAsync(CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        DateTimeOffset? now = _clock.GetUtcNow();
        return await db.Runs
            .Where(run => run.State == RunState.Queued || run.State == RunState.Running)
            .ExecuteUpdateAsync(
                set => set.SetProperty(run => run.State, RunState.Failed)
                    .SetProperty(run => run.FinishedAt, now)
                    .SetProperty(run => run.Error, "The plugin service stopped during the health check."),
                ct);
    }

    public async Task<IReadOnlyDictionary<Guid, ServerRuns>> LatestAsync(CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var latest = await db.Runs.AsNoTracking()
            .Where(run => !db.Runs.Any(other => other.BackupServerUid == run.BackupServerUid && other.CreatedAt > run.CreatedAt))
            .ToListAsync(ct);
        var completed = await db.Runs.AsNoTracking()
            .Where(run => run.State == RunState.Completed
                && !db.Runs.Any(other => other.BackupServerUid == run.BackupServerUid && other.State == RunState.Completed && other.CreatedAt > run.CreatedAt))
            .ToListAsync(ct);

        var completedByServer = completed.GroupBy(run => run.BackupServerUid).ToDictionary(group => group.Key, group => group.First());
        return latest.GroupBy(run => run.BackupServerUid)
            .ToDictionary(group => group.Key, group => new ServerRuns(group.First(), completedByServer.GetValueOrDefault(group.Key)));
    }

    /// <summary>The findings of the given runs, without their details.</summary>
    public async Task<IReadOnlyList<HealthRunFinding>> FindingsAsync(IReadOnlyCollection<Guid> runs, CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var found = new List<HealthRunFinding>();
        foreach (var chunk in runs.Chunk(200).Select(chunk => chunk.ToList()))
            found.AddRange(await db.Findings.AsNoTracking().Where(finding => chunk.Contains(finding.RunId)).ToListAsync(ct));

        return found;
    }

    /// <summary>The runs, newest first.</summary>
    public async Task<(IReadOnlyList<HealthRun> Items, int Total)> PageAsync(Guid? backupServerUid, int offset, int limit, CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var runs = db.Runs.AsNoTracking();
        if (backupServerUid is { } uid)
            runs = runs.Where(run => run.BackupServerUid == uid);

        var total = await runs.CountAsync(ct);
        var items = await runs.OrderByDescending(run => run.CreatedAt).ThenBy(run => run.Id).Skip(offset).Take(limit).ToListAsync(ct);
        return (items, total);
    }

    /// <summary>The run and its report. The report is null while the run is open, and after a failure.</summary>
    public async Task<(HealthRun Run, HealthReport? Report)?> GetAsync(Guid runId, CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        if (await db.Runs.AsNoTracking().SingleOrDefaultAsync(run => run.Id == runId, ct) is not { } found)
            return null;

        var stored = await db.Reports.AsNoTracking().SingleOrDefaultAsync(report => report.RunId == runId, ct);
        return (found, stored is null ? null : Unpack(stored.Content));
    }

    /// <summary>Whether a scheduled run was created since the given time.</summary>
    public async Task<bool> HasScheduledSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        return await db.Runs.AnyAsync(run => run.Trigger == RunTrigger.Scheduled && run.CreatedAt >= since, ct);
    }

    /// <summary>Removes the runs of the servers that VSPC no longer manages.</summary>
    public async Task<int> RemoveExceptAsync(IReadOnlySet<Guid> servers, CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct);
        var stored = await db.Runs.Select(run => run.BackupServerUid).Distinct().ToListAsync(ct);
        var removed = 0;
        foreach (var chunk in stored.Where(uid => !servers.Contains(uid)).Chunk(200).Select(chunk => chunk.ToList()))
            removed += await db.Runs.Where(run => chunk.Contains(run.BackupServerUid)).ExecuteDeleteAsync(ct);

        return removed;
    }

    private static async Task PruneAsync(HealthDbContext db, Guid backupServerUid, int keep, CancellationToken ct)
    {
        var old = await db.Runs
            .Where(run => run.BackupServerUid == backupServerUid && run.State != RunState.Queued && run.State != RunState.Running)
            .OrderByDescending(run => run.CreatedAt)
            .Skip(keep)
            .Select(run => run.Id)
            .ToListAsync(ct);

        // The reports go with their runs (cascade).
        if (old.Count > 0)
            await db.Runs.Where(run => old.Contains(run.Id)).ExecuteDeleteAsync(ct);
    }

    internal static byte[] Pack(HealthReport report)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal))
            JsonSerializer.Serialize(gzip, report, Json);
        return buffer.ToArray();
    }

    internal static HealthReport Unpack(byte[] content)
    {
        using var gzip = new GZipStream(new MemoryStream(content), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<HealthReport>(gzip, Json) ?? throw new InvalidOperationException("The stored report is empty.");
    }
}
