using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Rinsen.CronScheduler;

/// <summary>
/// Runs a single <see cref="ICronJob"/> on a cron schedule, resolving the job from a
/// <em>fresh DI scope per execution</em>.
/// </summary>
/// <remarks>
/// <para>
/// The current time is read from a <see cref="TimeProvider"/> and interpreted as wall-clock time
/// in <see cref="TimeZone"/> (default <see cref="TimeZoneInfo.Local"/>).
/// </para>
/// <para>
/// When <typeparamref name="T"/> is registered in the DI container it is resolved from the
/// per-execution scope; otherwise the <see cref="ICronJob"/> instance supplied to the
/// constructor is used.
/// </para>
/// </remarks>
public sealed class JobHandler : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly ICronJob _cronJob;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<JobHandler> _logger;

    private CronExpression _expression;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public JobHandler(
        Guid jobId,
        ICronJob cronJob,
        string cronExpression,
        IServiceScopeFactory serviceScopeFactory,
        TimeProvider? timeProvider = null,
        TimeZoneInfo? timeZone = null,
        ILogger<JobHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(cronJob);
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);

        JobId = jobId;
        _cronJob = cronJob;
        _serviceScopeFactory = serviceScopeFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        _logger = logger ?? NullLogger<JobHandler>.Instance;
        _expression = CronParser.Parse(cronExpression);
    }

    public Guid JobId { get; }

    /// <summary>True while the job loop is running.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _loop is not null && !_loop.IsCompleted;
            }
        }
    }

    /// <summary>Starts the job loop. The job is resolved as <typeparamref name="T"/> from a fresh scope per execution.</summary>
    public Task StartAsync<T>(CancellationToken cancellationToken = default) where T : ICronJob
    {
        lock (_gate)
        {
            if (_loop is not null && !_loop.IsCompleted)
            {
                throw new InvalidOperationException("The job handler is already running.");
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _loop = RunLoopAsync<T>(_cts.Token);
            return _loop;
        }
    }

    /// <summary>Stops the job loop and waits for the current execution to finish. Safe to call from any thread.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            cts = _cts;
            loop = _loop;
            _cts = null;
            _loop = null;
        }

        cts?.Cancel();

        if (loop is not null)
        {
            try
            {
                await loop;
            }
            catch (OperationCanceledException)
            {
                // Clean shutdown.
            }
        }

        cts?.Dispose();
    }

    /// <summary>Stops the current loop, applies a new cron expression and starts again.</summary>
    public async Task ChangeScheduleAsync<T>(string cronExpression) where T : ICronJob
    {
        await StopAsync();

        lock (_gate)
        {
            _expression = CronParser.Parse(cronExpression);
            _cts = new CancellationTokenSource();
            _loop = RunLoopAsync<T>(_cts.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    private async Task RunLoopAsync<T>(CancellationToken token) where T : ICronJob
    {
        while (!token.IsCancellationRequested)
        {
            var now = NowInZone();
            var next = _expression.GetNextTimeToRun(now);
            if (next is not { } nextValue)
            {
                _logger.LogInformation("Job {JobId} has no more scheduled occurrences; stopping", JobId);
                return;
            }

            var delay = nextValue - now;
            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await TimeProviderWait.Delay(_timeProvider, delay, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            await using var scope = _serviceScopeFactory.CreateAsyncScope();
            var job = scope.ServiceProvider.GetService<T>() ?? _cronJob;
            try
            {
                await job.RunJob(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Job {JobId} failed", JobId);
            }
        }
    }

    private DateTime NowInZone()
        => TimeZoneInfo.ConvertTimeFromUtc(_timeProvider.GetUtcNow().UtcDateTime, _timeZone);
}
