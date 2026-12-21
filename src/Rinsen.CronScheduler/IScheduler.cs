namespace Rinsen.CronScheduler;

/// <summary>
/// Schedules tasks by cron expression:
/// <c>minute hour day-of-month month day-of-week [year]</c>.
/// </summary>
public interface IScheduler
{
    /// <summary>Schedules a synchronous task and returns its id.</summary>
    Guid ScheduleTask(string cronExpression, Action<CancellationToken> action);

    /// <summary>Schedules a synchronous task with an explicit id.</summary>
    void ScheduleTask(Guid id, string cronExpression, Action<CancellationToken> action);

    /// <summary>Schedules an asynchronous task and returns its id.</summary>
    Guid ScheduleTask(string cronExpression, Func<CancellationToken, Task> func);

    /// <summary>Schedules an asynchronous task with an explicit id.</summary>
    void ScheduleTask(Guid id, string cronExpression, Func<CancellationToken, Task> func);

    /// <summary>Removes a scheduled task. Returns <see langword="false"/> when no task with the id exists.</summary>
    bool UnscheduleTask(Guid id);

    /// <summary>Changes the cron expression of an existing task. Takes effect on the next loop iteration.</summary>
    void ChangeSchedule(Guid id, string cronExpression);

    /// <summary>Changes the cron expressions of several existing tasks.</summary>
    void ChangeSchedules(IEnumerable<ScheduleItem> scheduleChanges);

    /// <summary>
    /// Runs the scheduler loop until <paramref name="cancellationToken"/> or <see cref="Stop"/>
    /// is triggered. Only one loop may run at a time.
    /// </summary>
    Task RunAsync(CancellationToken cancellationToken);

#pragma warning disable CA1716 // 'Stop' is a reserved word in Visual Basic, but this name matches the
#pragma warning disable CA1716 // original public API of this library and is the conventional name for stopping a scheduler.
    /// <summary>Stops the scheduler loop. This is terminal: start a new <see cref="Scheduler"/> to schedule again.</summary>
    void Stop();
#pragma warning restore CA1716
}
