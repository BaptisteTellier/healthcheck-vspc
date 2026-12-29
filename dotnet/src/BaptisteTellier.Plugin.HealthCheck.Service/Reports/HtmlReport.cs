using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using BaptisteTellier.Plugin.HealthCheck.Analysis;

namespace BaptisteTellier.Plugin.HealthCheck.Reports;

/// <summary>
/// The report as one HTML file: no script, no outside resource, readable offline and printable. Every value of the
/// backup server is encoded, because the name of a job is text that somebody typed.
/// </summary>
public static class HtmlReport
{
    private static readonly string[] Days = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    public static string FileName(HealthReport report)
    {
        var name = new string(report.ServerName.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' ? character : '_').ToArray());
        return $"HealthCheck_{name}_{report.GeneratedAt.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture)}.html";
    }

    public static string Render(HealthReport report)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">")
            .Append("<title>Health check - ").Append(E(report.ServerName)).Append("</title><style>").Append(Style).Append("</style></head><body>");

        html.Append("<header><div><h1>").Append(E(report.ServerName)).Append("</h1><p>Veeam Backup &amp; Replication health check");
        if (report.CompanyName.Length > 0)
            html.Append(" &middot; ").Append(E(report.CompanyName));
        html.Append(" &middot; ").Append(E(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)))
            .Append(" &middot; version ").Append(E(report.ServerVersion));
        if (report.Anonymized)
            html.Append(" &middot; anonymized");
        html.Append("</p></div><div class=\"score ").Append(ScoreTone(report)).Append("\"><b>").Append(report.Score).Append("</b><span>/ 100</span></div></header><main>");

        Navigation(html, report);
        Kpis(html, report);
        Findings(html, report);
        Checks(html, report);
        Concurrency(html, report);
        foreach (var section in report.Sections)
            Section(html, section);
        Gaps(html, report);

        html.Append("</main><footer>Made by the Health Check Lite plugin for Veeam Service Provider Console, a community project inspired by VeeamHub/veeam-healthcheck. Not an official Veeam report.</footer></body></html>");
        return html.ToString();
    }

    private static void Navigation(StringBuilder html, HealthReport report)
    {
        html.Append("<nav><a href=\"#findings\">Findings</a><a href=\"#checks\">Checks</a>");
        if (report.Concurrency.Count > 0)
            html.Append("<a href=\"#concurrency\">Concurrency</a>");
        foreach (var section in report.Sections)
            html.Append("<a href=\"#").Append(E(section.Id)).Append("\">").Append(E(section.Title)).Append("</a>");
        html.Append("</nav>");
    }

    private static void Kpis(StringBuilder html, HealthReport report)
    {
        html.Append("<div class=\"kpis\">");
        foreach (var kpi in report.Kpis)
        {
            html.Append("<div class=\"kpi ").Append(ToneClass(kpi.Tone)).Append("\"><span>").Append(E(kpi.Label)).Append("</span><b>")
                .Append(E(kpi.Value)).Append("</b><small>").Append(E(kpi.Note)).Append("</small></div>");
        }

        html.Append("</div>");
    }

    private static void Findings(StringBuilder html, HealthReport report)
    {
        html.Append("<section id=\"findings\"><h2>Findings</h2>");
        if (report.Findings.Count == 0)
            html.Append("<p>No findings.</p>");

        foreach (var finding in report.Findings)
        {
            html.Append("<article class=\"").Append(SeverityClass(finding.Severity)).Append("\"><h3><em>").Append(finding.Severity).Append("</em> ")
                .Append(E(finding.Title)).Append("</h3><p>").Append(E(finding.Detail)).Append("</p><p><strong>Recommendation:</strong> ")
                .Append(E(finding.Recommendation)).Append("</p>");
            if (finding.Objects.Count > 0)
            {
                html.Append("<ul>");
                foreach (var item in finding.Objects)
                {
                    html.Append("<li>").Append(E(item.Name));
                    if (item.Note is not null)
                        html.Append(" <small>").Append(E(item.Note)).Append("</small>");
                    html.Append("</li>");
                }

                html.Append("</ul>");
            }

            html.Append("</article>");
        }

        html.Append("</section>");
    }

    private static void Checks(StringBuilder html, HealthReport report)
    {
        html.Append("<section id=\"checks\"><h2>Checks</h2><div class=\"scroll\"><table><thead><tr><th>Category</th><th>Check</th><th>Result</th></tr></thead><tbody>");
        foreach (var check in report.Checks)
        {
            var (text, tone) = check.Outcome switch
            {
                CheckOutcome.Passed => ("Passed", "good"),
                CheckOutcome.Failed => ("Finding", "warning"),
                CheckOutcome.NotEvaluated => ("Not evaluated", "neutral"),
                _ => throw new ArgumentOutOfRangeException(nameof(report), check.Outcome, null),
            };
            html.Append("<tr><td>").Append(E(CategoryName(check.Category))).Append("</td><td>").Append(E(check.Title)).Append("</td><td class=\"").Append(tone).Append("\">").Append(text).Append("</td></tr>");
        }

        html.Append("</tbody></table></div></section>");
    }

    private static void Concurrency(StringBuilder html, HealthReport report)
    {
        if (report.Concurrency.Count == 0)
            return;

        var peak = Math.Max(1, report.Concurrency.Max(day => day.Max()));
        html.Append("<section id=\"concurrency\"><h2>Job concurrency</h2><p class=\"note\">The most job sessions that ran at the same time, for each hour of the week.</p><div class=\"scroll\"><table class=\"heat\"><thead><tr><th></th>");
        for (var hour = 0; hour < 24; hour++)
            html.Append("<th>").Append(hour.ToString("00", CultureInfo.InvariantCulture)).Append("</th>");
        html.Append("</tr></thead><tbody>");
        for (var day = 0; day < report.Concurrency.Count; day++)
        {
            html.Append("<tr><th>").Append(Days[day]).Append("</th>");
            foreach (var count in report.Concurrency[day])
            {
                var alpha = (count == 0 ? 0 : 0.15 + 0.75 * count / peak).ToString("0.00", CultureInfo.InvariantCulture);
                html.Append("<td style=\"background:rgba(0,150,60,").Append(alpha).Append(")\">").Append(count == 0 ? "" : count.ToString(CultureInfo.InvariantCulture)).Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</tbody></table></div></section>");
    }

    private static void Section(StringBuilder html, ReportSection section)
    {
        html.Append("<section id=\"").Append(E(section.Id)).Append("\"><h2>").Append(E(section.Title)).Append("</h2>");
        if (section.Note is not null)
            html.Append("<p class=\"note\">").Append(E(section.Note)).Append("</p>");
        if (section.Rows.Count == 0)
        {
            html.Append("<p>Nothing to show.</p></section>");
            return;
        }

        html.Append("<div class=\"scroll\"><table><thead><tr>");
        foreach (var column in section.Columns)
            html.Append(column.Numeric ? "<th class=\"n\">" : "<th>").Append(E(column.Title)).Append("</th>");
        html.Append("</tr></thead><tbody>");
        foreach (var row in section.Rows)
        {
            html.Append("<tr>");
            for (var index = 0; index < row.Count; index++)
                html.Append(section.Columns[index].Numeric ? "<td class=\"n\">" : "<td>").Append(E(row[index])).Append("</td>");
            html.Append("</tr>");
        }

        html.Append("</tbody></table></div></section>");
    }

    private static void Gaps(StringBuilder html, HealthReport report)
    {
        if (report.Gaps.Count == 0)
            return;

        html.Append("<section id=\"gaps\"><h2>Not collected</h2><p class=\"note\">The report has no data for these resources of the VBR REST API (revision ").Append(E(report.ApiVersion)).Append(").</p><ul>");
        foreach (var gap in report.Gaps)
            html.Append("<li><code>").Append(E(gap.Resource)).Append("</code> ").Append(E(gap.Reason)).Append("</li>");
        html.Append("</ul></section>");
    }

    public static string CategoryName(HealthCategory category) => category switch
    {
        HealthCategory.BackupServer => "Backup server",
        HealthCategory.License => "License",
        HealthCategory.Infrastructure => "Infrastructure",
        HealthCategory.Repositories => "Repositories",
        HealthCategory.Jobs => "Jobs",
        HealthCategory.Security => "Security",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
    };

    private static string ScoreTone(HealthReport report) =>
        report.Count(Severity.Critical) > 0 || report.Score < 60 ? "critical" : report.Score < 85 ? "warning" : "good";

    private static string ToneClass(Tone tone) => tone switch
    {
        Tone.Good => "good",
        Tone.Warning => "warning",
        Tone.Critical => "critical",
        _ => "neutral",
    };

    private static string SeverityClass(Severity severity) => severity switch
    {
        Severity.Critical => "critical",
        Severity.Warning => "warning",
        _ => "info",
    };

    private static string E(string text) => HtmlEncoder.Default.Encode(text);

    private const string Style = """
        :root{--bg:#f4f5f6;--card:#fff;--text:#1f2428;--soft:#5b6670;--line:#dde1e5;--good:#00803a;--warning:#a85c00;--critical:#c0271d;--info:#1668b8}
        @media (prefers-color-scheme:dark){:root{--bg:#17191c;--card:#212428;--text:#e8eaed;--soft:#a5adb5;--line:#363b41;--good:#4cc47c;--warning:#f0a848;--critical:#ff7a6e;--info:#6cb2f5}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:14px/1.5 "Segoe UI",system-ui,sans-serif}
        header,main,footer{max-width:1280px;margin:0 auto;padding:16px 24px}header{display:flex;justify-content:space-between;align-items:center;gap:24px}
        h1{margin:0;font-size:26px;overflow-wrap:anywhere}h2{font-size:18px;margin:0 0 8px}h3{font-size:15px;margin:0 0 4px}header p,.note,footer,small{color:var(--soft)}header p,.note{margin:0 0 8px}
        .score b{font-size:44px}.score{white-space:nowrap}.good{color:var(--good)}.warning{color:var(--warning)}.critical{color:var(--critical)}.neutral{color:var(--soft)}
        nav{display:flex;flex-wrap:wrap;gap:4px 16px;margin-bottom:16px}a{color:var(--info)}
        .kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:12px;margin-bottom:16px}
        .kpi,section{background:var(--card);border:1px solid var(--line);border-radius:6px;padding:14px 16px}.kpi span,.kpi small{display:block;color:var(--soft)}.kpi b{font-size:24px}
        section{margin-bottom:16px}article{border-left:4px solid var(--info);padding:4px 0 4px 12px;margin:14px 0;color:var(--text)}article.critical{border-color:var(--critical)}article.warning{border-color:var(--warning)}
        article p{margin:2px 0}article em{font-style:normal;color:var(--info)}article.critical em{color:var(--critical)}article.warning em{color:var(--warning)}article ul{margin:6px 0;padding-left:18px;columns:3 240px}
        .scroll{overflow-x:auto}table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:5px 10px;border-bottom:1px solid var(--line);vertical-align:top}th{color:var(--soft);font-weight:600;white-space:nowrap}.n{text-align:right;white-space:nowrap}
        .heat th,.heat td{text-align:center;padding:4px;border:1px solid var(--line);min-width:28px}
        @media print{body{background:#fff}nav{display:none}.scroll{overflow:visible}article,tr{break-inside:avoid}*{print-color-adjust:exact}}
        """;
}
