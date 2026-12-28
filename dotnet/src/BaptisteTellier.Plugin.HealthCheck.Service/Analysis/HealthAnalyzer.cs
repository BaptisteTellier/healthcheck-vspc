using System.Globalization;
using System.Text.Json;
using BaptisteTellier.Plugin.HealthCheck.Vbr;

namespace BaptisteTellier.Plugin.HealthCheck.Analysis;

public sealed record AnalyzerOptions(int WindowDays, int RepositoryWarningPercent, int RepositoryCriticalPercent);

public sealed record ReportSubject(string ServerName, string CompanyName);

/// <summary>
/// Turns what was read from one backup server into a report. It is a pure function: the same data gives the same
/// report, and nothing here calls a server.
/// </summary>
/// <remarks>
/// A rule whose data is missing is "not evaluated". It never passes, and it does not change the score.
/// </remarks>
public sealed class HealthAnalyzer
{
    /// <summary>What a finding costs, and the most that one category can cost.</summary>
    public const int CriticalPenalty = 20;
    public const int WarningPenalty = 7;
    public const int InfoPenalty = 1;
    public const int CategoryCap = 35;

    private const string None = "-";

    private readonly VbrData _data;
    private readonly AnalyzerOptions _options;
    private readonly DateTimeOffset _now;
    private readonly List<Finding> _findings = [];
    private readonly List<CheckResult> _checks = [];
    private readonly Dictionary<string, string> _hostNames;
    private readonly HashSet<string>? _backupServerHosts;
    private readonly IReadOnlyList<RepositoryRow>? _repositories;

    private HealthAnalyzer(VbrData data, AnalyzerOptions options, DateTimeOffset now)
    {
        _data = data;
        _options = options;
        _now = now;

        var servers = data.List(VbrResources.ManagedServers) ?? [];
        _hostNames = ById(servers, "name");
        // Older revisions of the REST API do not say which server is the backup server.
        _backupServerHosts = servers.Any(server => server.Bool("isBackupServer") is not null)
            ? servers.Where(server => server.Bool("isBackupServer") == true).Select(server => server.Str("id") ?? "").ToHashSet()
            : null;
        _repositories = ReadRepositories();
    }

    public static HealthReport Analyze(VbrData data, ReportSubject subject, AnalyzerOptions options, DateTimeOffset now) =>
        new HealthAnalyzer(data, options, now).Run(subject);

    private HealthReport Run(ReportSubject subject)
    {
        var sessions = SessionStatistics.Build(_data);

        CheckConfigurationBackup();
        CheckNotifications();
        CheckHighAvailability();
        CheckLicense();
        CheckManagedServers();
        CheckProxies();
        CheckRepositories();
        CheckScaleOutRepositories();
        CheckJobs();
        CheckSessions(sessions);
        CheckCompliance();
        CheckMalware();

        var info = _data.Object(VbrResources.ServerInfo);
        return new HealthReport
        {
            ServerName = subject.ServerName,
            CompanyName = subject.CompanyName,
            ServerVersion = info?.Str("buildVersion") ?? None,
            ApiVersion = _data.ApiVersion,
            GeneratedAt = _now,
            WindowDays = _options.WindowDays,
            Score = Score(_findings),
            Metrics = Metrics(sessions),
            Kpis = Kpis(sessions),
            Findings = _findings.OrderByDescending(finding => finding.Severity).ThenByDescending(finding => finding.Penalty).ToList(),
            Checks = _checks,
            Sections = Sections(sessions).ToList(),
            Concurrency = sessions?.Concurrency ?? [],
            Gaps = _data.Gaps.Select(gap => new ReportGap(gap.Resource, gap.Reason)).ToList(),
        };
    }

    /// <summary>100 less the penalties, where one category costs at most <see cref="CategoryCap"/>.</summary>
    public static int Score(IEnumerable<Finding> findings) =>
        Math.Max(0, 100 - findings.GroupBy(finding => finding.Category).Sum(group => Math.Min(CategoryCap, group.Sum(finding => finding.Penalty))));

    // ----- Backup server -------------------------------------------------------------------------------------

    private void CheckConfigurationBackup()
    {
        const HealthCategory category = HealthCategory.BackupServer;
        var backup = _data.Object(VbrResources.ConfigBackup);
        var enabled = backup?.Bool("isEnabled");

        Rule("config-backup-enabled", category, "Configuration backup is enabled", enabled is null ? null : enabled == false, () => new(
            Severity.Critical,
            "Configuration backup is disabled",
            "Without it, a lost backup server has to be rebuilt by hand: jobs, credentials and the backup catalog are gone.",
            "Enable the configuration backup, and write it to a repository that is not on the backup server."));

        if (enabled != true || backup is not { } config)
            return;

        var last = config.Date("lastSuccessfulBackup.lastSuccessfulTime");
        // A server that never made one answers with no date, or with the year 1.
        var never = last is null || last.Value.Year < 2000;
        var age = never ? 0 : (int)(_now - last!.Value).TotalDays;
        Rule("config-backup-recent", category, "Configuration backup ran recently", never || age > 3, () => new(
            never || age > 7 ? Severity.Critical : Severity.Warning,
            never ? "The configuration backup has never succeeded" : "The configuration backup is out of date",
            never ? "The server reports no successful configuration backup." : $"The last successful configuration backup is {age} days old.",
            "Read the last session of the configuration backup job, and correct the cause of the failure."));

        Rule("config-backup-encrypted", category, "Configuration backup is encrypted", Not(config.Bool("encryption.isEnabled")), () => new(
            Severity.Warning,
            "The configuration backup is not encrypted",
            "Saved passwords are not part of a configuration backup that is not encrypted, so a restore needs all of them again.",
            "Enable encryption for the configuration backup, and keep the password outside the backup server."));

        var target = _repositories?.FirstOrDefault(repository => repository.Id == config.Str("backupRepositoryId"));
        Rule("config-backup-remote", category, "Configuration backup is stored on another machine",
            target?.HostId is null ? null : _backupServerHosts?.Contains(target.HostId), () => new(
                Severity.Warning,
                "The configuration backup is stored on the backup server itself",
                "The loss of the backup server also destroys the backup that is there to restore it.",
                "Send the configuration backup to a repository on another machine or to object storage.",
                [new AffectedObject(NameKind.Repository, target!.Name)]));
    }

    private void CheckNotifications()
    {
        // The property moved between the revisions of the REST API.
        var options = _data.Object(VbrResources.GeneralOptions);
        var enabled = options?.Bool("notificationEnabled") ?? options?.Bool("emailSettings.isEnabled");
        Rule("email-notifications", HealthCategory.BackupServer, "E-mail notifications are enabled", Not(enabled), () => new(
            Severity.Info,
            "E-mail notifications are disabled on the backup server",
            "Only VSPC reports a failed job. If the management agent goes offline, nobody is told.",
            "Enable the e-mail notifications of the backup server as a second channel."));
    }

    private void CheckHighAvailability()
    {
        if (_data.Object(VbrResources.HighAvailability) is not { } cluster)
            return;

        Rule("ha-online", HealthCategory.BackupServer, "High availability cluster is online", Not(cluster.Bool("states.isOnline")), () => new(
            Severity.Critical,
            "The high availability cluster is not online",
            "The configuration is not replicated, so a failover would lose changes or fail.",
            "Open the High Availability view of the backup server, and check the secondary node and the network between the nodes."));
    }

    // ----- License -------------------------------------------------------------------------------------------

    private void CheckLicense()
    {
        const HealthCategory category = HealthCategory.License;
        var license = _data.Object(VbrResources.License);

        var status = license?.Str("status");
        Rule("license-valid", category, "License is valid", status is null ? null : status != "Valid", () => new(
            Severity.Critical, "The license is not valid", $"The backup server reports the license status \"{status}\".",
            "Install a valid license. Jobs stop when the grace period ends."));

        var days = DaysUntil(LicenseDate("expirationDate"));
        Rule("license-expiry", category, "License does not expire soon", license is null ? null : days is <= 30, () => new(
            days <= 7 ? Severity.Critical : Severity.Warning,
            days < 0 ? "The license has expired" : "The license expires soon",
            days < 0 ? $"It expired {-days} days ago." : $"It expires in {days} days.",
            "Renew the license, or enable the automatic license update."));

        var used = LicenseUse();
        Rule("license-usage", category, "License usage is below 80%", license is null ? null : used?.Percent >= 80, () => new(
            used!.Value.Percent >= 95 ? Severity.Critical : Severity.Warning,
            "The license is almost used up",
            $"{Number(used.Value.Used)} of {Number(used.Value.Licensed)} {used.Value.Unit} are in use ({used.Value.Percent}%).",
            "Add licenses, or revoke those of workloads that are no longer protected."));

        var support = DaysUntil(LicenseDate("supportExpirationDate"));
        Rule("support-expiry", category, "Support contract does not expire soon", license is null ? null : support is <= 30, () => new(
            Severity.Warning,
            support < 0 ? "The support contract has expired" : "The support contract expires soon",
            support < 0 ? $"It expired {-support} days ago." : $"It expires in {support} days.",
            "Renew the support contract to keep access to updates and to support."));
    }

    /// <summary>
    /// The earliest date of the license. Since revision 1.3-rev2 the instances and the sockets have a date each, and
    /// the license itself has none. No date at all means that it does not expire.
    /// </summary>
    private DateTimeOffset? LicenseDate(string name) =>
        _data.Object(VbrResources.License) is { } license
            ? new[] { license.Date(name), license.Date($"instanceLicenseSummary.{name}"), license.Date($"socketLicenseSummary.{name}") }
                .Where(date => date is { Year: > 2000 }).Min()
            : null;

    private (double Used, double Licensed, string Unit, int Percent)? LicenseUse()
    {
        if (_data.Object(VbrResources.License) is not { } license)
            return null;

        return Use("instanceLicenseSummary.usedInstancesNumber", "instanceLicenseSummary.licensedInstancesNumber", "instances")
            ?? Use("socketLicenseSummary.usedSocketsNumber", "socketLicenseSummary.licensedSocketsNumber", "sockets")
            ?? Use("capacityLicenseSummary.usedCapacityTb", "capacityLicenseSummary.licensedCapacityTb", "TB");

        (double, double, string, int)? Use(string usedPath, string licensedPath, string unit) =>
            license.Num(licensedPath) is > 0 and var licensed && license.Num(usedPath) is { } used
                ? (used, licensed, unit, (int)Math.Round(used / licensed * 100))
                : null;
    }

    // ----- Infrastructure ------------------------------------------------------------------------------------

    private void CheckManagedServers()
    {
        const HealthCategory category = HealthCategory.Infrastructure;
        var servers = _data.List(VbrResources.ManagedServers);

        RuleFor("servers-available", category, "All managed servers are available", servers,
            server => server.Str("status") == "Unavailable", NameKind.Server, "status", _ => null, bad => new(
                Severity.Critical, $"{Count(bad, "managed server is", "managed servers are")} unavailable",
                "Jobs that use them as a source, a proxy or a repository fail.",
                "Check that the servers are running, and check their network, credentials and Veeam services."));

        RuleFor("servers-updated", category, "Veeam components are up to date", servers,
            server => server.Str("updatesState") is "OutOfDate" or "LastInstallFailed", NameKind.Server, "updatesState",
            server => server.Str("updatesState") == "LastInstallFailed" ? "last installation failed" : "out of date", bad => new(
                Severity.Warning, $"{Count(bad, "server has", "servers have")} outdated Veeam components",
                "Components of an older version than the backup server can make jobs fail, and lack security fixes.",
                "Run the component update from the backup console."));
    }

    private void CheckProxies()
    {
        const HealthCategory category = HealthCategory.Infrastructure;
        var states = _data.List(VbrResources.ProxyStates);

        var enabled = states?.Where(proxy => proxy.Bool("isDisabled") != true).ToList();
        var allDown = enabled is { Count: > 0 } && enabled.All(proxy => proxy.Bool("isOnline") == false);
        RuleFor("proxies-online", category, "All backup proxies are online", enabled,
            proxy => proxy.Bool("isOnline") == false, NameKind.Proxy, "isOnline", _ => null, bad => new(
                allDown ? Severity.Critical : Severity.Warning,
                allDown ? "No backup proxy is online" : $"{Count(bad, "backup proxy is", "backup proxies are")} offline",
                "Jobs run slower on the remaining proxies, or fail when no proxy has access to the data.",
                "Check that the proxy servers are running, and check their Veeam services and the firewall."));

        RuleFor("proxies-updated", category, "Backup proxies are up to date", states,
            proxy => proxy.Bool("isOutOfDate") == true, NameKind.Proxy, "isOutOfDate", _ => null, bad => new(
                Severity.Warning, $"{Count(bad, "backup proxy is", "backup proxies are")} out of date",
                "Jobs can fail or skip a proxy whose components are older than the backup server.",
                "Update the components of the proxies from the backup console."));

        RuleFor("proxies-enabled", category, "No backup proxy is disabled", states,
            proxy => proxy.Bool("isDisabled") == true, NameKind.Proxy, "isDisabled", _ => null, bad => new(
                Severity.Info, $"{Count(bad, "backup proxy is", "backup proxies are")} disabled",
                "A disabled proxy does not process data. This is often a forgotten maintenance.",
                "Enable the proxies, or remove them if they are no longer needed."));
    }

    // ----- Repositories --------------------------------------------------------------------------------------

    private sealed record RepositoryRow(
        string Id, string Name, string Type, string? HostId, string Host, double? CapacityGb, double? FreeGb,
        bool? Online, bool? OutOfDate, bool? Immutable, int? ImmutableDays, int? MaxTasks, bool? PerMachine)
    {
        /// <summary>Null for storage without a fixed size, such as object storage.</summary>
        public int? UsedPercent => CapacityGb > 0 && FreeGb is { } free ? (int)Math.Round(Math.Clamp((CapacityGb.Value - free) / CapacityGb.Value, 0, 1) * 100) : null;
    }

    private IReadOnlyList<RepositoryRow>? ReadRepositories()
    {
        var models = _data.List(VbrResources.Repositories);
        var states = _data.List(VbrResources.RepositoryStates);
        if (models is null && states is null)
            return null;

        var modelsById = (models ?? []).GroupBy(model => model.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First());
        var statesById = (states ?? []).GroupBy(state => state.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First());

        return modelsById.Keys.Union(statesById.Keys).Select(id =>
        {
            JsonElement? model = modelsById.TryGetValue(id, out var foundModel) ? foundModel : null;
            JsonElement? state = statesById.TryGetValue(id, out var foundState) ? foundState : null;
            var hostId = state?.Str("hostId") ?? model?.Str("hostId");
            var (immutable, days) = Immutability(model);
            var limit = model?.At("repository") is not null ? "repository." : "";

            return new RepositoryRow(
                id,
                state?.Str("name") ?? model?.Str("name") ?? id,
                state?.Str("type") ?? model?.Str("type") ?? None,
                hostId,
                state?.Str("hostName") ?? (hostId is null ? None : _hostNames.GetValueOrDefault(hostId, None)),
                state?.Num("capacityGB"),
                state?.Num("freeGB"),
                state?.Bool("isOnline"),
                state?.Bool("isOutOfDate"),
                immutable,
                days,
                model?.Bool(limit + "taskLimitEnabled") == true ? (int?)model?.Num(limit + "maxTaskCount") : null,
                model?.Bool("repository.advancedSettings.perVmBackup"));
        }).OrderBy(repository => repository.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Null means that the REST API does not say, as for deduplication appliances, whose own retention lock is not
    /// in the answer.
    /// </summary>
    private static (bool? Immutable, int? Days) Immutability(JsonElement? repository)
    {
        if (repository is not { } model)
            return (null, null);

        if (model.Str("type") == "LinuxHardened")
        {
            var days = (int?)model.Num("repository.makeRecentBackupsImmutableDays");
            return (days is null ? null : days > 0, days);
        }

        foreach (var container in new[] { "bucket", "container" })
        {
            if (model.At(container) is { } storage)
                return (storage.Bool("immutability.isEnabled"), (int?)storage.Num("immutability.daysCount"));
        }

        return model.Str("type") is "WinLocal" or "LinuxLocal" or "Smb" or "Nfs" ? (false, null) : (null, null);
    }

    private void CheckRepositories()
    {
        const HealthCategory category = HealthCategory.Repositories;

        RuleForRepositories("repositories-online", "All repositories are online", _repositories?.Any(repository => repository.Online is not null) == true,
            repository => repository.Online == false, _ => null, bad => new(
                Severity.Critical, $"{Count(bad, "repository is", "repositories are")} offline",
                "Jobs cannot write to an offline repository, and its backups cannot be restored.",
                "Check the repository server or the object storage account, the credentials and the network."));

        RuleForRepositories("repositories-space", $"Repositories are less than {_options.RepositoryWarningPercent}% full",
            _repositories?.Any(repository => repository.UsedPercent is not null) == true,
            repository => repository.UsedPercent >= _options.RepositoryWarningPercent, repository => $"{repository.UsedPercent}% used", bad => new(
                bad.Any(repository => repository.UsedPercent >= _options.RepositoryCriticalPercent) ? Severity.Critical : Severity.Warning,
                $"{Count(bad, "repository is", "repositories are")} running out of space",
                "Jobs fail when no space is left, and merges and synthetic full backups need free space to work.",
                "Extend the storage, reduce the retention, or move backups to a capacity tier."));

        RuleForRepositories("repositories-updated", "Repository components are up to date", _repositories?.Any(repository => repository.OutOfDate is not null) == true,
            repository => repository.OutOfDate == true, _ => null, bad => new(
                Severity.Warning, $"{Count(bad, "repository has", "repositories have")} outdated components",
                "Jobs that write to them can fail until the components are updated.",
                "Update the components from the backup console."));

        // The analyzer of the server also knows tape and rotated drives, which the REST API does not show. Its word counts.
        var practice = PracticeStatus(BestPractices.ImmutableOrOffline);
        var immutable = _repositories?.Any(repository => repository.Immutable == true);
        var unknown = _repositories?.Any(repository => repository.Immutable is null) == true;
        bool? unprotected = practice switch
        {
            "OK" => false,
            "Violation" => true,
            _ => immutable == true ? false : _data.List(VbrResources.Repositories) is not { Count: > 0 } || unknown ? null : true,
        };
        Rule("immutable-copy", category, "At least one backup copy is immutable or offline", unprotected, () => new(
            Severity.Critical,
            "No backup is immutable or offline",
            "An attacker who takes control of the backup server can delete every backup.",
            "Use a hardened repository or object storage with immutability for at least one copy of each backup."));

        RuleForRepositories("immutability-period", "Immutability lasts at least 7 days", _data.List(VbrResources.Repositories) is not null,
            repository => repository.Immutable == true && repository.ImmutableDays is < 7, repository => $"{repository.ImmutableDays} days", bad => new(
                Severity.Warning, $"{Count(bad, "repository has", "repositories have")} a short immutability period",
                "An intrusion is often found only after some days. Backups that are no longer immutable by then can be deleted.",
                "Set an immutability period of 7 days or more."));

        RuleForRepositories("per-machine", "Repositories use per-machine backup files", _data.List(VbrResources.Repositories) is not null,
            repository => repository.PerMachine == false, _ => null, bad => new(
                Severity.Info, $"{Count(bad, "repository does", "repositories do")} not use per-machine backup files",
                "One file for a whole job limits the number of write streams, and damage to it affects every machine of the job.",
                "Enable per-machine backup files in the advanced settings of the repository. Existing chains need an upgrade."));
    }

    private void CheckScaleOutRepositories()
    {
        const HealthCategory category = HealthCategory.Repositories;
        var repositories = _data.List(VbrResources.ScaleOutRepositories);

        RuleFor("sobr-extents", category, "All scale-out repository extents work normally", repositories,
            repository => repository.Items("performanceTier.performanceExtents").Any(Abnormal), NameKind.Repository, "performanceTier.performanceExtents",
            repository => $"{repository.Items("performanceTier.performanceExtents").Count(Abnormal)} extent(s) affected", bad => new(
                Severity.Warning, $"{Count(bad, "scale-out repository has", "scale-out repositories have")} an extent in maintenance or sealed",
                "New backups do not go to these extents, and backups on an extent in maintenance cannot be restored.",
                "Finish the maintenance or the evacuation, and set the extents back to normal."));

        RuleFor("capacity-tier-encrypted", category, "Capacity tiers are encrypted", repositories,
            repository => repository.Bool("capacityTier.isEnabled") == true && repository.Bool("capacityTier.encryption.isEnabled") == false,
            NameKind.Repository, "performanceTier", _ => null, bad => new(
                Severity.Warning, $"{Count(bad, "capacity tier is", "capacity tiers are")} not encrypted",
                "Backups leave the site without encryption, unless the jobs encrypt them.",
                "Enable the encryption of the capacity tier, and keep the password in a safe place."));

        static bool Abnormal(JsonElement extent) =>
            extent.Items("status").Any(status => status.ValueKind == JsonValueKind.String && status.GetString() != "Normal");
    }

    // ----- Jobs ----------------------------------------------------------------------------------------------

    /// <summary>The storage settings of a job. Their place depends on the type of the job.</summary>
    private static JsonElement? Storage(JsonElement job) => job.At("storage") ?? job.At("target") ?? job.At("backupRepository");

    private static bool? Encrypted(JsonElement job) => Storage(job)?.Bool("advancedSettings.storageData.encryption.isEnabled");

    private static bool? HealthChecked(JsonElement job) => Storage(job)?.Bool("advancedSettings.backupHealth.isEnabled");

    private static bool? ApplicationAware(JsonElement job) => job.Bool("guestProcessing.appAwareProcessing.isEnabled");

    /// <summary>The jobs that have the setting. Null when there are jobs and none of them says.</summary>
    private static List<JsonElement>? Known(IReadOnlyList<JsonElement>? jobs, Func<JsonElement, bool?> setting)
    {
        var known = jobs?.Where(job => setting(job) is not null).ToList();
        return known is { Count: 0 } && jobs!.Count > 0 ? null : known;
    }

    private void CheckJobs()
    {
        const HealthCategory category = HealthCategory.Jobs;
        var states = _data.List(VbrResources.JobStates);
        var active = states?.Where(job => job.Str("status") != "Disabled").ToList();
        var jobs = _data.List(VbrResources.Jobs)?.Where(job => job.Bool("isDisabled") != true).ToList();

        RuleFor("jobs-last-result", category, "The last run of every job succeeded", active,
            job => job.Str("lastResult") == "Failed", NameKind.Job, "lastResult", _ => null, bad => new(
                Severity.Warning, $"The last run of {Count(bad, "job", "jobs")} failed",
                "The machines of these jobs have no new restore point.",
                "Read the last session of each job, and correct the cause."));

        RuleFor("jobs-scheduled", category, "Every enabled job runs", active,
            job => job.Str("status") != "Running" && string.IsNullOrEmpty(job.Str("nextRunPolicy")) && job.Date("nextRun") is null
                && (job.Date("lastRun") is not { } lastRun || (_now - lastRun).TotalDays > 7),
            NameKind.Job, "status", job => job.Date("lastRun") is { } lastRun && lastRun.Year > 2000 ? $"last run {(int)(_now - lastRun).TotalDays} days ago" : "never ran",
            bad => new(
                Severity.Warning, $"{Count(bad, "enabled job has", "enabled jobs have")} no next run",
                "The job looks active, but nothing starts it.",
                "Schedule the jobs, or disable those that are no longer needed."));

        RuleFor("jobs-disabled", category, "No job is disabled", states,
            job => job.Str("status") == "Disabled", NameKind.Job, "status", _ => null, bad => new(
                Severity.Info, $"{Count(bad, "job is", "jobs are")} disabled",
                "Their machines are not protected by these jobs.",
                "Check that this is intended. Delete the jobs that are no longer used."));

        RuleFor("jobs-encrypted", category, "Backups are encrypted", Known(jobs, Encrypted),
            job => Encrypted(job) == false, NameKind.Job, "id", _ => null, bad => new(
                Severity.Warning, $"{Count(bad, "job does", "jobs do")} not encrypt the backups",
                "Anyone who copies the backup files can read the data in them.",
                "Enable encryption in the storage settings of the jobs, and enable password loss protection."));

        RuleFor("jobs-health-check", category, "Backup files are checked regularly", Known(jobs, HealthChecked),
            job => HealthChecked(job) == false, NameKind.Job, "id", _ => null, bad => new(
                Severity.Info, $"{Count(bad, "job has", "jobs have")} no backup health check",
                "Damage to the backup files on the storage is found only during a restore.",
                "Enable the storage-level corruption guard in the maintenance settings of the jobs."));

        RuleFor("jobs-reverse-incremental", category, "No job uses reverse incremental", jobs,
            job => Storage(job)?.Str("advancedSettings.backupModeType") == "ReverseIncremental", NameKind.Job, "id", _ => null, bad => new(
                Severity.Warning, $"{Count(bad, "job uses", "jobs use")} the reverse incremental mode",
                "The mode is deprecated, and needs about three times the disk operations of a forward incremental backup.",
                "Change the jobs to forward incremental, with a synthetic or active full backup if needed."));

        RuleFor("jobs-retention", category, "Jobs keep at least 7 restore points or days", jobs,
            job => Storage(job)?.Num("retentionPolicy.quantity") is < 7 && Storage(job)?.Str("retentionPolicy.type") is "RestorePoints" or "Days",
            NameKind.Job, "id", job => $"{Storage(job)?.Num("retentionPolicy.quantity")} {(Storage(job)?.Str("retentionPolicy.type") == "Days" ? "days" : "restore points")}", bad => new(
                Severity.Warning, $"{Count(bad, "job keeps", "jobs keep")} less than 7 restore points or days",
                "A problem that is found after a week can no longer be restored from before it began.",
                "Increase the retention, or make sure that a backup copy keeps the data longer."));

        RuleFor("jobs-application-aware", category, "Application-aware processing is enabled", Known(jobs, ApplicationAware),
            job => ApplicationAware(job) == false, NameKind.Job, "id", _ => null, bad => new(
                Severity.Info, $"{Count(bad, "job does", "jobs do")} not use application-aware processing",
                "Databases and directory services are saved in a crash-consistent state only.",
                "Enable application-aware processing for jobs that contain databases, Exchange or domain controllers."));
    }

    private void CheckSessions(SessionStatistics? sessions)
    {
        const HealthCategory category = HealthCategory.Jobs;
        var rate = sessions?.SuccessRate;
        Rule("session-success-rate", category, "At least 95% of the job sessions succeed", rate is null ? null : rate < 95, () => new(
            rate < 80 ? Severity.Critical : Severity.Warning,
            "Too many job sessions fail",
            $"{rate}% of the sessions of the last {_options.WindowDays} days ended without a failure ({sessions!.Failed} of {sessions.Finished} failed).",
            "Start with the jobs that have the lowest rate in the job session table.",
            sessions.Jobs.Where(job => job.Failed > 0).OrderByDescending(job => job.Failed).Take(20)
                .Select(job => new AffectedObject(NameKind.Job, job.Name, $"{job.Failed} of {job.Finished} failed")).ToList()));
    }

    // ----- Security ------------------------------------------------------------------------------------------

    private string? PracticeStatus(string key) =>
        Practices().Where(item => BestPractices.Is(item.Name, key)).Select(item => item.Status).FirstOrDefault();

    private List<(string Name, string Status, string Note)> Practices() =>
        // The list is "items" up to revision 1.3-rev2, and a page with "data" and the key of the check since 1.3-rev3.
        _data.Object(VbrResources.BestPractices) is { } answer
            ? answer.Items("items").Concat(answer.Items("data"))
                .Select(item => (item.Str("type") ?? item.Str("bestPractice") ?? None, item.Str("status") ?? None, item.Str("note") ?? ""))
                .ToList()
            : [];

    private void CheckCompliance()
    {
        const HealthCategory category = HealthCategory.Security;
        var practices = Practices();
        var violated = practices.Where(item => item.Status == "Violation").ToList();
        var analyzed = practices.Any(item => item.Status is "OK" or "Violation");

        Rule("compliance-analyzed", category, "The Security & Compliance Analyzer runs", practices.Count == 0 ? null : !analyzed, () => new(
            Severity.Warning, "The Security & Compliance Analyzer has never run",
            "The backup server can check its own security settings, but it has no result.",
            "Run the Security & Compliance Analyzer from the backup console, and schedule it daily."));

        Rule("compliance", category, "The security best practices are followed", analyzed ? violated.Count > 0 : null, () => new(
            Severity.Warning, $"{violated.Count} security best {(violated.Count == 1 ? "practice is" : "practices are")} not followed",
            $"The Security & Compliance Analyzer of the backup server checked {practices.Count(item => item.Status is "OK" or "Violation")} best practices.",
            "Open the Security & Compliance Analyzer in the backup console. Apply each practice, or suppress it there with a note.",
            violated.Select(item => new AffectedObject(NameKind.Plain, BestPractices.Label(item.Name))).ToList())
        {
            Penalty = Math.Min(28, 2 + 2 * violated.Count),
        });

        // The same check is part of the analyzer. Say it once.
        var mfa = PracticeStatus(BestPractices.Mfa) is "OK" or "Violation" ? null : _data.Object(VbrResources.SecuritySettings)?.Bool("mfaEnabled");
        if (mfa is not null)
        {
            Rule("mfa", category, "Multi-factor authentication is enabled", mfa == false, () => new(
                Severity.Warning, "Multi-factor authentication is disabled for the backup console",
                "A stolen password is enough to delete the backups.",
                "Enable MFA in the users and roles settings of the backup server."));
        }
    }

    private void CheckMalware()
    {
        const HealthCategory category = HealthCategory.Security;
        var open = _data.List(VbrResources.MalwareEvents)?.Where(item => item.Str("state") != "FalsePositive").ToList();

        MalwareRule("malware-infected", "No machine is marked as infected", "Infected", Severity.Critical, "marked as infected",
            "The backups of these machines can contain malware. A restore can bring it back.",
            "Isolate the machines, and scan the restore points before any restore.");
        MalwareRule("malware-suspicious", "No machine is marked as suspicious", "Suspicious", Severity.Warning, "marked as suspicious",
            "The backup server found signs of ransomware, such as encrypted data or known file extensions.",
            "Check the machines. Mark the event as a false positive if there is no threat.");

        void MalwareRule(string id, string title, string severity, Severity result, string text, string detail, string recommendation)
        {
            var machines = open?.Where(item => item.Str("severity") == severity)
                .GroupBy(item => item.Str("machine.displayName") ?? None)
                .Select(group => new AffectedObject(NameKind.Machine, group.Key, $"{group.Count()} event(s)"))
                .ToList();
            Rule(id, category, title, machines is null ? null : machines.Count > 0, () => new(
                result, $"{machines!.Count} {(machines.Count == 1 ? "machine was" : "machines were")} {text}",
                $"{detail} Period: the last {_options.WindowDays} days.", recommendation, machines));
        }
    }

    // ----- Report parts --------------------------------------------------------------------------------------

    private HealthMetrics Metrics(SessionStatistics? sessions)
    {
        var states = _data.List(VbrResources.JobStates);
        var sized = _repositories?.Where(repository => repository.UsedPercent is not null).ToList();
        var practices = Practices().Where(item => item.Status is "OK" or "Violation").ToList();
        return new HealthMetrics(
            states?.Count,
            states?.Count(job => job.Str("status") != "Disabled" && job.Str("lastResult") == "Failed"),
            sessions?.SuccessRate,
            sized is { Count: > 0 } ? sized.Sum(repository => repository.CapacityGb!.Value) : null,
            sized is { Count: > 0 } ? sized.Sum(repository => repository.FreeGb!.Value) : null,
            LicenseUse()?.Percent,
            DaysUntil(LicenseDate("expirationDate")),
            practices.Count == 0 ? null : (int)Math.Round(100.0 * practices.Count(item => item.Status == "OK") / practices.Count));
    }

    private List<Kpi> Kpis(SessionStatistics? sessions)
    {
        var kpis = new List<Kpi>();

        var states = _data.List(VbrResources.JobStates);
        kpis.Add(states is null
            ? new Kpi("Jobs", None, "Not collected", Tone.Neutral)
            : new Kpi("Jobs", $"{states.Count}", $"{states.Count(job => job.Str("status") == "Disabled")} disabled", Tone.Neutral));

        kpis.Add(sessions?.SuccessRate is not { } rate
            ? new Kpi("Session success", None, "No finished session", Tone.Neutral)
            : new Kpi("Session success", $"{rate}%", $"{sessions.Finished} sessions in {_options.WindowDays} days", rate >= 95 ? Tone.Good : rate >= 80 ? Tone.Warning : Tone.Critical));

        var sized = _repositories?.Where(repository => repository.UsedPercent is not null).ToList() ?? [];
        var capacity = sized.Sum(repository => repository.CapacityGb!.Value);
        var usedPercent = capacity > 0 ? (int)Math.Round((capacity - sized.Sum(repository => repository.FreeGb!.Value)) / capacity * 100) : (int?)null;
        kpis.Add(_repositories is null
            ? new Kpi("Repositories", None, "Not collected", Tone.Neutral)
            : new Kpi("Repositories", $"{_repositories.Count}", usedPercent is null ? "No capacity data" : $"{Size(capacity)}, {usedPercent}% used",
                usedPercent is null ? Tone.Neutral : usedPercent >= _options.RepositoryCriticalPercent ? Tone.Critical : usedPercent >= _options.RepositoryWarningPercent ? Tone.Warning : Tone.Good));

        kpis.Add(LicenseUse() is not { } license
            ? new Kpi("License use", None, "No license count", Tone.Neutral)
            : new Kpi("License use", $"{license.Percent}%", $"{Number(license.Used)} / {Number(license.Licensed)} {license.Unit}",
                license.Percent >= 95 ? Tone.Critical : license.Percent >= 80 ? Tone.Warning : Tone.Good));

        var checkedPractices = Practices().Where(item => item.Status is "OK" or "Violation").ToList();
        if (checkedPractices.Count == 0)
        {
            kpis.Add(new Kpi("Security compliance", None, "The analyzer has no result", Tone.Neutral));
        }
        else
        {
            var passed = checkedPractices.Count(item => item.Status == "OK");
            var percent = (int)Math.Round(100.0 * passed / checkedPractices.Count);
            kpis.Add(new Kpi("Security compliance", $"{percent}%", $"{passed} / {checkedPractices.Count} best practices", percent >= 80 ? Tone.Good : percent >= 50 ? Tone.Warning : Tone.Critical));
        }

        return kpis;
    }

    private IEnumerable<ReportSection> Sections(SessionStatistics? sessions)
    {
        yield return new ReportSection("server", "Backup server", null, [new("Setting"), new("Value")], ServerRows());

        if (_data.Object(VbrResources.License) is { } license)
        {
            yield return new ReportSection("license", "License", null,
                [new("Licensed to", NameKind.Customer), new("Edition"), new("Type"), new("Status"), new("Expires"), new("Used", Numeric: true), new("Licensed", Numeric: true), new("Unit"), new("Support until"), new("Automatic update")],
                [[license.Str("licensedTo") ?? None, license.Str("edition") ?? None, license.Str("type") ?? None, license.Str("status") ?? None, Day(LicenseDate("expirationDate")),
                    LicenseUse() is { } use ? Number(use.Used) : None, LicenseUse() is { } limit ? Number(limit.Licensed) : None, LicenseUse()?.Unit ?? None,
                    Day(LicenseDate("supportExpirationDate")), YesNo(license.Bool("autoUpdateEnabled"))]]);
        }

        if (_data.List(VbrResources.ManagedServers) is { } servers)
        {
            yield return new ReportSection("servers", "Managed servers", null,
                [new("Name", NameKind.Server), new("Type"), new("Status"), new("Components"), new("Backup server")],
                Rows(servers, server => [server.Str("name") ?? None, server.Str("type") ?? None, server.Str("status") ?? None, server.Str("updatesState") ?? None, YesNo(server.Bool("isBackupServer"))]));
        }

        if (_data.List(VbrResources.Proxies) is { } proxies)
        {
            var states = (_data.List(VbrResources.ProxyStates) ?? []).GroupBy(state => state.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First());
            yield return new ReportSection("proxies", "Backup proxies", null,
                [new("Name", NameKind.Proxy), new("Type"), new("Host", NameKind.Server), new("Transport mode"), new("Concurrent tasks", Numeric: true), new("Online"), new("Disabled")],
                Rows(proxies, proxy =>
                {
                    JsonElement? state = states.TryGetValue(proxy.Str("id") ?? "", out var found) ? found : null;
                    var host = state?.Str("hostName") ?? proxy.Str("server.hostName") ?? _hostNames.GetValueOrDefault(proxy.Str("server.hostId") ?? "", None);
                    return [proxy.Str("name") ?? None, proxy.Str("type") ?? None, host, proxy.Str("server.transportMode") ?? None, Number(proxy.Num("server.maxTaskCount")), YesNo(state?.Bool("isOnline")), YesNo(state?.Bool("isDisabled"))];
                }));
        }

        if (_repositories is not null)
        {
            yield return new ReportSection("repositories", "Repositories", "Object storage has no fixed capacity. A dash under Immutable means that the REST API does not say.",
                [new("Name", NameKind.Repository), new("Type"), new("Host", NameKind.Server), new("Capacity", Numeric: true), new("Free", Numeric: true), new("Used", Numeric: true), new("Immutable"), new("Immutable days", Numeric: true), new("Task limit", Numeric: true), new("Per-machine files"), new("Online")],
                _repositories.Select(repository => (IReadOnlyList<string>)
                [
                    repository.Name, repository.Type, repository.Host, repository.CapacityGb > 0 ? Size(repository.CapacityGb.Value) : None, repository.UsedPercent is null ? None : Size(repository.FreeGb!.Value),
                    repository.UsedPercent is { } used ? $"{used}%" : None, YesNo(repository.Immutable), repository.Immutable == true ? Number(repository.ImmutableDays) : None,
                    Number(repository.MaxTasks), YesNo(repository.PerMachine), YesNo(repository.Online),
                ]).ToList());
        }

        if (_data.List(VbrResources.ScaleOutRepositories) is { Count: > 0 } scaleOut)
        {
            yield return new ReportSection("sobr", "Scale-out repositories", null,
                [new("Name", NameKind.Repository), new("Extents", Numeric: true), new("Placement"), new("Capacity tier"), new("Copy"), new("Move"), new("Move after days", Numeric: true), new("Capacity tier encrypted"), new("Archive tier")],
                Rows(scaleOut, item =>
                [
                    item.Str("name") ?? None, $"{item.Items("performanceTier.performanceExtents").Count()}", item.Str("placementPolicy.type") ?? None, YesNo(item.Bool("capacityTier.isEnabled")),
                    YesNo(item.Bool("capacityTier.copyPolicyEnabled")), YesNo(item.Bool("capacityTier.movePolicyEnabled")), Number(item.Num("capacityTier.operationalRestorePeriodDays")),
                    YesNo(item.Bool("capacityTier.encryption.isEnabled")), YesNo(item.Bool("archiveTier.isEnabled")),
                ]));
        }

        if (_data.List(VbrResources.JobStates) is { } jobStates)
        {
            var models = (_data.List(VbrResources.Jobs) ?? []).GroupBy(job => job.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First());
            yield return new ReportSection("jobs", "Jobs", null,
                [new("Name", NameKind.Job), new("Type"), new("Status"), new("Last result"), new("Last run"), new("Repository", NameKind.Repository), new("Objects", Numeric: true), new("Retention"), new("GFS"), new("Encrypted"), new("Health check")],
                Rows(jobStates, job =>
                {
                    JsonElement? model = models.TryGetValue(job.Str("id") ?? "", out var found) ? found : null;
                    var storage = model is { } value ? Storage(value) : null;
                    var retention = storage?.Num("retentionPolicy.quantity") is { } quantity ? $"{Number(quantity)} {RetentionUnit(storage?.Str("retentionPolicy.type"))}" : None;
                    return
                    [
                        job.Str("name") ?? None, job.Str("type") ?? None, job.Str("status") ?? None, job.Str("lastResult") ?? None, Moment(job.Date("lastRun")), job.Str("repositoryName") ?? None,
                        Number(job.Num("objectsCount")), retention, YesNo(storage?.Bool("gfsPolicy.isEnabled")), YesNo(model is { } encrypted ? Encrypted(encrypted) : null), YesNo(model is { } health ? HealthChecked(health) : null),
                    ];
                }));
        }

        if (sessions is not null)
        {
            yield return new ReportSection("sessions", $"Job sessions of the last {_options.WindowDays} days", "Read and transferred are averages for one session. The success rate counts a session with a warning as a success.",
                [new("Job", NameKind.Job), new("Sessions", Numeric: true), new("Success", Numeric: true), new("Warning", Numeric: true), new("Failed", Numeric: true), new("Success rate", Numeric: true), new("Shortest", Numeric: true), new("Average", Numeric: true), new("Longest", Numeric: true), new("Read", Numeric: true), new("Transferred", Numeric: true)],
                sessions.Jobs.Select(job => (IReadOnlyList<string>)
                [
                    job.Name, $"{job.Finished}", $"{job.Succeeded}", $"{job.Warnings}", $"{job.Failed}", job.SuccessRate is { } rate ? $"{rate}%" : None, Duration(job.Shortest), Duration(job.Average), Duration(job.Longest),
                    job.AverageRead is { } read ? Size(read / 1_073_741_824) : None, job.AverageTransferred is { } moved ? Size(moved / 1_073_741_824) : None,
                ]).ToList());
        }

        if (Practices() is { Count: > 0 } practices)
        {
            yield return new ReportSection("compliance", "Security best practices",
                _data.Object(VbrResources.AnalyzerLastRun)?.Date("creationTime") is { } run ? $"Last analysis: {Moment(run)}." : null,
                [new("Best practice"), new("Status"), new("Note", NameKind.FreeText)],
                practices.OrderBy(item => item.Status == "Violation" ? 0 : item.Status == "OK" ? 2 : 1).Select(item => (IReadOnlyList<string>)[BestPractices.Label(item.Name), item.Status, item.Note]).ToList());
        }

        if (_data.List(VbrResources.MalwareEvents) is { Count: > 0 } events)
        {
            yield return new ReportSection("malware", $"Malware events of the last {_options.WindowDays} days", events.Count > 200 ? $"The newest 200 of {events.Count} events." : null,
                [new("Detected"), new("Machine", NameKind.Machine), new("Type"), new("Severity"), new("State")],
                events.OrderByDescending(item => item.Date("detectionTimeUtc")).Take(200).Select(item => (IReadOnlyList<string>)
                    [Moment(item.Date("detectionTimeUtc")), item.Str("machine.displayName") ?? None, item.Str("type") ?? None, item.Str("severity") ?? None, item.Str("state") ?? None]).ToList());
        }

        if (_data.List(VbrResources.Users) is { } users)
        {
            yield return new ReportSection("users", "Users and roles", null,
                [new("Name", NameKind.User), new("Type"), new("Roles"), new("Service account")],
                Rows(users, user => [user.Str("name") ?? None, user.Str("type") ?? None, string.Join(", ", user.Items("roles").Select(role => role.Str("name"))), YesNo(user.Bool("isServiceAccount"))]));
        }
    }

    private List<IReadOnlyList<string>> ServerRows()
    {
        var info = _data.Object(VbrResources.ServerInfo);
        var backup = _data.Object(VbrResources.ConfigBackup);
        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Version", info?.Str("buildVersion") ?? None },
            new[] { "Patches", info?.Items("patches").Select(patch => patch.ToString()).ToList() is { Count: > 0 } patches ? string.Join(", ", patches) : None },
            new[] { "Platform", info?.Str("platform") ?? None },
            new[] { "Configuration database", string.Join(" ", new[] { info?.Str("databaseVendor"), info?.Str("sqlServerVersion") }.Where(part => !string.IsNullOrEmpty(part))) is { Length: > 0 } database ? database : None },
            new[] { "Configuration backup", backup is null ? "Not collected" : YesNo(backup.Value.Bool("isEnabled")) },
            new[] { "Configuration backup encrypted", YesNo(backup?.Bool("encryption.isEnabled")) },
            new[] { "Last configuration backup", Moment(backup?.Date("lastSuccessfulBackup.lastSuccessfulTime")) },
            new[] { "Configuration restore points", Number(backup?.Num("restorePointsToKeep")) },
            new[] { "Multi-factor authentication", YesNo(_data.Object(VbrResources.SecuritySettings)?.Bool("mfaEnabled")) },
            new[] { "High availability cluster", _data.Object(VbrResources.HighAvailability) is { } cluster ? cluster.Bool("states.isOnline") == false ? "Offline" : "Yes" : "No" },
        };
        return rows;
    }

    // ----- Helpers -------------------------------------------------------------------------------------------

    private sealed record Draft(Severity Severity, string Title, string Detail, string Recommendation, IReadOnlyList<AffectedObject>? Objects = null)
    {
        public int? Penalty { get; init; }
    }

    /// <param name="failed">Null when the data for the rule is missing.</param>
    private void Rule(string id, HealthCategory category, string title, bool? failed, Func<Draft> describe)
    {
        _checks.Add(new CheckResult(id, category, title, failed switch { null => CheckOutcome.NotEvaluated, true => CheckOutcome.Failed, false => CheckOutcome.Passed }));
        if (failed != true)
            return;

        var draft = describe();
        _findings.Add(new Finding(id, category, draft.Severity, draft.Title, draft.Detail, draft.Recommendation, draft.Objects ?? [], draft.Penalty ?? draft.Severity switch
        {
            Severity.Critical => CriticalPenalty,
            Severity.Warning => WarningPenalty,
            _ => InfoPenalty,
        }));
    }

    /// <param name="property">The property that the rule reads. When no item has it, the rule is not evaluated.</param>
    private void RuleFor(
        string id, HealthCategory category, string title, IReadOnlyList<JsonElement>? items, Func<JsonElement, bool> isBad, NameKind kind,
        string property, Func<JsonElement, string?> note, Func<IReadOnlyList<JsonElement>, Draft> describe)
    {
        // An older revision of the REST API leaves a property out. Then nobody knows, and "passed" would be a lie.
        var known = items is not null && (items.Count == 0 || items.Any(item => item.At(property) is not null));
        var bad = known ? items!.Where(isBad).ToList() : null;
        Rule(id, category, title, bad is null ? null : bad.Count > 0, () =>
            describe(bad!) with { Objects = bad!.Select(item => new AffectedObject(kind, item.Str("name") ?? None, note(item))).ToList() });
    }

    private void RuleForRepositories(
        string id, string title, bool collected, Func<RepositoryRow, bool> isBad, Func<RepositoryRow, string?> note, Func<IReadOnlyList<RepositoryRow>, Draft> describe)
    {
        var bad = collected ? _repositories?.Where(isBad).ToList() : null;
        Rule(id, HealthCategory.Repositories, title, bad is null ? null : bad.Count > 0, () =>
            describe(bad!) with { Objects = bad!.Select(item => new AffectedObject(NameKind.Repository, item.Name, note(item))).ToList() });
    }

    private static Dictionary<string, string> ById(IEnumerable<JsonElement> items, string path) =>
        items.GroupBy(item => item.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First().Str(path) ?? None);

    private static List<IReadOnlyList<string>> Rows(IEnumerable<JsonElement> items, Func<JsonElement, IReadOnlyList<string>> row) =>
        items.OrderBy(item => item.Str("name"), StringComparer.OrdinalIgnoreCase).Select(row).ToList();

    private static bool? Not(bool? value) => value is null ? null : !value;

    private int? DaysUntil(DateTimeOffset? date) => date is { Year: > 2000 } value ? (int)Math.Floor((value - _now).TotalDays) : null;

    private static string Count<T>(IReadOnlyCollection<T> items, string one, string many) => $"{items.Count} {(items.Count == 1 ? one : many)}";

    private static string RetentionUnit(string? type) => type switch { "RestorePoints" => "restore points", null => "", _ => type.ToLowerInvariant() };

    private static string YesNo(bool? value) => value switch { true => "Yes", false => "No", null => None };

    private static string Number(double? value) => value is null ? None : value.Value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset? date) => date is { Year: > 2000 } value ? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : None;

    private static string Moment(DateTimeOffset? date) => date is { Year: > 2000 } value ? value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : None;

    private static string Duration(TimeSpan? value) => value is null ? None : $"{(int)value.Value.TotalHours}:{value.Value:mm\\:ss}";

    /// <param name="gigabytes">Binary gigabytes, as the VBR REST API counts them.</param>
    private static string Size(double gigabytes) =>
        gigabytes >= 1024 ? $"{(gigabytes / 1024).ToString("0.0", CultureInfo.InvariantCulture)} TB"
        : gigabytes >= 1 || gigabytes == 0 ? $"{gigabytes.ToString("0.#", CultureInfo.InvariantCulture)} GB"
        : $"{(gigabytes * 1024).ToString("0.#", CultureInfo.InvariantCulture)} MB";
}
