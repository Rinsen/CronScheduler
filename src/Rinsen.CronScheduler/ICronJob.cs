namespace Rinsen.CronScheduler;

/// <summary>
/// A job that can be executed by a <see cref="Scheduler"/> or <see cref="JobHandler"/>.
/// </summary>
public interface ICronJob
{
    /// <summary>Executes the job. Must observe <paramref name="cancellationToken"/>.</summary>
    Task RunJob(CancellationToken cancellationToken);
}
