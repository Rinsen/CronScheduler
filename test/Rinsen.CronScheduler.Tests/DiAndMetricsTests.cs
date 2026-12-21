using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Rinsen.CronScheduler.Tests;

public class DiAndMetricsTests
{
    [Fact]
    public async Task AddCronScheduler_RegistersServices()
    {
        var services = new ServiceCollection();
        services.AddCronScheduler(TimeZoneInfo.Utc);
        services.AddSingleton<ILogger<Scheduler>>(NullLogger<Scheduler>.Instance);
        await using var provider = services.BuildServiceProvider();

        var scheduler = provider.GetRequiredService<IScheduler>();

        Assert.IsType<Scheduler>(scheduler);
        Assert.Same(provider.GetRequiredService<Scheduler>(), scheduler);
        Assert.NotNull(provider.GetRequiredService<TimeProvider>());
        Assert.Equal(TimeZoneInfo.Utc, provider.GetRequiredService<TimeZoneInfo>());
    }

    [Fact]
    public async Task AddCronScheduler_DefaultsToLocalTimeZone()
    {
        var services = new ServiceCollection();
        services.AddCronScheduler();
        services.AddSingleton<ILogger<Scheduler>>(NullLogger<Scheduler>.Instance);
        await using var provider = services.BuildServiceProvider();

        Assert.Equal(TimeZoneInfo.Local, provider.GetRequiredService<TimeZoneInfo>());
    }

    [Fact]
    public async Task RunningJob_EmitsMetrics()
    {
        var completed = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == CronSchedulerMetrics.Meter.Name)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "cron.jobs.completed")
            {
                Interlocked.Add(ref completed, measurement);
            }
        });
        listener.Start();

        var time = new FakeTimeProvider(new DateTime(2019, 11, 6, 14, 43, 59));
        var scheduler = new Scheduler(time, NullLogger<Scheduler>.Instance, TimeZoneInfo.Utc);
        scheduler.ScheduleTask("* * * * * *", _ => { });

        using var cts = new CancellationTokenSource();
        var runTask = scheduler.RunAsync(cts.Token);

        await TestClock.AdvanceAfterReadyAsync(time, TimeSpan.FromSeconds(1)); // 14:44:00 is due.
        await TestClock.WaitUntilAsync(() => Volatile.Read(ref completed) >= 1);

        cts.Cancel();
        await runTask;

        Assert.True(completed >= 1, $"expected at least one completed job, got {completed}");
    }
}
