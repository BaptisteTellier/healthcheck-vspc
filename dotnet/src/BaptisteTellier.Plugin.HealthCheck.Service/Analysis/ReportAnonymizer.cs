namespace BaptisteTellier.Plugin.HealthCheck.Analysis;

/// <summary>
/// Replaces every name of a report, so that it can leave the provider. One name gets one alias in the whole report:
/// "Repository 3" in a finding is "Repository 3" in the table.
/// </summary>
public static class ReportAnonymizer
{
    public static HealthReport Anonymize(HealthReport report)
    {
        var aliases = new Dictionary<(NameKind, string), string>();
        var counters = new Dictionary<NameKind, int>();

        string Alias(NameKind kind, string value)
        {
            if (kind == NameKind.Plain || value is "" or "-")
                return value;
            if (kind == NameKind.FreeText)
                return "[removed]";

            var key = (kind, value.ToUpperInvariant());
            if (!aliases.TryGetValue(key, out var alias))
            {
                var number = counters[kind] = counters.GetValueOrDefault(kind) + 1;
                aliases[key] = alias = $"{kind} {number}";
            }

            return alias;
        }

        return report with
        {
            Anonymized = true,
            ServerName = Alias(NameKind.Server, report.ServerName),
            CompanyName = Alias(NameKind.Customer, report.CompanyName),
            Findings = report.Findings
                .Select(finding => finding with
                {
                    Objects = finding.Objects.Select(item => item with { Name = Alias(item.Kind, item.Name) }).ToList(),
                })
                .ToList(),
            Sections = report.Sections
                .Select(section => section with
                {
                    Rows = section.Rows
                        .Select(row => (IReadOnlyList<string>)row.Select((cell, index) => Alias(section.Columns[index].Kind, cell)).ToList())
                        .ToList(),
                })
                .ToList(),
            // The reason is text of the server or of VSPC, and can hold an address.
            Gaps = report.Gaps.Select(gap => gap with { Reason = "[removed]" }).ToList(),
        };
    }
}
