using System.Net.Mail;
using BaptisteTellier.Plugin.HealthCheck.Notifications;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using Grpc.Core;
using Veeam.VSPC.Plugin.SDK.Audit;
using Veeam.VSPC.Plugin.SDK.Notifications;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;
using Veeam.VSPC.Plugin.SDK.WebUi;
using Latest = BaptisteTellier.Plugin.HealthCheck.WebUi.Api.v_latest.Models;

namespace BaptisteTellier.Plugin.HealthCheck.WebUi.Api;

public sealed class SettingsControllerImpl : CVeeamControllerImplementationBase
{
    private readonly IPluginSettings<HealthCheckSettings> _settings;
    private readonly IPluginEmailNotifier _notifier;
    private readonly IVspcAuditLog _audit;
    private readonly TimeProvider _clock;

    public SettingsControllerImpl(IPluginSettings<HealthCheckSettings> settings, IPluginEmailNotifier notifier, IVspcAuditLog audit, TimeProvider clock)
    {
        _settings = settings;
        _notifier = notifier;
        _audit = audit;
        _clock = clock;
    }

    public Task<VeeamActionResult<Latest.PluginSettings>> GetSettings() =>
        Task.FromResult<VeeamActionResult<Latest.PluginSettings>>(ToDto(_settings.Get(PluginOwners.Provider)));

    public async Task<VeeamActionResult<Latest.PluginSettings>> SaveSettings(Latest.PluginSettings body)
    {
        if (Problem(body) is { } problem)
            return BadRequest(problem);

        var address = string.IsNullOrWhiteSpace(body.NotificationAddress) ? null : body.NotificationAddress.Trim();
        var diff = new VspcAuditDiff();
        var updated = await _settings.UpdateAsync(
            PluginOwners.Provider,
            settings =>
            {
                var schedule = ToDomain(body.Schedule);
                var day = ToDomain(body.ScheduleDay);
                var email = ToDomain(body.Email);
                diff.Track("Schedule", $"{settings.Schedule}", $"{schedule}")
                    .Track("Schedule day", $"{settings.ScheduleDay}", $"{day}")
                    .Track("Schedule hour", settings.ScheduleHour, body.ScheduleHour)
                    .Track("Days covered", settings.WindowDays, body.WindowDays)
                    .Track("Reports kept", settings.KeepReports, body.KeepReports)
                    .Track("Repository warning", settings.RepositoryWarningPercent, body.RepositoryWarningPercent)
                    .Track("Repository critical", settings.RepositoryCriticalPercent, body.RepositoryCriticalPercent)
                    .Track("Raise alarms", settings.RaiseAlarms, body.RaiseAlarms)
                    .Track("E-mail", $"{settings.Email}", $"{email}")
                    .Track("Notification address", settings.NotificationAddress, address);

                if (settings.Schedule != schedule || settings.ScheduleDay != day || settings.ScheduleHour != body.ScheduleHour)
                    settings.ScheduleChangedAt = _clock.GetUtcNow();

                settings.Schedule = schedule;
                settings.ScheduleDay = day;
                settings.ScheduleHour = body.ScheduleHour;
                settings.WindowDays = body.WindowDays;
                settings.KeepReports = body.KeepReports;
                settings.RepositoryWarningPercent = body.RepositoryWarningPercent;
                settings.RepositoryCriticalPercent = body.RepositoryCriticalPercent;
                settings.RaiseAlarms = body.RaiseAlarms;
                settings.Email = email;
                settings.NotificationAddress = address;
            },
            CancellationToken.None);

        if (diff.HasChanges)
            await _audit.RecordAsync(diff.ToEvent("settings.changed", "Health Check Lite settings"));

        return ToDto(updated);
    }

    public Task<VeeamActionResult<Latest.PortalMenu>> GetPortalMenu() =>
        Task.FromResult<VeeamActionResult<Latest.PortalMenu>>(ToMenu(_settings.Get(PluginOwners.Provider)));

    public async Task<VeeamActionResult<Latest.PortalMenu>> SavePortalMenu(Latest.PortalMenu body)
    {
        var diff = new VspcAuditDiff();
        var updated = await _settings.UpdateAsync(
            PluginOwners.Provider,
            settings =>
            {
                diff.Track("Servers and schedule in the portal menu", settings.ServersInPortalMenu, body.Servers)
                    .Track("Dashboard in the portal menu", settings.DashboardInPortalMenu, body.Dashboard)
                    .Track("Tenant report in the portal menu", settings.ReportsInPortalMenu, body.Reports);
                settings.ServersInPortalMenu = body.Servers;
                settings.DashboardInPortalMenu = body.Dashboard;
                settings.ReportsInPortalMenu = body.Reports;
            },
            CancellationToken.None);

        if (diff.HasChanges)
            await _audit.RecordAsync(diff.ToEvent("settings.changed", "Health Check Lite settings"));

        return ToMenu(updated);
    }

    private static Latest.PortalMenu ToMenu(HealthCheckSettings settings) =>
        new(settings.ServersInPortalMenu, settings.DashboardInPortalMenu, settings.ReportsInPortalMenu);

    public async Task<VeeamActionResult<Latest.NotificationCapabilities>> GetNotificationCapabilities()
    {
        var capabilities = await _notifier.GetEmailCapabilitiesAsync(RequestAborted);
        return new Latest.NotificationCapabilities(capabilities.CanSend, capabilities.SmtpConfigured, capabilities.SenderConfigured, capabilities.NotificationsEnabled, capabilities.SenderAddress);
    }

    public async Task<VeeamActionResult<Latest.OperationResult>> SendTestNotification() =>
        await SendAsync(() => _notifier.SendEmailAsync(HealthEmail.ComposeTest(_settings.Get(PluginOwners.Provider), _clock.GetUtcNow()), CancellationToken.None));

    /// <summary>Sent, suppressed by VSPC and refused by VSPC are three answers for the user, and none of them is an error of the plugin.</summary>
    internal static async Task<Latest.OperationResult> SendAsync(Func<Task<PluginEmailResult>> send)
    {
        try
        {
            var result = await send();
            return new Latest.OperationResult(
                result.Sent,
                result.Sent ? $"Sent to {result.RecipientCount} recipient(s)." : result.SkippedReason ?? "VSPC did not send the message.");
        }
        catch (RpcException exception) when (exception.StatusCode is StatusCode.FailedPrecondition or StatusCode.InvalidArgument)
        {
            return new Latest.OperationResult(false, exception.Status.Detail);
        }
    }

    private static string? Problem(Latest.PluginSettings body) =>
        body.ScheduleHour is < 0 or > 23 ? "The hour must be between 0 and 23."
        : body.WindowDays is < 1 or > 30 ? "A report covers between 1 and 30 days."
        : body.KeepReports is < 1 or > 365 ? "Keep between 1 and 365 reports for each server."
        : body.RepositoryWarningPercent is < 1 or > 99 || body.RepositoryCriticalPercent is < 1 or > 100 ? "The repository thresholds are percentages."
        : body.RepositoryWarningPercent >= body.RepositoryCriticalPercent ? "The warning threshold must be below the critical threshold."
        : !string.IsNullOrWhiteSpace(body.NotificationAddress) && !MailAddress.TryCreate(body.NotificationAddress.Trim(), out _) ? "The additional recipient is not a valid e-mail address."
        : null;

    private Latest.PluginSettings ToDto(HealthCheckSettings settings) => new(
        schedule: settings.Schedule switch
        {
            ScheduleMode.Disabled => Latest.ScheduleMode.Disabled,
            ScheduleMode.Daily => Latest.ScheduleMode.Daily,
            ScheduleMode.Weekly => Latest.ScheduleMode.Weekly,
            _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Schedule, null),
        },
        scheduleDay: settings.ScheduleDay switch
        {
            DayOfWeek.Monday => Latest.WeekDay.Monday,
            DayOfWeek.Tuesday => Latest.WeekDay.Tuesday,
            DayOfWeek.Wednesday => Latest.WeekDay.Wednesday,
            DayOfWeek.Thursday => Latest.WeekDay.Thursday,
            DayOfWeek.Friday => Latest.WeekDay.Friday,
            DayOfWeek.Saturday => Latest.WeekDay.Saturday,
            DayOfWeek.Sunday => Latest.WeekDay.Sunday,
            _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.ScheduleDay, null),
        },
        scheduleHour: settings.ScheduleHour,
        windowDays: settings.WindowDays,
        keepReports: settings.KeepReports,
        repositoryWarningPercent: settings.RepositoryWarningPercent,
        repositoryCriticalPercent: settings.RepositoryCriticalPercent,
        raiseAlarms: settings.RaiseAlarms,
        email: settings.Email switch
        {
            EmailMode.Never => Latest.EmailMode.Never,
            EmailMode.OnProblems => Latest.EmailMode.OnProblems,
            EmailMode.Always => Latest.EmailMode.Always,
            _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Email, null),
        },
        notificationAddress: settings.NotificationAddress,
        serverTimeZone: _clock.LocalTimeZone.DisplayName);

    private static ScheduleMode ToDomain(Latest.ScheduleMode mode) => mode switch
    {
        Latest.ScheduleMode.Disabled => ScheduleMode.Disabled,
        Latest.ScheduleMode.Daily => ScheduleMode.Daily,
        Latest.ScheduleMode.Weekly => ScheduleMode.Weekly,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    private static EmailMode ToDomain(Latest.EmailMode mode) => mode switch
    {
        Latest.EmailMode.Never => EmailMode.Never,
        Latest.EmailMode.OnProblems => EmailMode.OnProblems,
        Latest.EmailMode.Always => EmailMode.Always,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    private static DayOfWeek ToDomain(Latest.WeekDay day) => day switch
    {
        Latest.WeekDay.Monday => DayOfWeek.Monday,
        Latest.WeekDay.Tuesday => DayOfWeek.Tuesday,
        Latest.WeekDay.Wednesday => DayOfWeek.Wednesday,
        Latest.WeekDay.Thursday => DayOfWeek.Thursday,
        Latest.WeekDay.Friday => DayOfWeek.Friday,
        Latest.WeekDay.Saturday => DayOfWeek.Saturday,
        Latest.WeekDay.Sunday => DayOfWeek.Sunday,
        _ => throw new ArgumentOutOfRangeException(nameof(day), day, null),
    };
}
