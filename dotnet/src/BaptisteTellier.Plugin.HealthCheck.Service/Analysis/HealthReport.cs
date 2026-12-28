namespace BaptisteTellier.Plugin.HealthCheck.Analysis;

public enum Severity
{
    Info,
    Warning,
    Critical,
}

public enum HealthCategory
{
    BackupServer,
    License,
    Infrastructure,
    Repositories,
    Jobs,
    Security,
}

public enum CheckOutcome
{
    Passed,
    Failed,
    NotEvaluated,
}

/// <summary>What a value names. An anonymized report replaces every value whose kind is not <see cref="Plain"/>.</summary>
public enum NameKind
{
    Plain,
    Server,
    Repository,
    Proxy,
    Job,
    User,
    Machine,
    Customer,

    /// <summary>Free text of the backup server. It can hold any name, so an anonymized report leaves it out.</summary>
    FreeText,
}

public sealed record AffectedObject(NameKind Kind, string Name, string? Note = null);

/// <remarks>
/// <see cref="Title"/>, <see cref="Detail"/>, <see cref="Recommendation"/> and the notes of the objects never hold
/// a name: names go to <see cref="Objects"/>, or the anonymized report would leak them.
/// </remarks>
public sealed record Finding(
    string Id,
    HealthCategory Category,
    Severity Severity,
    string Title,
    string Detail,
    string Recommendation,
    IReadOnlyList<AffectedObject> Objects,
    int Penalty);

public sealed record CheckResult(string Id, HealthCategory Category, string Title, CheckOutcome Outcome);

public enum Tone
{
    Neutral,
    Good,
    Warning,
    Critical,
}

public sealed record Kpi(string Label, string Value, string Note, Tone Tone);

public sealed record ReportColumn(string Title, NameKind Kind = NameKind.Plain, bool Numeric = false);

public sealed record ReportSection(string Id, string Title, string? Note, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record ReportGap(string Resource, string Reason);

/// <summary>The figures that the dashboard compares between servers. Null: not collected.</summary>
public sealed record HealthMetrics(
    int? Jobs, int? FailedJobs, int? SessionSuccessPercent, double? CapacityGb, double? FreeGb, int? LicenseUsedPercent, int? LicenseDaysLeft, int? CompliancePercent);

public sealed record HealthReport
{
    public required string ServerName { get; init; }
    public required string CompanyName { get; init; }
    public required string ServerVersion { get; init; }
    public required string ApiVersion { get; init; }
    public required DateTimeOffset GeneratedAt { get; init; }
    public required int WindowDays { get; init; }
    public required int Score { get; init; }
    public required HealthMetrics Metrics { get; init; }
    public required IReadOnlyList<Kpi> Kpis { get; init; }
    public required IReadOnlyList<Finding> Findings { get; init; }
    public required IReadOnlyList<CheckResult> Checks { get; init; }
    public required IReadOnlyList<ReportSection> Sections { get; init; }

    /// <summary>The most job sessions that ran at once, by day (Monday first) and hour. Empty when not collected.</summary>
    public required IReadOnlyList<IReadOnlyList<int>> Concurrency { get; init; }

    public required IReadOnlyList<ReportGap> Gaps { get; init; }
    public bool Anonymized { get; init; }

    public int Count(Severity severity) => Findings.Count(finding => finding.Severity == severity);
}
