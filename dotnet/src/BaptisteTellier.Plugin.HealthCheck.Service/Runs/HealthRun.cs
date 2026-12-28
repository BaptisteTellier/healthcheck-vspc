namespace BaptisteTellier.Plugin.HealthCheck.Runs;

public enum RunState
{
    Queued,
    Running,
    Completed,
    Failed,
}

public enum RunTrigger
{
    Manual,
    Scheduled,
}

/// <summary>One health check of one backup server. The report itself is in <see cref="HealthRunReport"/>, so that a list stays cheap.</summary>
public sealed class HealthRun
{
    public required Guid Id { get; init; }
    public required Guid BackupServerUid { get; init; }
    public required Guid AgentUid { get; init; }
    public required Guid OrganizationUid { get; init; }
    public required string ServerName { get; init; }
    public required string CompanyName { get; init; }
    public required RunTrigger Trigger { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public RunState State { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int? Score { get; set; }
    public int Criticals { get; set; }
    public int Warnings { get; set; }
    public int Infos { get; set; }
    public string? Error { get; set; }

    // The figures of the dashboard, copied from the report. Null: not collected.
    public int? Jobs { get; set; }
    public int? FailedJobs { get; set; }
    public int? SessionSuccessPercent { get; set; }
    public double? CapacityGb { get; set; }
    public double? FreeGb { get; set; }
    public int? LicenseUsedPercent { get; set; }
    public int? LicenseDaysLeft { get; set; }
    public int? CompliancePercent { get; set; }
}

/// <summary>One finding of a run, without its details, so that the dashboard can count it over all servers.</summary>
public sealed class HealthRunFinding
{
    public required Guid RunId { get; init; }
    public required string CheckId { get; init; }
    public required string CheckTitle { get; init; }
    public required bool Critical { get; init; }
    public required bool Warning { get; init; }
}

public sealed class HealthRunReport
{
    public required Guid RunId { get; init; }

    /// <summary>The report as JSON, compressed with gzip.</summary>
    public required byte[] Content { get; init; }
}

/// <summary>The stored names. They do not follow a renamed member, and an unknown one fails loudly.</summary>
public static class RunNames
{
    public static string ToStored(RunState state) => state switch
    {
        RunState.Queued => "queued",
        RunState.Running => "running",
        RunState.Completed => "completed",
        RunState.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static RunState ParseState(string stored) => stored switch
    {
        "queued" => RunState.Queued,
        "running" => RunState.Running,
        "completed" => RunState.Completed,
        "failed" => RunState.Failed,
        _ => throw new InvalidOperationException($"The store holds the run state '{stored}', which this version does not know."),
    };

    public static string ToStored(RunTrigger trigger) => trigger switch
    {
        RunTrigger.Manual => "manual",
        RunTrigger.Scheduled => "scheduled",
        _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, null),
    };

    public static RunTrigger ParseTrigger(string stored) => stored switch
    {
        "manual" => RunTrigger.Manual,
        "scheduled" => RunTrigger.Scheduled,
        _ => throw new InvalidOperationException($"The store holds the run trigger '{stored}', which this version does not know."),
    };
}
