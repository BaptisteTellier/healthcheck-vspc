using BaptisteTellier.Plugin.HealthCheck.Runs;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using Veeam.VSPC.Plugin.SDK.Scheduling;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;
using Veeam.VSPC.Plugin.SDK.Status;

namespace BaptisteTellier.Plugin.HealthCheck.Status;

/// <summary>
/// The state on the plugin card. It reads local state only, because VSPC asks every five seconds. A backup server that
/// could not be checked is not a problem of the plugin: the pages and the e-mail show it.
/// </summary>
public sealed class HealthStatusSource : IPluginStatusSource
{
    public const string ScheduleFailedCode = "healthcheck.schedule-failed";

    private readonly IPluginSettings<HealthCheckSettings> _settings;
    private readonly IPluginJobStatusStore _jobs;

    public HealthStatusSource(IPluginSettings<HealthCheckSettings> settings, IPluginJobStatusStore jobs)
    {
        _settings = settings;
        _jobs = jobs;
    }

    public ValueTask<PluginStatusReport> GetStatusAsync(CancellationToken ct = default)
    {
        if (_jobs.Get(nameof(ScheduledHealthCheckJob)) is { LastError: { Length: > 0 } error } job)
        {
            return ValueTask.FromResult(new PluginStatusReport(
                PluginConfigurationStatus.ConfiguredWithIssues,
                "The scheduled health check failed.",
                [new PluginStatusIssue(ScheduleFailedCode, error, PluginIssueLevel.Error, job.LastRunAt)]));
        }

        return ValueTask.FromResult(PluginStatusReport.Configured(
            _settings.Get(PluginOwners.Provider).Schedule == ScheduleMode.Disabled
                ? "Health checks run on demand. No schedule is set."
                : "Health checks run on a schedule."));
    }
}
