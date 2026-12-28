using BaptisteTellier.Plugin.HealthCheck.Notifications;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using BaptisteTellier.Plugin.HealthCheck.Vspc;
using Veeam.VSPC.Plugin.SDK.Scheduling;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;

namespace BaptisteTellier.Plugin.HealthCheck.Runs;

/// <summary>
/// Looks every few minutes whether the schedule of the administrator is due, and then checks every backup
/// server that is not excluded.
/// The runs in the store say whether an occurrence was served, so a restart neither repeats nor loses one.
/// </summary>
public sealed class ScheduledHealthCheckJob : IPluginJob
{
    private readonly IPluginSettings<HealthCheckSettings> _settings;
    private readonly IBackupServerDirectory _servers;
    private readonly HealthRunStore _store;
    private readonly HealthCheckRunner _runner;
    private readonly HealthEmail _email;
    private readonly TimeProvider _clock;
    private readonly ILogger<ScheduledHealthCheckJob> _logger;

    public ScheduledHealthCheckJob(
        IPluginSettings<HealthCheckSettings> settings, IBackupServerDirectory servers, HealthRunStore store, HealthCheckRunner runner,
        HealthEmail email, TimeProvider clock, ILogger<ScheduledHealthCheckJob> logger)
    {
        _settings = settings;
        _servers = servers;
        _store = store;
        _runner = runner;
        _email = email;
        _clock = clock;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var settings = _settings.Get(PluginOwners.Provider);
        if (LastOccurrence(settings, _clock.GetUtcNow(), _clock.LocalTimeZone) is not { } due
            || due < settings.ScheduleChangedAt
            || await _store.HasScheduledSinceAsync(due, ct))
        {
            return;
        }

        var (servers, complete) = await _servers.ListAsync(ct);

        // An empty list is also what a failed read looks like, so it never deletes anything.
        if (complete && servers.Count > 0)
            await _store.RemoveExceptAsync(servers.Select(server => server.Uid).ToHashSet(), ct);

        var excluded = settings.ExcludedServers.ToHashSet();
        var runs = await _store.QueueAsync(servers.Where(server => !excluded.Contains(server.Uid)).ToList(), RunTrigger.Scheduled, ct);
        if (runs.Count == 0)
            return;

        _logger.LogInformation("The scheduled health check of {Count} backup server(s) starts.", runs.Count);
        await Parallel.ForEachAsync(
            runs, new ParallelOptions { MaxDegreeOfParallelism = HealthCheckRunner.MaxParallel, CancellationToken = ct },
            async (run, token) => await _runner.RunAsync(run, token));

        await _email.SendDigestAsync(runs, settings, ct);
    }

    /// <summary>The last time the schedule was due, or null without a schedule.</summary>
    public static DateTimeOffset? LastOccurrence(HealthCheckSettings settings, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (settings.Schedule == ScheduleMode.Disabled)
            return null;

        var local = TimeZoneInfo.ConvertTime(now, zone);
        for (var back = 0; back <= 7; back++)
        {
            var day = local.Date.AddDays(-back);
            if (settings.Schedule == ScheduleMode.Weekly && day.DayOfWeek != settings.ScheduleDay)
                continue;

            var time = day.AddHours(settings.ScheduleHour);
            // The hour that the change to summer time skips: the occurrence is one hour later.
            if (zone.IsInvalidTime(time))
                time = time.AddHours(1);

            var occurrence = new DateTimeOffset(time, zone.GetUtcOffset(time));
            if (occurrence <= now)
                return occurrence;
        }

        return null;
    }
}
