using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Rinsen.CronScheduler.Tests;

public class SchedulerTests
{
    private static (Scheduler Scheduler, FakeTimeProvider Time) CreateScheduler(DateTime utcNow)
    {
        var time = new FakeTimeProvider(utcNow);
        var scheduler = new Scheduler(time, NullLogger<Scheduler>.Instance, TimeZoneInfo.Utc);
        return (scheduler, time);
    }

    [Fact]
    public async Task NoScheduledJob_ReturnsOnCancellation()
    {
        // Regression: the old scheduler waited ~24.8 days (DateTime.MaxValue) when it had no tasks.
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));

        using var cts = new CancellationTokenSource(1000);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await scheduler.RunAsync(cts.Token);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ScheduleJob_FiresAtNextMinute()
    {
        var (scheduler, time) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();
        scheduler.ScheduleTask("* * * * * *", _ => work.DoWork());

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // 14:44:00 is due.
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task ScheduleAsyncJob_FiresAtNextMinute()
    {
        var (scheduler, time) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();
        scheduler.ScheduleTask("* * * * * *", async ct =>
        {
            await Task.Delay(1, ct);
            work.DoWork();
        });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1));
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task ScheduleMultipleJobs_AllFire()
    {
        var (scheduler, time) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();
        var work2 = new WorkCounter();
        var work3 = new WorkCounter();
        scheduler.ScheduleTask("* * * * * *", _ => work.DoWork());
        scheduler.ScheduleTask("* * * * *", _ => work2.DoWork());
        scheduler.ScheduleTask("* * * * *", async ct =>
        {
            await Task.Delay(1, ct);
            work3.DoWork();
        });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1));
        await TestClock.WaitUntilAsync(() => work.Count == 1 && work2.Count == 1 && work3.Count == 1);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
        Assert.Equal(1, work2.Count);
        Assert.Equal(1, work3.Count);
    }

    [Fact]
    public async Task JobWithPastYear_DoesNotFire()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();
        scheduler.ScheduleTask("* * * * * 2018", _ => work.DoWork());

        using var cts = new CancellationTokenSource(1500);
        await scheduler.RunAsync(cts.Token);

        Assert.Equal(0, work.Count);
    }

    [Fact]
    public async Task JobFiresExactlyOnce()
    {
        var (scheduler, time) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 58));
        var work = new WorkCounter();
        scheduler.ScheduleTask("44 14 * * * 2019", _ => work.DoWork());

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(2)); // 14:44:00 is due.
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        // The next occurrence is the following day at 14:44; advancing one more minute must not fire it.
        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromMinutes(1));
        await Task.Delay(200);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task CancelBeforeFire_DoesNotFire()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 48));
        var work = new WorkCounter();
        scheduler.ScheduleTask("44 14 * * * 2019", _ => work.DoWork());

        using var cts = new CancellationTokenSource(1000);
        await scheduler.RunAsync(cts.Token);

        Assert.Equal(0, work.Count);
    }

    [Fact]
    public async Task JobTakesMoreThanOneMinute_LogsWarning()
    {
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var logger = new CapturingLogger<Scheduler>();
        var scheduler = new Scheduler(time, logger, TimeZoneInfo.Utc);
        // The job itself advances the clock by two minutes, so the run takes "more than one minute".
        scheduler.ScheduleTask("* * * * * *", _ => time.Advance(TimeSpan.FromMinutes(2)));

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // 14:44:00 is due; the job runs and advances the clock.
        await TestClock.WaitUntilAsync(() => logger.HasMessage(LogLevel.Warning, "more than one minute"));

        cts.Cancel();
        await runTask;
    }

    [Fact]
    public async Task ChangeScheduleBeforeFire_DoesNotFire()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 58));
        var work = new WorkCounter();
        var id = scheduler.ScheduleTask("44 14 * * * 2019", _ => work.DoWork());

        scheduler.ChangeSchedule(id, "50 14 * * * 2019");

        using var cts = new CancellationTokenSource(2000);
        await scheduler.RunAsync(cts.Token);

        Assert.Equal(0, work.Count);
    }

    [Fact]
    public async Task ChangeScheduleWithExternalId_DoesNotFire()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 58));
        var work = new WorkCounter();
        var id = Guid.NewGuid();
        scheduler.ScheduleTask(id, "44 14 * * * 2019", _ => work.DoWork());

        scheduler.ChangeSchedule(id, "50 14 * * * 2019");

        using var cts = new CancellationTokenSource(2000);
        await scheduler.RunAsync(cts.Token);

        Assert.Equal(0, work.Count);
    }

    [Fact]
    public async Task StopBeforeFire_JobIsCancelledAndLoopExits()
    {
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var logger = new CapturingLogger<Scheduler>();
        var scheduler = new Scheduler(time, logger, TimeZoneInfo.Utc);
        var started = new ManualResetEventSlim(false);
        var work = new WorkCounter();
        scheduler.ScheduleTask("44 14 * * * 2019", async ct =>
        {
            started.Set();
            await Task.Delay(10000, ct);
            work.DoWork();
        });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // 14:44:00 is due; the job starts and blocks on its delay.
        await TestClock.WaitUntilAsync(() => started.IsSet, TimeSpan.FromSeconds(2));

        scheduler.Stop();

        await runTask;

        Assert.Equal(0, work.Count);
        Assert.False(logger.HasMessage(LogLevel.Error, "Failed to execute job"));
    }

    [Fact]
    public async Task OneJobFails_OtherStillRuns_AndErrorIsLogged()
    {
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var logger = new CapturingLogger<Scheduler>();
        var scheduler = new Scheduler(time, logger, TimeZoneInfo.Utc);
        var work = new WorkCounter();
        scheduler.ScheduleTask("* * * * * *", _ => work.DoWork());
        scheduler.ScheduleTask("* * * * * *", _ => throw new InvalidOperationException("Fail!!"));

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1));
        await TestClock.WaitUntilAsync(() => work.Count == 1 && logger.HasMessage(LogLevel.Error, "Failed to execute job"));

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task ClockJumpsPastTarget_NoNegativeDelayCrash()
    {
        // Regression: the old scheduler computed the delay from two separate clock reads and
        // crashed with ArgumentOutOfRangeException when the clock crossed the target in between.
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var scheduler = new Scheduler(time, NullLogger<Scheduler>.Instance, TimeZoneInfo.Utc);
        var work = new WorkCounter();
        scheduler.ScheduleTask("44 14 * * * 2019", _ => work.DoWork());

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(2)); // The clock jumps past the 14:44:00 target.
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task StopThenRunAgain_ReturnsPromptly()
    {
        // Regression: the old scheduler busy-looped (13.8 M clock reads in 2 s) after Stop().
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        scheduler.Stop();

        using var cts = new CancellationTokenSource(2000);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await scheduler.RunAsync(cts.Token);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task TaskAddedAfterStart_FiresPromptly()
    {
        // Regression: the old scheduler noticed a newly added task only after ~24.8 days.
        var (scheduler, time) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await Task.Delay(200); // Let the loop reach its wait.
        scheduler.ScheduleTask("* * * * * *", _ => work.DoWork());
        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1));
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task UnscheduleTask_RemovedJobDoesNotFire()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var work = new WorkCounter();
        var id = scheduler.ScheduleTask("* * * * * *", _ => work.DoWork());
        Assert.True(scheduler.UnscheduleTask(id));
        Assert.False(scheduler.UnscheduleTask(id));

        using var cts = new CancellationTokenSource(2000);
        await scheduler.RunAsync(cts.Token);

        Assert.Equal(0, work.Count);
    }

    [Fact]
    public void DuplicateId_Throws()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));
        var id = Guid.NewGuid();
        scheduler.ScheduleTask(id, "* * * * * *", _ => { });

        Assert.Throws<ArgumentException>(() => scheduler.ScheduleTask(id, "* * * * * *", _ => { }));
    }

    [Fact]
    public async Task SecondRunAsync_Throws()
    {
        var (scheduler, _) = CreateScheduler(new DateTime(2019, 11, 6, 14, 43, 59));

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);
        await Task.Delay(200);

        // RunAsync throws synchronously (the already-running guard) before any await,
        // so Assert.Throws is the correct assertion. The statement-body lambda binds to
        // the Action overload, not the obsolete Func<Task> overload.
        Assert.Throws<InvalidOperationException>(() => { scheduler.RunAsync(CancellationToken.None); });

        cts.Cancel();
        await runTask;
    }

    [Fact]
    public async Task OverlappingExecution_IsSkipped()
    {
        // Regression: the old scheduler ran jobs sequentially in one loop, so one slow job
        // stalled all others. New behavior: skip-on-overlap per job.
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var logger = new CapturingLogger<Scheduler>();
        var scheduler = new Scheduler(time, logger, TimeZoneInfo.Utc);
        var work = new WorkCounter();
        var release = new ManualResetEventSlim(false);
        scheduler.ScheduleTask("* * * * * *", async ct =>
        {
            work.DoWork();
            release.Wait(ct); // Hold the run slot past the next occurrence.
        });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // First occurrence (14:44:00) fires; the job holds the slot.
        await TestClock.WaitUntilAsync(() => work.Count == 1);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromMinutes(1)); // Second occurrence (14:45:00) is skipped: overlap.
        await TestClock.WaitUntilAsync(() => logger.HasMessage(LogLevel.Warning, "Skipping job"));

        release.Set();
        cts.Cancel();
        await runTask;

        Assert.Equal(1, work.Count);
    }

    [Fact]
    public async Task CancellationMidJob_IsClean()
    {
        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var logger = new CapturingLogger<Scheduler>();
        var scheduler = new Scheduler(time, logger, TimeZoneInfo.Utc);
        var started = new ManualResetEventSlim(false);
        var work = new WorkCounter();
        scheduler.ScheduleTask("* * * * * *", async ct =>
        {
            started.Set();
            await Task.Delay(30000, ct);
            work.DoWork();
        });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // The job starts, blocked on its delay.
        await TestClock.WaitUntilAsync(() => started.IsSet, TimeSpan.FromSeconds(2));

        cts.Cancel();

        await runTask;

        Assert.Equal(0, work.Count);
        Assert.False(logger.HasMessage(LogLevel.Error, "Failed to execute job"));
    }
}
