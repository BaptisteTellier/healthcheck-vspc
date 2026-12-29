using BaptisteTellier.Plugin.HealthCheck.Runs;
using Veeam.VSPC.Plugin.SDK.Alarms;

namespace BaptisteTellier.Plugin.HealthCheck.Alarms;

/// <summary>One alarm for each backup server with a critical finding.</summary>
public sealed class HealthAlarms : IPluginAlarmTemplateSource
{
    /// <summary>Stable across versions: an activation refers to it.</summary>
    public const string CriticalTemplateId = "healthcheck.critical-findings";

    public const string CriticalName = "Backup server health check has critical findings";

    public IReadOnlyList<PluginAlarmTemplate> Build() =>
    [
        new PluginAlarmTemplate(
            TemplateId: CriticalTemplateId,
            Name: CriticalName,
            KnowledgeSummary: "The last health check of a Veeam Backup & Replication server has at least one critical finding.",
            KnowledgeCause: "A part of the backup infrastructure needs an action, such as an offline repository, a missing configuration backup or backups that are not immutable.",
            KnowledgeResolution: "Open the Health Check Lite plugin, open the last report of the server and follow the recommendations. The next health check without a critical finding resolves the alarm."),
    ];

    /// <summary>Derived from the server, so that every run updates one alarm. VSPC drops an id that has a ':'.</summary>
    public static string ActivationId(Guid backupServerUid) => $"{CriticalTemplateId}.{backupServerUid:N}";
}

public sealed class HealthAlarmPublisher
{
    private readonly IPluginAlarmReporter _alarms;

    public HealthAlarmPublisher(IPluginAlarmReporter alarms) => _alarms = alarms;

    /// <summary>A server that is no longer analyzed has no later run that could resolve its alarm.</summary>
    public Task ResolveExcludedAsync(Guid backupServerUid, CancellationToken ct) =>
        _alarms.ResolveAsync(HealthAlarms.ActivationId(backupServerUid), comment: "The backup server is no longer analyzed.", ct);

    /// <summary>Raises or resolves the alarm of the server. With alarms turned off, an open one is resolved.</summary>
    public Task PublishAsync(HealthRun run, bool enabled, CancellationToken ct)
    {
        var id = HealthAlarms.ActivationId(run.BackupServerUid);
        if (!enabled || run.Criticals == 0)
        {
            return _alarms.ResolveAsync(
                id, comment: enabled ? "The last health check has no critical finding." : "The alarms of the Health Check Lite plugin are turned off.", ct);
        }

        return _alarms.ActivateAsync(
            activationId: id,
            templateId: HealthAlarms.CriticalTemplateId,
            name: HealthAlarms.CriticalName,
            severity: PluginAlarmSeverity.Error,
            description: $"The health check of {run.ServerName} has {run.Criticals} critical finding(s) and {run.Warnings} warning(s). Score: {run.Score}/100.",
            objectId: run.BackupServerUid.ToString(),
            objectName: run.ServerName,
            objectType: "Backup server",
            organizationUid: run.OrganizationUid.ToString(),
            ct: ct);
    }
}
