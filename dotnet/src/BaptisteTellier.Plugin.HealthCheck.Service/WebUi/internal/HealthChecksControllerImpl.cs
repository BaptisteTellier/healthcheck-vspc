using BaptisteTellier.Plugin.HealthCheck.Alarms;
using BaptisteTellier.Plugin.HealthCheck.Analysis;
using BaptisteTellier.Plugin.HealthCheck.Notifications;
using BaptisteTellier.Plugin.HealthCheck.Reports;
using BaptisteTellier.Plugin.HealthCheck.Runs;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using BaptisteTellier.Plugin.HealthCheck.Vspc;
using Veeam.VSPC.Plugin.SDK.Audit;
using Veeam.VSPC.Plugin.SDK.Query;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;
using Veeam.VSPC.Plugin.SDK.WebUi;
using Latest = BaptisteTellier.Plugin.HealthCheck.WebUi.Api.v_latest.Models;

namespace BaptisteTellier.Plugin.HealthCheck.WebUi.Api;

/// <summary>The servers, the runs and the reports. The policy of the host admits Portal Administrators only, who may see every server.</summary>
public sealed class HealthChecksControllerImpl : CVeeamControllerImplementationBase
{
    private readonly IBackupServerDirectory _servers;
    private readonly HealthRunStore _store;
    private readonly HealthCheckQueue _queue;
    private readonly HealthEmail _email;
    private readonly HealthAlarmPublisher _alarms;
    private readonly ILogger<HealthChecksControllerImpl> _logger;
    private readonly IPluginSettings<HealthCheckSettings> _settings;
    private readonly IVspcAuditLog _audit;

    public HealthChecksControllerImpl(
        IBackupServerDirectory servers, HealthRunStore store, HealthCheckQueue queue, HealthEmail email,
        IPluginSettings<HealthCheckSettings> settings, IVspcAuditLog audit, HealthAlarmPublisher alarms, ILogger<HealthChecksControllerImpl> logger)
    {
        _alarms = alarms;
        _logger = logger;
        _servers = servers;
        _store = store;
        _queue = queue;
        _email = email;
        _settings = settings;
        _audit = audit;
    }

    public async Task<VeeamActionResult<Latest.BackupServerPage>> GetBackupServers(Latest.BackupServerPageRequest body)
    {
        var (servers, _) = await _servers.ListAsync(RequestAborted);
        var runs = await _store.LatestAsync(RequestAborted);
        var excluded = Excluded();
        var all = servers.Select(server => (Server: server, Runs: runs.GetValueOrDefault(server.Uid))).ToList();
        var analyzed = all.Where(item => !excluded.Contains(item.Server.Uid)).ToList();
        var listed = body.OnlyAnalyzed == true ? analyzed : all;

        var paging = PluginGridPage.ToQuery(body.Offset, body.Limit);
        var search = body.Search?.Trim();
        var matching = string.IsNullOrEmpty(search)
            ? listed
            : listed.Where(item => item.Server.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || item.Server.CompanyName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();

        var items = Sort(matching, body.SortBy, body.SortDescending ?? false)
            .Skip(paging.EffectiveOffset)
            .Take(paging.EffectiveLimit)
            .Select(item => new Latest.BackupServer(item.Server.Uid, item.Server.Name, item.Server.CompanyName, item.Server.Version,
                companyUid: item.Server.OrganizationUid,
                analyzed: !excluded.Contains(item.Server.Uid),
                latestRun: item.Runs is null ? null : ToDto(item.Runs.Latest),
                latestReport: item.Runs?.LatestCompleted is { } completed ? ToDto(completed) : null))
            .ToList();

        return new Latest.BackupServerPage(
            items: items,
            paging: new Latest.PagingInfo(matching.Count, paging.EffectiveOffset, paging.EffectiveLimit),
            // Of every analyzed server, not only of the page or of the search.
            summary: Summarize(analyzed.Select(item => item.Runs).ToList(), all.Count - analyzed.Count));
    }

    public async Task<VeeamActionResult<Latest.OperationResult>> RunHealthChecks(Latest.RunHealthChecksRequest body)
    {
        var (servers, _) = await _servers.ListAsync(RequestAborted);
        var wanted = (body.BackupServerUids ?? []).ToHashSet();
        if (body.AllServers != true && wanted.Count == 0)
            return BadRequest("Select at least one backup server.");

        // A uid from the browser is a claim. Only a server that VSPC lists is ever called.
        var selected = body.AllServers == true ? servers.Where(server => !Excluded().Contains(server.Uid)).ToList() : servers.Where(server => wanted.Contains(server.Uid)).ToList();
        if (selected.Count == 0)
            return NotFound("Veeam Service Provider Console does not manage the selected backup servers.");

        var runs = await _store.QueueAsync(selected, RunTrigger.Manual, CancellationToken.None);
        foreach (var run in runs)
            _queue.Add(run);

        if (runs.Count > 0)
        {
            await _audit.RecordAsync(
                runs.Select(run => new VspcAuditEvent("healthcheck.started", $"Started a health check of the backup server {run.ServerName}.")
                {
                    OrganizationUid = run.OrganizationUid,
                }.Subject("BackupServer", run.ServerName, id: run.BackupServerUid.ToString())).ToList(),
                CancellationToken.None);
        }

        return new Latest.OperationResult(
            succeeded: true,
            message: runs.Count == 0
                ? "A health check of the selected servers is already in progress."
                : $"Started {runs.Count} health check(s).");
    }

    public async Task<VeeamActionResult<Latest.OperationResult>> SelectBackupServers(Latest.ServerSelectionRequest body)
    {
        var (servers, _) = await _servers.ListAsync(RequestAborted);
        var wanted = body.BackupServerUids.ToHashSet();
        var before = Excluded();
        var changed = servers.Where(server => wanted.Contains(server.Uid) && before.Contains(server.Uid) == body.Analyzed).ToList();
        if (changed.Count == 0)
            return new Latest.OperationResult(true, "Nothing changed.");

        await _settings.UpdateAsync(
            PluginOwners.Provider,
            settings =>
            {
                var uids = changed.Select(server => server.Uid).ToHashSet();
                settings.ExcludedServers = body.Analyzed
                    ? settings.ExcludedServers.Where(uid => !uids.Contains(uid)).ToList()
                    : settings.ExcludedServers.Union(uids).ToList();
            },
            CancellationToken.None);

        await _audit.RecordAsync(
            changed.Select(server => new VspcAuditEvent(
                "healthcheck.selection.changed",
                body.Analyzed ? $"Included the backup server {server.Name} in the health checks." : $"Excluded the backup server {server.Name} from the health checks.")
            {
                OrganizationUid = server.OrganizationUid,
            }.Subject("BackupServer", server.Name, id: server.Uid.ToString())).ToList(),
            CancellationToken.None);

        if (!body.Analyzed)
        {
            var runs = await _store.LatestAsync(CancellationToken.None);
            foreach (var server in changed.Where(server => runs.GetValueOrDefault(server.Uid)?.LatestCompleted?.Criticals > 0))
            {
                try
                {
                    await _alarms.ResolveExcludedAsync(server.Uid, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    // The choice is saved. An operator can resolve the alarm in VSPC.
                    _logger.LogWarning(ex, "The alarm of the excluded backup server {BackupServerUid} could not be resolved.", server.Uid);
                }
            }
        }

        return new Latest.OperationResult(true, body.Analyzed ? $"{changed.Count} server(s) will be analyzed." : $"{changed.Count} server(s) will no longer be analyzed.");
    }

    public async Task<VeeamActionResult<Latest.FleetDashboard>> GetDashboard()
    {
        var (servers, _) = await _servers.ListAsync(RequestAborted);
        var excluded = Excluded();
        var runs = await _store.LatestAsync(RequestAborted);
        var analyzed = servers.Where(server => !excluded.Contains(server.Uid)).Select(server => runs.GetValueOrDefault(server.Uid)).ToList();
        var reports = analyzed.Select(item => item?.LatestCompleted).OfType<HealthRun>().ToList();
        var findings = await _store.FindingsAsync(reports.Select(run => run.Id).ToList(), RequestAborted);

        return new Latest.FleetDashboard(
            summary: Summarize(analyzed, servers.Count - analyzed.Count),
            checks: findings.GroupBy(finding => finding.CheckId)
                .Select(group => new Latest.FleetCheck(
                    group.Key, group.First().CheckTitle, group.Count(item => item.Critical), group.Count(item => item.Warning), group.Count(item => !item.Critical && !item.Warning)))
                .OrderByDescending(check => check.Criticals).ThenByDescending(check => check.Warnings).ThenByDescending(check => check.Infos).ThenBy(check => check.Title)
                .ToList(),
            jobs: reports.Sum(run => run.Jobs ?? 0),
            failedJobs: reports.Sum(run => run.FailedJobs ?? 0),
            capacityGb: reports.Sum(run => run.CapacityGb ?? 0),
            freeGb: reports.Sum(run => run.FreeGb ?? 0),
            licensesExpiring: reports.Count(run => run.LicenseDaysLeft <= 30));
    }

    public async Task<VeeamActionResult<Latest.ReportTargetList>> GetReportTargets()
    {
        var (servers, _) = await _servers.ListAsync(RequestAborted);
        var runs = await _store.LatestAsync(RequestAborted);
        return new Latest.ReportTargetList(servers.Select(server =>
        {
            var found = runs.GetValueOrDefault(server.Uid);
            return new Latest.ReportTarget(
                server.Uid, server.Name, server.OrganizationUid, server.CompanyName,
                found is null ? null : ToDto(found.Latest), found?.LatestCompleted is { } completed ? ToDto(completed) : null);
        }).ToList());
    }

    private HashSet<Guid> Excluded() => _settings.Get(PluginOwners.Provider).ExcludedServers.ToHashSet();

    public async Task<VeeamActionResult<Latest.HealthRunPage>> GetHealthRuns(Latest.HealthRunPageRequest body)
    {
        var paging = PluginGridPage.ToQuery(body.Offset, body.Limit);
        var (items, total) = await _store.PageAsync(body.BackupServerUid, paging.EffectiveOffset, paging.EffectiveLimit, RequestAborted);
        return new Latest.HealthRunPage(items.Select(ToDto).ToList(), new Latest.PagingInfo(total, paging.EffectiveOffset, paging.EffectiveLimit));
    }

    public async Task<VeeamActionResult<Latest.HealthReport>> GetHealthReport(Guid runId)
    {
        if (await _store.GetAsync(runId, RequestAborted) is not { Report: { } report } found)
            return NotFound(NoReport);

        return new Latest.HealthReport(
            run: ToDto(found.Run),
            serverVersion: report.ServerVersion,
            apiVersion: report.ApiVersion,
            windowDays: report.WindowDays,
            kpis: report.Kpis.Select(kpi => new Latest.HealthKpi(kpi.Label, kpi.Value, kpi.Note, ToDto(kpi.Tone))).ToList(),
            findings: report.Findings.Select(finding => new Latest.HealthFinding(
                finding.Id, ToDto(finding.Category), ToDto(finding.Severity), finding.Title, finding.Detail, finding.Recommendation,
                finding.Objects.Select(item => new Latest.AffectedObject(item.Name, item.Note)).ToList())).ToList(),
            checks: report.Checks.Select(check => new Latest.HealthCheckResult(check.Id, ToDto(check.Category), check.Title, ToDto(check.Outcome))).ToList(),
            sections: report.Sections.Select(section => new Latest.HealthReportSection(
                section.Id, section.Title, section.Note,
                section.Columns.Select(column => new Latest.HealthReportColumn(column.Title, column.Numeric)).ToList(),
                section.Rows.Select(row => row.ToList()).ToList())).ToList(),
            concurrency: report.Concurrency.Select(day => day.ToList()).ToList(),
            gaps: report.Gaps.Select(gap => new Latest.HealthReportGap(gap.Resource, gap.Reason)).ToList());
    }

    public async Task<VeeamActionResult<Latest.ReportFile>> ExportHealthReport(Guid runId, bool? anonymized)
    {
        if (await _store.GetAsync(runId, RequestAborted) is not { Report: { } report })
            return NotFound(NoReport);

        var shown = anonymized == true ? ReportAnonymizer.Anonymize(report) : report;
        return new Latest.ReportFile(HtmlReport.FileName(shown), HtmlReport.Render(shown));
    }

    public async Task<VeeamActionResult<Latest.OperationResult>> EmailHealthReport(Guid runId)
    {
        if (await _store.GetAsync(runId, RequestAborted) is not { Report: { } report })
            return NotFound(NoReport);

        return await SettingsControllerImpl.SendAsync(() => _email.SendReportAsync(report, _settings.Get(PluginOwners.Provider), CancellationToken.None));
    }

    private const string NoReport = "There is no report for this health check. It may have been removed by the retention.";

    private static IEnumerable<(ManagedBackupServer Server, ServerRuns? Runs)> Sort(
        IEnumerable<(ManagedBackupServer Server, ServerRuns? Runs)> items, string? sortBy, bool descending)
    {
        return sortBy?.ToLowerInvariant() switch
        {
            "name" => Order(item => item.Server.Name, StringComparer.OrdinalIgnoreCase),
            "companyname" => Order(item => item.Server.CompanyName, StringComparer.OrdinalIgnoreCase),
            "version" => Order(item => item.Server.Version, StringComparer.OrdinalIgnoreCase),
            "sessionsuccesspercent" => Order(item => item.Runs?.LatestCompleted?.SessionSuccessPercent ?? int.MaxValue, Comparer<int>.Default),
            "compliancepercent" => Order(item => item.Runs?.LatestCompleted?.CompliancePercent ?? int.MaxValue, Comparer<int>.Default),
            "checkedat" => Order(item => item.Runs?.Latest.CreatedAt, Comparer<DateTimeOffset?>.Default),
            // A server without a score comes last in the default order: there is nothing to act on yet.
            "score" => Order(item => item.Runs?.LatestCompleted?.Score ?? int.MaxValue, Comparer<int>.Default),
            _ => items.OrderBy(item => item.Runs?.LatestCompleted?.Score ?? int.MaxValue).ThenBy(item => item.Server.Name, StringComparer.OrdinalIgnoreCase),
        };

        IEnumerable<(ManagedBackupServer Server, ServerRuns? Runs)> Order<TKey>(Func<(ManagedBackupServer Server, ServerRuns? Runs), TKey> key, IComparer<TKey> comparer) =>
            (descending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer)).ThenBy(item => item.Server.Uid);
    }

    private static Latest.FleetSummary Summarize(IReadOnlyCollection<ServerRuns?> servers, int excluded)
    {
        var reports = servers.Select(runs => runs?.LatestCompleted).OfType<HealthRun>().ToList();
        return new Latest.FleetSummary(
            servers: servers.Count,
            withReport: reports.Count,
            withCriticals: reports.Count(run => run.Criticals > 0),
            withWarnings: reports.Count(run => run.Criticals == 0 && run.Warnings > 0),
            healthy: reports.Count(run => run.Criticals == 0 && run.Warnings == 0),
            failed: servers.Count(runs => runs?.Latest.State == RunState.Failed),
            running: servers.Count(runs => runs?.Latest.State is RunState.Queued or RunState.Running),
            excluded: excluded,
            averageScore: reports.Count == 0 ? null : (int)Math.Round(reports.Average(run => run.Score ?? 0)));
    }

    private static Latest.HealthRun ToDto(HealthRun run) => new(
        id: run.Id,
        backupServerUid: run.BackupServerUid,
        serverName: run.ServerName,
        companyName: run.CompanyName,
        state: run.State switch
        {
            RunState.Queued => Latest.HealthRunState.Queued,
            RunState.Running => Latest.HealthRunState.Running,
            RunState.Completed => Latest.HealthRunState.Completed,
            RunState.Failed => Latest.HealthRunState.Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(run), run.State, null),
        },
        trigger: run.Trigger switch
        {
            RunTrigger.Manual => Latest.HealthRunTrigger.Manual,
            RunTrigger.Scheduled => Latest.HealthRunTrigger.Scheduled,
            _ => throw new ArgumentOutOfRangeException(nameof(run), run.Trigger, null),
        },
        createdAt: run.CreatedAt.UtcDateTime,
        finishedAt: run.FinishedAt?.UtcDateTime,
        score: run.Score,
        criticals: run.Criticals,
        warnings: run.Warnings,
        infos: run.Infos,
        error: run.Error,
        jobs: run.Jobs,
        failedJobs: run.FailedJobs,
        sessionSuccessPercent: run.SessionSuccessPercent,
        capacityGb: run.CapacityGb,
        freeGb: run.FreeGb,
        licenseUsedPercent: run.LicenseUsedPercent,
        licenseDaysLeft: run.LicenseDaysLeft,
        compliancePercent: run.CompliancePercent);

    private static Latest.KpiTone ToDto(Tone tone) => tone switch
    {
        Tone.Neutral => Latest.KpiTone.Neutral,
        Tone.Good => Latest.KpiTone.Good,
        Tone.Warning => Latest.KpiTone.Warning,
        Tone.Critical => Latest.KpiTone.Critical,
        _ => throw new ArgumentOutOfRangeException(nameof(tone), tone, null),
    };

    private static Latest.FindingSeverity ToDto(Severity severity) => severity switch
    {
        Severity.Info => Latest.FindingSeverity.Info,
        Severity.Warning => Latest.FindingSeverity.Warning,
        Severity.Critical => Latest.FindingSeverity.Critical,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    private static Latest.FindingCategory ToDto(HealthCategory category) => category switch
    {
        HealthCategory.BackupServer => Latest.FindingCategory.BackupServer,
        HealthCategory.License => Latest.FindingCategory.License,
        HealthCategory.Infrastructure => Latest.FindingCategory.Infrastructure,
        HealthCategory.Repositories => Latest.FindingCategory.Repositories,
        HealthCategory.Jobs => Latest.FindingCategory.Jobs,
        HealthCategory.Security => Latest.FindingCategory.Security,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
    };

    private static Latest.CheckOutcome ToDto(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Passed => Latest.CheckOutcome.Passed,
        CheckOutcome.Failed => Latest.CheckOutcome.Failed,
        CheckOutcome.NotEvaluated => Latest.CheckOutcome.NotEvaluated,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };
}
