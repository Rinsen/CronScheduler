namespace Rinsen.CronScheduler;

/// <summary>
/// A scheduled task: a cron expression plus a synchronous or asynchronous delegate.
/// </summary>
public sealed class ScheduledTask
{
    private int _running;

    internal ScheduledTask(
        Guid id,
        CronExpression cronExpression,
        Action<CancellationToken>? action,
        Func<CancellationToken, Task>? actionTask)
    {
        if (action is null && actionTask is null)
        {
            throw new ArgumentException("Either action or actionTask must be provided.", nameof(action));
        }

        Id = id;
        CronExpression = cronExpression;
        Action = action;
        ActionTask = actionTask;
    }

    public Guid Id { get; }

    public CronExpression CronExpression { get; private set; }

    public Action<CancellationToken>? Action { get; }

    public Func<CancellationToken, Task>? ActionTask { get; }

    internal void SetCronExpression(CronExpression cronExpression)
        => CronExpression = cronExpression;

    /// <summary>
    /// Attempts to mark the task as running. Returns <see langword="false"/> when a previous
    /// execution has not finished yet, so callers can implement skip-on-overlap.
    /// </summary>
    internal bool TryBeginRun()
        => Interlocked.CompareExchange(ref _running, 1, 0) == 0;

    internal void EndRun()
        => Interlocked.Exchange(ref _running, 0);
}
