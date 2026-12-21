# Rinsen.CronScheduler

A dependency-free cron scheduler for .NET 11.

- **Zero external dependencies** — the library has no NuGet package references; the
  next-occurrence algorithm is implemented in-house.
- **net11.0**, AOT-compatible and trimmable.
- **DST-aware** — expressions are evaluated as wall-clock time in a configurable time zone.
  Wall-clock times that do not exist because of a spring-forward transition are skipped; times
  that occur twice because of a fall-back transition fire exactly once.
- **Testable** — all time reads and waits go through `TimeProvider` and `TimeZoneInfo`, so tests
  can drive the scheduler with a fake clock.

## Cron syntax

`minute hour day-of-month month day-of-week [year]`

| Field          | Range  | Notes                                          |
| -------------- | ------ | ---------------------------------------------- |
| minute         | 0-59   |                                                |
| hour           | 0-23   |                                                |
| day-of-month   | 1-31   |                                                |
| month          | 1-12   | `JAN`-`DEC` names accepted                      |
| day-of-week    | 0-6    | 0 = Sunday; `7` and `SUN`-`SAT` names accepted  |
| year (optional)| 1-9999 | The sixth field is a **year**, not seconds      |

Per-field syntax: `*`, `5`, `5,8`, `5-8`, `*/10`, `5-20/5`, and symbolic names such as
`JAN-MAR` or `MON-FRI` (case-insensitive, and combinable with lists and steps, e.g. `JAN-MAR/2`).

Named shortcuts are also accepted: `@midnight`, `@hourly`, `@daily`, `@weekly`, `@monthly` and
`@yearly` (with `@annually` as an alias for `@yearly`).

`?`, `L`, `W` and `#` (Quartz extensions) are not supported and are rejected. All values are
validated at parse time; invalid expressions throw `ArgumentException` or
`ArgumentOutOfRangeException`.

When both day-of-month and day-of-week are constrained, a day matches if **either** one matches
(standard cron OR-semantics).

## Usage

### Scheduler

```csharp
using Rinsen.CronScheduler;

var scheduler = new Scheduler(TimeProvider.System, NullLogger<Scheduler>.Instance, TimeZoneInfo.Utc);

var id = scheduler.ScheduleTask("30 9 * * 1-5", ct => Console.WriteLine("weekdays at 09:30"));
var asyncId = scheduler.ScheduleTask("0 0 1 * *", async ct => await SyncThings(ct));

await using var _ = scheduler; // stops the loop and disposes
await scheduler.RunAsync(CancellationToken.None);
```

Tasks can also be managed by explicit id: `ScheduleTask(Guid, ...)`, `UnscheduleTask(Guid)`,
`ChangeSchedule(Guid, string)` (takes effect on the next loop iteration) and
`ChangeSchedules(IEnumerable<ScheduleItem>)`. `Stop()` is terminal for the instance — a later
`RunAsync` returns immediately; create a new `Scheduler` to schedule again.

### Dependency injection

```csharp
services.AddCronScheduler(TimeZoneInfo.Utc); // registers TimeProvider, TimeZoneInfo, Scheduler, IScheduler
```

### JobHandler (DI-scoped jobs)

`JobHandler` runs a single `ICronJob` on a schedule, resolving it from a **fresh DI scope per
execution** (falling back to the instance supplied to the constructor when it is not registered):

```csharp
public sealed class ReportJob : ICronJob
{
    private readonly IReportService _reports;
    public ReportJob(IReportService reports) => _reports = reports;
    public Task RunJob(CancellationToken ct) => _reports.GenerateAsync(ct);
}

services.AddScoped<ReportJob>();

var handler = new JobHandler(
    Guid.NewGuid(),
    new ReportJob(placeholder),      // fallback instance
    "0 12 * * *",
    scopeFactory,
    TimeProvider.System,
    TimeZoneInfo.Utc);

await handler.StartAsync<ReportJob>();
await handler.ChangeScheduleAsync<ReportJob>("0 13 * * *");
await handler.StopAsync();
```

### Standalone expression evaluation

```csharp
var expression = CronParser.Parse("30 9 * * 1-5", TimeZoneInfo.Utc);
DateTime? next = expression.GetNextTimeToRun(DateTime.UtcNow); // strictly after the supplied time
bool due = expression.ShouldRunNow(DateTime.UtcNow);
string cron = expression.ToCronString();
```

## Behavior

- Missed occurrences (for example after a long pause) are skipped, not replayed.
- **Skip-on-overlap**: a task whose previous execution is still running when its next occurrence
  is due skips that occurrence (per task; other tasks are unaffected).
- One failing task does not affect other tasks or the scheduler loop.
- Jobs run concurrently on thread-pool threads; the scheduler loop is never blocked by job code.

## Metrics

The `Rinsen.CronScheduler` meter (see `CronSchedulerMetrics`) emits:

| Instrument             | Type      | Description                                  |
| ---------------------- | --------- | -------------------------------------------- |
| `cron.jobs.completed`  | counter   | Executions that completed successfully        |
| `cron.jobs.failed`     | counter   | Executions that failed with an exception      |
| `cron.jobs.skipped`    | counter   | Executions skipped due to overlap             |
| `cron.job.duration`    | histogram | Execution duration in seconds                 |

Register a `MeterListener` (for example via OpenTelemetry) to collect them.

## Testing

Waits are scheduled through `TimeProvider.CreateTimer`, so a fake `TimeProvider` that drives its
timers from a manually advanced clock makes the scheduler fully deterministic — no real-time
waiting in tests.
