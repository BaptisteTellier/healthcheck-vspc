using BaptisteTellier.Plugin.HealthCheck.Analysis;
using BaptisteTellier.Plugin.HealthCheck.Runs;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using Veeam.VSPC.Plugin.SDK.Notifications;

namespace BaptisteTellier.Plugin.HealthCheck.Notifications;

/// <summary>The messages of the plugin, through the e-mail pipeline of VSPC. The plugin holds no mail credentials.</summary>
public sealed class HealthEmail
{
    private readonly IPluginEmailNotifier _notifier;
    private readonly ILogger<HealthEmail> _logger;

    public HealthEmail(IPluginEmailNotifier notifier, ILogger<HealthEmail> logger)
    {
        _notifier = notifier;
        _logger = logger;
    }

    /// <summary>One message for a whole scheduled pass, not one for each server.</summary>
    public async Task SendDigestAsync(IReadOnlyList<HealthRun> runs, HealthCheckSettings settings, CancellationToken ct)
    {
        if (!IsWanted(runs, settings.Email))
            return;

        var capabilities = await _notifier.GetEmailCapabilitiesAsync(ct);
        if (!capabilities.CanSend)
        {
            _logger.LogWarning(
                "Not sending the health check summary: VSPC cannot send e-mail (smtp={Smtp}, sender={Sender}, enabled={Enabled}).",
                capabilities.SmtpConfigured, capabilities.SenderConfigured, capabilities.NotificationsEnabled);
            return;
        }

        var result = await _notifier.SendEmailAsync(ComposeDigest(runs, settings, capabilities.Limits.MaxTableRows), ct);
        if (result.Sent)
            _logger.LogInformation("Sent the health check summary to {RecipientCount} recipient(s).", result.RecipientCount);
    }

    public async Task<PluginEmailResult> SendReportAsync(HealthReport report, HealthCheckSettings settings, CancellationToken ct)
    {
        var capabilities = await _notifier.GetEmailCapabilitiesAsync(ct);
        return await _notifier.SendEmailAsync(ComposeReport(report, settings, capabilities.Limits.MaxTableRows), ct);
    }

    public static bool IsWanted(IReadOnlyList<HealthRun> runs, EmailMode mode) => mode switch
    {
        EmailMode.Never => false,
        EmailMode.OnProblems => runs.Any(run => run.State == RunState.Failed || run.Criticals > 0),
        EmailMode.Always => runs.Count > 0,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static PluginEmail ComposeDigest(IReadOnlyList<HealthRun> runs, HealthCheckSettings settings, int maxRows)
    {
        var failed = runs.Count(run => run.State == RunState.Failed);
        var critical = runs.Count(run => run.Criticals > 0);
        // The worst first, so that a list that is cut short loses the healthy servers.
        var ordered = runs.OrderByDescending(run => run.State == RunState.Failed).ThenByDescending(run => run.Criticals).ThenBy(run => run.Score).ToList();
        var shown = ordered.Take(maxRows).ToList();

        var email = PluginEmail.Create($"Health check: {critical} of {runs.Count} backup server(s) with critical findings")
            .Title("Backup server health check")
            .Paragraph("The scheduled health check of the managed Veeam Backup & Replication servers is complete.")
            .Facts(
                ("Servers", runs.Count.ToString()),
                ("With critical findings", critical.ToString()),
                ("Could not be checked", failed.ToString()))
            .Table(
                ["Server", "Company", "Score", "Critical", "Warnings"],
                shown.Select(run => (IReadOnlyList<string>)(run.State == RunState.Completed
                    ? [run.ServerName, run.CompanyName, $"{run.Score}/100", $"{run.Criticals}", $"{run.Warnings}"]
                    : [run.ServerName, run.CompanyName, "Not checked", "-", "-"])),
                caption: shown.Count < runs.Count ? $"{shown.Count} of {runs.Count} shown" : null);

        if (critical + failed > 0)
            email.Note("Open the Health Check Lite plugin in Veeam Service Provider Console to read the reports.", PluginEmailNoteSeverity.Warning);

        return Address(email, settings).Build();
    }

    public static PluginEmail ComposeReport(HealthReport report, HealthCheckSettings settings, int maxRows)
    {
        var shown = report.Findings.Take(maxRows).ToList();
        var email = PluginEmail.Create($"Health check report: {report.ServerName}")
            .Title($"Health check: {report.ServerName}")
            .Facts(
                ("Company", report.CompanyName is "" ? "-" : report.CompanyName),
                ("Score", $"{report.Score}/100"),
                ("Critical findings", report.Count(Severity.Critical).ToString()),
                ("Warnings", report.Count(Severity.Warning).ToString()),
                ("Checked", report.GeneratedAt.ToString("u")));

        if (shown.Count == 0)
        {
            email.Paragraph("The health check has no findings.");
        }
        else
        {
            email.Table(
                ["Severity", "Finding", "Recommendation"],
                shown.Select(finding => (IReadOnlyList<string>)[finding.Severity.ToString(), finding.Title, finding.Recommendation]),
                caption: shown.Count < report.Findings.Count ? $"{shown.Count} of {report.Findings.Count} shown" : null);
        }

        return Address(email, settings).Build();
    }

    public static PluginEmail ComposeTest(HealthCheckSettings settings, DateTimeOffset now) =>
        Address(
            PluginEmail.Create("Health Check Lite test message")
                .Title("Health Check Lite test message")
                .Paragraph("Veeam Service Provider Console can send the e-mails of the Health Check Lite plugin.")
                .Facts(("Sent", now.ToString("u"))),
            settings).Build();

    private static PluginEmailBuilder Address(PluginEmailBuilder email, HealthCheckSettings settings)
    {
        email.To(PluginEmailRecipients.PortalAdmins);
        if (!string.IsNullOrWhiteSpace(settings.NotificationAddress))
            email.To(settings.NotificationAddress);
        return email;
    }
}
