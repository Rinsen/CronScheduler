using System.Diagnostics.Metrics;

namespace Rinsen.CronScheduler;

/// <summary>
/// Metrics emitted by the scheduler and job handler.
/// Register a listener with <see cref="Meter"/> to collect them (for example via OpenTelemetry).
/// </summary>
public static class CronSchedulerMetrics
{
    public static readonly Meter Meter = new("Rinsen.CronScheduler");

    /// <summary>Number of job executions that completed successfully.</summary>
    public static readonly Counter<long> JobsCompleted =
        Meter.CreateCounter<long>("cron.jobs.completed", null, "Number of job executions that completed successfully");

    /// <summary>Number of job executions that failed with an exception.</summary>
    public static readonly Counter<long> JobsFailed =
        Meter.CreateCounter<long>("cron.jobs.failed", null, "Number of job executions that failed");

    /// <summary>Number of job executions that were skipped because a previous execution was still running.</summary>
    public static readonly Counter<long> JobsSkipped =
        Meter.CreateCounter<long>("cron.jobs.skipped", null, "Number of job executions skipped due to overlap");

    /// <summary>Duration of job executions, in seconds.</summary>
    public static readonly Histogram<double> JobDuration =
        Meter.CreateHistogram<double>("cron.job.duration", "s", "Duration of job executions");
}
