namespace BaptisteTellier.Plugin.HealthCheck.Settings;

public enum ScheduleMode
{
    Disabled,
    Daily,
    Weekly,
}

public enum EmailMode
{
    Never,

    /// <summary>Only when a server has a critical finding or could not be checked.</summary>
    OnProblems,
    Always,
}

/// <summary>What an administrator configures. The SDK keeps it under the data root of the plugin. It holds no secret.</summary>
public sealed class HealthCheckSettings
{
    public ScheduleMode Schedule { get; set; } = ScheduleMode.Disabled;

    /// <summary>The day of a weekly schedule.</summary>
    public DayOfWeek ScheduleDay { get; set; } = DayOfWeek.Monday;

    /// <summary>The hour of the schedule, in the time zone of the VSPC server.</summary>
    public int ScheduleHour { get; set; } = 6;

    /// <summary>When the schedule was last changed: an occurrence before it is not made up for.</summary>
    public DateTimeOffset ScheduleChangedAt { get; set; }

    /// <summary>How many days of sessions and events a report covers.</summary>
    public int WindowDays { get; set; } = 7;

    /// <summary>How many reports are kept for each backup server.</summary>
    public int KeepReports { get; set; } = 30;

    public int RepositoryWarningPercent { get; set; } = 80;

    public int RepositoryCriticalPercent { get; set; } = 90;

    /// <summary>
    /// The backup servers that are not analyzed. The exceptions are stored and not the choices, so that a server that a
    /// new customer connects is analyzed without anyone thinking of it.
    /// </summary>
    public List<Guid> ExcludedServers { get; set; } = [];

    // The pages that have an entry in the Home menu of the portal. The menu of the plugin itself always has them all, so
    // only the dashboard is there until the administrator chooses more. ui-script/portal-menu.js has the same defaults.
    public bool ServersInPortalMenu { get; set; }
    public bool DashboardInPortalMenu { get; set; } = true;
    public bool ReportsInPortalMenu { get; set; }

    public bool RaiseAlarms { get; set; } = true;

    public EmailMode Email { get; set; } = EmailMode.Never;

    /// <summary>An extra mailbox, on top of the portal administrators.</summary>
    public string? NotificationAddress { get; set; }
}
