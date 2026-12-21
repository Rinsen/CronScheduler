using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Rinsen.CronScheduler.Tests;

/// <summary>
/// A deterministic <see cref="TimeProvider"/> for tests: the clock starts at a fixed UTC
/// instant and is advanced explicitly with <see cref="Advance"/>. <see cref="CreateTimer"/>
/// schedules callbacks on the fake clock, so a wait driven by the provider completes exactly
/// when <see cref="Advance"/> moves the clock past its due time.
/// </summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private sealed class TimerEntry
    {
        public long DueTicks;
        public Action Callback = null!;
        public bool Disposed;
    }

    private long _utcTicks;
    private readonly object _gate = new();
    private readonly List<TimerEntry> _timers = [];

    /// <summary>
    /// Creates a fake clock starting at <paramref name="utcNow"/>, interpreted as UTC wall-clock
    /// time. (A <see cref="DateTime"/> is not implicitly converted to a <see cref="DateTimeOffset"/>
    /// as UTC, so this overload exists to make the UTC intent explicit at the call site.)
    /// </summary>
    public FakeTimeProvider(DateTime utcNow)
        : this(new DateTimeOffset(utcNow, TimeSpan.Zero))
    { }

    public FakeTimeProvider(DateTimeOffset utcNow)
        => _utcTicks = utcNow.UtcTicks;

    public DateTimeOffset UtcNow => new DateTimeOffset(Volatile.Read(ref _utcTicks), TimeSpan.Zero);

    /// <summary>
    /// The number of live (non-disposed) timers scheduled on this clock. Tests use this to
    /// know the loop has set up its next wait before advancing the clock.
    /// </summary>
    public int PendingTimerCount
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count(t => !t.Disposed);
            }
        }
    }

    /// <summary>Advances the fake clock and fires any timers that have come due.</summary>
    public void Advance(TimeSpan by)
    {
        Interlocked.Add(ref _utcTicks, by.Ticks);
        FireDueTimers();
    }

    public override DateTimeOffset GetUtcNow()
        => UtcNow;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var entry = new TimerEntry
        {
            DueTicks = UtcNow.UtcTicks + dueTime.Ticks,
            Callback = () => callback(state),
        };

        lock (_gate)
        {
            _timers.Add(entry);
        }

        FireDueTimers();

        return new FakeTimer(entry);
    }

    private void FireDueTimers()
    {
        List<TimerEntry> due;
        lock (_gate)
        {
            var now = Volatile.Read(ref _utcTicks);
            due = _timers.Where(t => !t.Disposed && t.DueTicks <= now).ToList();
            foreach (var entry in due)
            {
                _timers.Remove(entry);
            }
        }

        // Fire outside the lock so a callback cannot deadlock against Advance().
        foreach (var entry in due)
        {
            entry.Callback();
        }
    }

    private sealed class FakeTimer : ITimer
    {
        private readonly TimerEntry _entry;

        public FakeTimer(TimerEntry entry)
            => _entry = entry;

        public bool Change(TimeSpan dueTime, TimeSpan period)
            => true;

        public void Dispose()
            => _entry.Disposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A job counter that records how many times it ran.</summary>
public sealed class WorkCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Increment() => Interlocked.Increment(ref _count);

    public void DoWork() => Increment();

    public Task DoWorkAsync()
    {
        Increment();
        return Task.CompletedTask;
    }
}

/// <summary>Records log messages so tests can assert on them.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
    where T : class
{
    public sealed record Entry(LogLevel Level, string Message, Exception? Exception);

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public bool HasMessage(LogLevel level, string substring)
        => Entries.Any(e => e.Level == level && e.Message.Contains(substring, StringComparison.OrdinalIgnoreCase));

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_gate)
        {
            _entries.Add(new Entry(logLevel, formatter(state, exception), exception));
        }
    }
}

/// <summary>Test helpers for driving and observing the fake clock.</summary>
public static class TestClock
{
    /// <summary>
    /// Waits until <paramref name="condition"/> is true (polling in real time) or throws
    /// <see cref="TimeoutException"/> when <paramref name="timeout"/> elapses.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(condition);

        var limit = timeout ?? TimeSpan.FromSeconds(5);
        var stopwatch = Stopwatch.StartNew();

        while (!condition())
        {
            if (stopwatch.Elapsed > limit)
            {
                throw new TimeoutException("The expected condition was not met within the timeout.");
            }

            await Task.Delay(10, cancellationToken);
        }
    }

    /// <summary>
    /// Waits until the loop has set up its next wait (a pending timer), then advances the clock
    /// by <paramref name="by"/>. This avoids the race where the clock is advanced before the loop
    /// has scheduled its wait, which would make the loop skip the intended occurrence.
    /// </summary>
    public static async Task AdvanceAfterReadyAsync(FakeTimeProvider time, TimeSpan by)
    {
        ArgumentNullException.ThrowIfNull(time);

        await WaitUntilAsync(() => time.PendingTimerCount > 0);
        time.Advance(by);
    }

    /// <summary>
    /// Repeatedly advances <paramref name="time"/> by <paramref name="step"/> (giving the loop a
    /// moment to observe each step) until <paramref name="condition"/> is true, or throws
    /// <see cref="TimeoutException"/> when <paramref name="timeout"/> elapses.
    /// </summary>
    public static async Task AdvanceUntilAsync(FakeTimeProvider time, Func<bool> condition, TimeSpan step, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(condition);

        var limit = timeout ?? TimeSpan.FromSeconds(5);
        var stopwatch = Stopwatch.StartNew();

        while (!condition())
        {
            if (stopwatch.Elapsed > limit)
            {
                throw new TimeoutException("The expected condition was not met within the timeout.");
            }

            time.Advance(step);
            await Task.Delay(20);
        }
    }
}
