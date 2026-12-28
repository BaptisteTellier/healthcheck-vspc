using System.Threading.Channels;
using BaptisteTellier.Plugin.HealthCheck.Alarms;
using BaptisteTellier.Plugin.HealthCheck.Analysis;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using BaptisteTellier.Plugin.HealthCheck.Vbr;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;

namespace BaptisteTellier.Plugin.HealthCheck.Runs;

/// <summary>Carries out queued runs, at most <see cref="MaxParallel"/> at once whoever started them.</summary>
public sealed class HealthCheckRunner
{
    public const int MaxParallel = 4;
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(20);

    private readonly VbrCollector _collector;
    private readonly HealthRunStore _store;
    private readonly HealthAlarmPublisher _alarms;
    private readonly IPluginSettings<HealthCheckSettings> _settings;
    private readonly TimeProvider _clock;
    private readonly ILogger<HealthCheckRunner> _logger;
    private readonly SemaphoreSlim _slots = new(MaxParallel, MaxParallel);

    public HealthCheckRunner(
        VbrCollector collector, HealthRunStore store, HealthAlarmPublisher alarms, IPluginSettings<HealthCheckSettings> settings,
        TimeProvider clock, ILogger<HealthCheckRunner> logger)
    {
        _collector = collector;
        _store = store;
        _alarms = alarms;
        _settings = settings;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Ends the run as completed or failed. It throws only when the service stops or the store is not usable.</summary>
    public async Task RunAsync(HealthRun run, CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        try
        {
            var settings = _settings.Get(PluginOwners.Provider);
            await _store.MarkRunningAsync(run, ct);

            HealthReport report;
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(MaxDuration);
            try
            {
                var now = _clock.GetUtcNow();
                var data = await _collector.CollectAsync(run.AgentUid, now.AddDays(-settings.WindowDays), limited.Token);
                report = HealthAnalyzer.Analyze(
                    data,
                    new ReportSubject(run.ServerName, run.CompanyName),
                    new AnalyzerOptions(settings.WindowDays, settings.RepositoryWarningPercent, settings.RepositoryCriticalPercent),
                    now);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "The health check of backup server {BackupServerUid} failed.", run.BackupServerUid);
                await _store.FailAsync(run, Explain(ex), settings.KeepReports, ct);
                return;
            }

            await _store.CompleteAsync(run, report, settings.KeepReports, ct);
            _logger.LogInformation(
                "Health check of backup server {BackupServerUid}: score {Score}, {Criticals} critical, {Warnings} warning(s), {Gaps} gap(s).",
                run.BackupServerUid, run.Score, run.Criticals, run.Warnings, report.Gaps.Count);

            try
            {
                await _alarms.PublishAsync(run, settings.RaiseAlarms, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // The report is there. A lost alarm must not turn the run into a failure; the next run sends it again.
                _logger.LogWarning(ex, "The alarm of backup server {BackupServerUid} could not be updated.", run.BackupServerUid);
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private static string Explain(Exception exception) => exception switch
    {
        VbrUnavailableException => exception.Message,
        OperationCanceledException => $"The health check took longer than {MaxDuration.TotalMinutes:0} minutes and was stopped.",
        _ => "The health check failed because of an internal error. The plugin log has the details.",
    };
}

/// <summary>Holds the runs that a user started. The request returns at once, and the page follows the state of the run.</summary>
public sealed class HealthCheckQueue
{
    private readonly Channel<HealthRun> _runs = Channel.CreateUnbounded<HealthRun>();

    public void Add(HealthRun run) => _runs.Writer.TryWrite(run);

    public IAsyncEnumerable<HealthRun> ReadAllAsync(CancellationToken ct) => _runs.Reader.ReadAllAsync(ct);
}

public sealed class HealthCheckWorker : BackgroundService
{
    private readonly HealthCheckQueue _queue;
    private readonly HealthCheckRunner _runner;
    private readonly HealthRunStore _store;
    private readonly ILogger<HealthCheckWorker> _logger;

    public HealthCheckWorker(HealthCheckQueue queue, HealthCheckRunner runner, HealthRunStore store, ILogger<HealthCheckWorker> logger)
    {
        _queue = queue;
        _runner = runner;
        _store = store;
        _logger = logger;
    }

    /// <summary>In the start, not in the loop: no new run can exist yet, so it cannot fail one of this process.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var interrupted = await _store.FailInterruptedAsync(cancellationToken);
            if (interrupted > 0)
                _logger.LogWarning("{Count} health check(s) were interrupted by the last stop of the service.", interrupted);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The store is not usable. /ready says so; the service must not exit.
            _logger.LogError(ex, "The interrupted health checks could not be closed.");
        }

        await base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, HealthCheckRunner.MaxParallel).Select(_ => WorkAsync(stoppingToken)));

    private async Task WorkAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var run in _queue.ReadAllAsync(ct))
            {
                try
                {
                    await _runner.RunAsync(run, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Health check {RunId} could not be recorded.", run.Id);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The service stops.
        }
    }
}
