using System.Text.Json;
using BaptisteTellier.Plugin.HealthCheck.Vbr;

namespace BaptisteTellier.Plugin.HealthCheck.Analysis;

public sealed record JobSessionStatistics(
    string Name, int Succeeded, int Warnings, int Failed, TimeSpan? Shortest, TimeSpan? Average, TimeSpan? Longest,
    double? AverageRead, double? AverageTransferred)
{
    public int Finished => Succeeded + Warnings + Failed;

    public int? SuccessRate => SessionStatistics.Rate(Finished - Failed, Finished);
}

/// <summary>What the sessions of the period say about each job, and how many ran at the same time.</summary>
public sealed record SessionStatistics(IReadOnlyList<JobSessionStatistics> Jobs, IReadOnlyList<IReadOnlyList<int>> Concurrency)
{
    public int Finished => Jobs.Sum(job => job.Finished);

    public int Failed => Jobs.Sum(job => job.Failed);

    public int? SuccessRate => Rate(Finished - Failed, Finished);

    /// <summary>Rounded down, so that 99.9% with one failure is never shown as 100%.</summary>
    public static int? Rate(int good, int all) => all == 0 ? null : (int)(100L * good / all);

    /// <summary>Null when the sessions or the jobs were not collected.</summary>
    public static SessionStatistics? Build(VbrData data)
    {
        // Only a session of a listed job counts. The others are restores, rescans and other tasks of the server.
        if (data.List(VbrResources.Sessions) is not { } all || data.List(VbrResources.JobStates) is not { } jobs)
            return null;

        var names = jobs.GroupBy(job => job.Str("id") ?? "").ToDictionary(group => group.Key, group => group.First().Str("name") ?? "-");
        var sessions = all.Where(session => names.ContainsKey(session.Str("jobId") ?? "")).ToList();

        var traffic = (data.List(VbrResources.TaskSessions) ?? [])
            .GroupBy(task => task.Str("sessionId") ?? "")
            .ToDictionary(
                group => group.Key,
                group => (Read: group.Sum(task => task.Num("progress.readSize") ?? 0), Moved: group.Sum(task => task.Num("progress.transferredSize") ?? 0)));

        var statistics = sessions
            .GroupBy(session => session.Str("jobId")!)
            .Select(group => Summarize(names[group.Key], group.ToList(), traffic))
            .Where(job => job.Finished > 0)
            .OrderBy(job => job.SuccessRate)
            .ThenBy(job => job.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SessionStatistics(statistics, CountConcurrency(sessions));
    }

    private static JobSessionStatistics Summarize(
        string name, IReadOnlyList<JsonElement> sessions, IReadOnlyDictionary<string, (double Read, double Moved)> traffic)
    {
        int Count(string result) => sessions.Count(session => session.Str("result.result") == result);

        var durations = sessions.Select(Span).OfType<(DateTimeOffset Start, DateTimeOffset End)>().Select(span => span.End - span.Start).ToList();
        var measured = sessions.Select(session => session.Str("id") ?? "").Where(traffic.ContainsKey).Select(id => traffic[id]).ToList();

        return new JobSessionStatistics(
            name, Count("Success"), Count("Warning"), Count("Failed"),
            durations.Count == 0 ? null : durations.Min(),
            durations.Count == 0 ? null : TimeSpan.FromSeconds(durations.Average(duration => duration.TotalSeconds)),
            durations.Count == 0 ? null : durations.Max(),
            measured.Count == 0 ? null : measured.Average(item => item.Read),
            measured.Count == 0 ? null : measured.Average(item => item.Moved));
    }

    private static (DateTimeOffset Start, DateTimeOffset End)? Span(JsonElement session) =>
        session.Date("creationTime") is { } start && session.Date("endTime") is { } end && end >= start ? (start, end) : null;

    /// <summary>
    /// For each hour of the week, the most sessions that were open at the same moment. The hours are those of the
    /// offset that the backup server gives with its times.
    /// </summary>
    private static List<IReadOnlyList<int>> CountConcurrency(IEnumerable<JsonElement> sessions)
    {
        var peaks = Enumerable.Range(0, 7).Select(_ => new int[24]).ToArray();
        var events = new List<(DateTimeOffset At, int Change)>();
        foreach (var span in sessions.Select(Span).OfType<(DateTimeOffset Start, DateTimeOffset End)>())
        {
            events.Add((span.Start, 1));
            events.Add((span.End, -1));
        }

        // At the same moment an end comes before a start: one job that follows another does not overlap it.
        var ordered = events.OrderBy(item => item.At).ThenBy(item => item.Change).ToList();
        var open = 0;
        for (var index = 0; index < ordered.Count; index++)
        {
            open += ordered[index].Change;
            if (open == 0 || index + 1 == ordered.Count)
                continue;

            // The count holds until the next event, which can be many hours later. A week covers every cell.
            var from = ordered[index].At;
            var until = ordered[index + 1].At < from.AddDays(7) ? ordered[index + 1].At : from.AddDays(7);
            for (var hour = from.AddMinutes(-from.Minute).AddSeconds(-from.Second).AddTicks(-(from.Ticks % TimeSpan.TicksPerSecond)); hour < until; hour = hour.AddHours(1))
            {
                var day = ((int)hour.DayOfWeek + 6) % 7;
                peaks[day][hour.Hour] = Math.Max(peaks[day][hour.Hour], open);
            }
        }

        return peaks.Select(day => (IReadOnlyList<int>)day).ToList();
    }
}
