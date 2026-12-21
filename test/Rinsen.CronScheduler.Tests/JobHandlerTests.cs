using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Rinsen.CronScheduler.Tests;

public class JobHandlerTests
{
    private sealed class CountingJob : ICronJob
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Task RunJob(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
    }

    private sealed class FallbackJob : ICronJob
    {
        public Task RunJob(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class BlockingJob : ICronJob
    {
        public ManualResetEventSlim Started { get; } = new(false);

        public Task RunJob(CancellationToken cancellationToken)
        {
            Started.Set();
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class ScopeTracker
    {
        private static readonly object Gate = new();
        private static readonly HashSet<ScopeTracker> Instances = new();

        public static int InstanceCount
        {
            get
            {
                lock (Gate)
                {
                    return Instances.Count;
                }
            }
        }

        public ScopeTracker()
        {
            lock (Gate)
            {
                Instances.Add(this);
            }
        }
    }

    private sealed class FlakyJob : ICronJob
    {
        private static int _runs;

        public static int Runs => Volatile.Read(ref _runs);

        // Depends on a scoped service so each fresh per-execution scope instantiates a new one,
        // letting the test count how many distinct scopes the loop used.
        public ScopeTracker Tracker { get; }

        public FlakyJob(ScopeTracker tracker)
            => Tracker = tracker;

        public Task RunJob(CancellationToken cancellationToken)
        {
            var run = Interlocked.Increment(ref _runs);
            if (run == 1)
            {
                throw new InvalidOperationException("first run fails");
            }

            return Task.CompletedTask;
        }
    }

    private static (JobHandler Handler, FakeTimeProvider Time) CreateHandler(
        ICronJob job,
        string cronExpression,
        DateTime utcNow,
        IServiceScopeFactory scopeFactory)
    {
        var time = new FakeTimeProvider(utcNow);
        var handler = new JobHandler(
            Guid.NewGuid(),
            job,
            cronExpression,
            scopeFactory,
            time,
            TimeZoneInfo.Utc,
            NullLogger<JobHandler>.Instance);
        return (handler, time);
    }

    [Fact]
    public async Task JobFailsOnce_LoopContinues_AndEachExecutionGetsFreshScope()
    {
        // Regression (C10): the old JobHandler created one DI scope for the whole loop and
        // reused it forever. New behavior: a fresh scope per execution.
        // Also verifies that a failing execution does not kill the loop.
        var services = new ServiceCollection();
        services.AddScoped<ScopeTracker>();
        services.AddScoped<FlakyJob>();
        await using var provider = services.BuildServiceProvider();

        var (handler, time) = CreateHandler(
            new FallbackJob(),
            "* * * * * *",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<FlakyJob>();

        await TestClock.AdvanceUntilAsync(time, () => FlakyJob.Runs == 1, TimeSpan.FromMinutes(1)); // First execution throws.
        await TestClock.AdvanceUntilAsync(time, () => FlakyJob.Runs == 2, TimeSpan.FromMinutes(1)); // Second execution succeeds.

        await handler.StopAsync();

        Assert.Equal(2, ScopeTracker.InstanceCount); // A fresh scope per execution.
    }

    [Fact]
    public async Task FallsBackToProvidedInstanceWhenNotRegistered()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var job = new CountingJob();
        var (handler, time) = CreateHandler(
            job,
            "* * * * * *",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<CountingJob>();

        // CountingJob is not registered, so the provided instance runs.
        await TestClock.AdvanceUntilAsync(time, () => job.Count == 1, TimeSpan.FromMinutes(1));

        await handler.StopAsync();

        Assert.Equal(1, job.Count);
    }

    [Fact]
    public async Task LongDelay_DoesNotOverflow()
    {
        // Regression (C9): the old JobHandler cast TotalMilliseconds to int; delays beyond
        // 24.85 days overflowed to a negative value and killed the loop with an unobserved fault.
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var (handler, _) = CreateHandler(
            new CountingJob(),
            "0 12 1 1 *",
            new DateTime(2026, 12, 1, 12, 0, 0),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<CountingJob>();
        await Task.Delay(200);

        Assert.True(handler.IsRunning); // The old code's loop was already dead here.
        await handler.StopAsync();
        Assert.False(handler.IsRunning);
    }

    [Fact]
    public async Task StopAsyncCancelsRunningJob_WithoutDeadlock()
    {
        // Regression: the old JobHandler.Stop() blocked the calling thread with
        // _runningTask.Wait(), which deadlocks when the job does not observe the token.
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var job = new BlockingJob();
        var (handler, time) = CreateHandler(
            job,
            "* * * * * *",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<BlockingJob>();

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // 14:44:00 is due; the job starts.
        await TestClock.WaitUntilAsync(() => job.Started.IsSet, TimeSpan.FromSeconds(2)); // The job is now blocked on its infinite delay.

        var stopTask = handler.StopAsync();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(10)); // Must not deadlock.

        Assert.False(handler.IsRunning);
    }

    [Fact]
    public async Task NoMoreOccurrences_LoopStopsCleanly()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var (handler, _) = CreateHandler(
            new FallbackJob(),
            "* * * * * 2018",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<FallbackJob>();
        await Task.Delay(200);

        Assert.False(handler.IsRunning);
    }

    [Fact]
    public async Task ChangeScheduleAsync_AppliesNewSchedule()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var job = new CountingJob();
        var (handler, time) = CreateHandler(
            job,
            "50 14 * * * *",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<CountingJob>();
        await Task.Delay(200);

        await handler.ChangeScheduleAsync<CountingJob>("44 14 * * * *");

        // The new schedule fires at 14:44:00.
        await TestClock.AdvanceUntilAsync(time, () => job.Count == 1, TimeSpan.FromMinutes(1));

        await handler.StopAsync();

        Assert.Equal(1, job.Count);
    }

    [Fact]
    public async Task StartAsyncTwice_Throws()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var (handler, _) = CreateHandler(
            new FallbackJob(),
            "* * * * * *",
            new DateTime(2019, 11, 6, 14, 43, 59),
            provider.GetRequiredService<IServiceScopeFactory>());

        var loop = handler.StartAsync<FallbackJob>();

        // StartAsync throws synchronously (the already-running guard) before any await,
        // so Assert.Throws is the correct assertion. The statement-body lambda binds to
        // the Action overload, not the obsolete Func<Task> overload.
        Assert.Throws<InvalidOperationException>(() => { handler.StartAsync<FallbackJob>(); });

        await handler.StopAsync();
    }

    [Fact]
    public void TryBeginRun_SecondCallWhileRunning_ReturnsFalse()
    {
        var task = new ScheduledTask(Guid.NewGuid(), CronParser.Parse("* * * * * *"), _ => { }, null);

        Assert.True(task.TryBeginRun());
        Assert.False(task.TryBeginRun());
        task.EndRun();
        Assert.True(task.TryBeginRun());
        task.EndRun();
    }
}
