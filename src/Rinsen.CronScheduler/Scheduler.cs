using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Rinsen.CronScheduler;

/// <summary>
/// A cron scheduler. Tasks are scheduled by cron expression and executed when their
/// next occurrence is reached.
/// </summary>
/// <remarks>
/// <para>
/// The current time is read from a <see cref="TimeProvider"/> and interpreted as wall-clock time
/// in <see cref="TimeZone"/> (default <see cref="TimeZoneInfo.Local"/>). Waits are scheduled
/// through <see cref="TimeProvider.CreateTimer"/>, so tests can use a fake
/// <see cref="TimeProvider"/> that drives its timers from a manually advanced clock for
/// deterministic behavior.
/// </para>
/// <para>
/// Missed occurrences (for example after a long pause) are skipped, not replayed. A task whose
/// previous execution is still running when its next occurrence is due is skipped
/// (skip-on-overlap). One failing task does not affect other tasks or the scheduler loop.
/// </para>
/// </remarks>
public sealed class Scheduler : IScheduler, IAsyncDisposable
{
    private readonly ConcurrentDictionary<Guid, ScheduledTask> _tasks = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<Scheduler> _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _wakeLock = new();
    private TaskCompletionSource<bool> _wakeTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _runState;

    public Scheduler(TimeProvider timeProvider, ILogger<Scheduler> logger, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _timeProvider = timeProvider;
        _logger = logger;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    public Guid ScheduleTask(string cronExpression, Action<CancellationToken> action)
    {
        var id = Guid.NewGuid();
        ScheduleTask(id, cronExpression, action);
        return id;
    }

    public void ScheduleTask(Guid id, string cronExpression, Action<CancellationToken> action)
        => AddTask(id, cronExpression, action, null);

    public Guid ScheduleTask(string cronExpression, Func<CancellationToken, Task> func)
    {
        var id = Guid.NewGuid();
        ScheduleTask(id, cronExpression, func);
        return id;
    }

    public void ScheduleTask(Guid id, string cronExpression, Func<CancellationToken, Task> func)
        => AddTask(id, cronExpression, null, func);

    private void AddTask(Guid id, string cronExpression, Action<CancellationToken>? action, Func<CancellationToken, Task>? actionTask)
    {
        if (action is null && actionTask is null)
        {
            throw new ArgumentException("Either action or actionTask must be provided.", nameof(action));
        }

        var expression = CronParser.Parse(cronExpression);
        if (!_tasks.TryAdd(id, new ScheduledTask(id, expression, action, actionTask)))
        {
            throw new ArgumentException($"A task with id {id} is already scheduled.", nameof(id));
        }

        SignalWakeUp();
    }

    public bool UnscheduleTask(Guid id)
    {
        var removed = _tasks.TryRemove(id, out _);
        if (removed)
        {
            SignalWakeUp();
        }

        return removed;
    }

    public void ChangeSchedule(Guid id, string cronExpression)
    {
        if (!_tasks.TryGetValue(id, out var task))
        {
            throw new KeyNotFoundException($"No task with id {id} is scheduled.");
        }

        task.SetCronExpression(CronParser.Parse(cronExpression));
        SignalWakeUp();
    }

    public void ChangeSchedules(IEnumerable<ScheduleItem> scheduleChanges)
    {
        ArgumentNullException.ThrowIfNull(scheduleChanges);

        foreach (var change in scheduleChanges)
        {
            ChangeSchedule(change.Id, change.CronExpression);
        }
    }

    public Task RunAsync(CancellationToken cancellationToken)
    {
        // The already-running guard is outside the async body so it throws synchronously
        // (fail-fast) rather than being captured into the returned Task.
        if (Interlocked.Exchange(ref _runState, 1) == 1)
        {
            throw new InvalidOperationException("The scheduler is already running. Stop it before starting another loop.");
        }

        return RunLoopAsync(cancellationToken);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
        var token = linkedCts.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var now = NowInZone();

                var nextRuns = new List<(Guid Id, DateTime Next)>();
                DateTime? dueTime = null;

                foreach (var task in _tasks.Values)
                {
                    var next = task.CronExpression.GetNextTimeToRun(now);
                    if (next is { } nextValue)
                    {
                        nextRuns.Add((task.Id, nextValue));
                        if (dueTime is null || nextValue < dueTime.Value)
                        {
                            dueTime = nextValue;
                        }
                    }
                }

                if (dueTime is null)
                {
                    // No tasks with a future occurrence: wait until one is added, a schedule
                    // changes, or the scheduler is stopped.
                    await WaitAsync(Timeout.InfiniteTimeSpan, token);
                    continue;
                }

                var delay = dueTime.Value - now;
                if (delay > TimeSpan.Zero)
                {
                    var delayElapsed = await WaitAsync(delay, token);
                    if (!delayElapsed)
                    {
                        continue; // Woken early (schedule changed): recompute.
                    }
                }

                var nowAfterWait = NowInZone();
                var dueIds = nextRuns.Where(run => run.Next <= nowAfterWait).Select(run => run.Id).ToList();
                if (dueIds.Count == 0)
                {
                    continue;
                }

                var jobs = dueIds
                    .Select(id => _tasks.TryGetValue(id, out var task) ? task : null)
                    .Where(task => task is not null)
                    .Cast<ScheduledTask>()
                    .ToList();

                // Fire the jobs without waiting for them to finish: a long-running job must not
                // stall the loop, because the next occurrence still has to be evaluated (and
                // skipped on overlap). Each job runs on its own thread-pool thread so even a
                // job that blocks synchronously cannot stall the loop. RunJobAsync observes all
                // exceptions itself, so fire-and-forget is safe.
                foreach (var job in jobs)
                {
                    _ = Task.Run(() => RunJobAsync(job, token), token);
                }
            }
        }
        catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
        {
            // Clean shutdown.
        }
        finally
        {
            Interlocked.Exchange(ref _runState, 0);
        }
    }

    public void Stop()
    {
        _cts.Cancel();
        SignalWakeUp();
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }

    private DateTime NowInZone()
        => TimeZoneInfo.ConvertTimeFromUtc(_timeProvider.GetUtcNow().UtcDateTime, _timeZone);

    private async Task RunJobAsync(ScheduledTask task, CancellationToken token)
    {
        if (!task.TryBeginRun())
        {
            _logger.LogWarning("Skipping job {JobId}: a previous execution is still running", task.Id);
            CronSchedulerMetrics.JobsSkipped.Add(1);
            return;
        }

        // Measure the job duration on the provider's clock so the measurement is driven by the
        // same (possibly fake) time source the scheduler waits on.
        var start = _timeProvider.GetUtcNow();
        try
        {
            if (task.Action is { } action)
            {
                action(token);
            }

            if (task.ActionTask is { } actionTask)
            {
                await actionTask(token);
            }

            CronSchedulerMetrics.JobsCompleted.Add(1);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _logger.LogInformation("Job {JobId} was cancelled", task.Id);
        }
        catch (Exception ex)
        {
            CronSchedulerMetrics.JobsFailed.Add(1);
            _logger.LogError(ex, "Failed to execute job {JobId}", task.Id);
        }
        finally
        {
            var elapsed = _timeProvider.GetUtcNow() - start;
            if (elapsed > TimeSpan.FromMinutes(1))
            {
                _logger.LogWarning("Job {JobId} took more than one minute", task.Id);
            }

            CronSchedulerMetrics.JobDuration.Record(elapsed.TotalSeconds, new KeyValuePair<string, object?>("jobId", task.Id.ToString()));
            task.EndRun();
        }
    }

    /// <summary>
    /// Waits up to <paramref name="delay"/>. Returns <see langword="true"/> when the delay
    /// elapsed, <see langword="false"/> when the scheduler was woken early.
    /// </summary>
    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken token)
    {
        var wakeTask = WaitForWakeAsync();
        var delayTask = TimeProviderWait.Delay(_timeProvider, delay, token);
        var winner = await Task.WhenAny(wakeTask, delayTask);

        if (winner == delayTask)
        {
            await delayTask; // Throws OperationCanceledException when the token was cancelled.
            return true;
        }

        // Woken early: observe the still-pending delay task so a later cancellation
        // cannot surface as an unobserved task exception.
        _ = delayTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
        return false;
    }

    private Task<bool> WaitForWakeAsync()
    {
        lock (_wakeLock)
        {
            return _wakeTcs.Task;
        }
    }

    private void SignalWakeUp()
    {
        TaskCompletionSource<bool> previous;
        lock (_wakeLock)
        {
            previous = _wakeTcs;
            _wakeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        previous.TrySetResult(true);
    }
}
