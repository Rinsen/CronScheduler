namespace Rinsen.CronScheduler;

/// <summary>
/// A change to an existing scheduled task, used with <see cref="IScheduler.ChangeSchedules"/>.
/// </summary>
public sealed record ScheduleItem(Guid Id, string CronExpression);
