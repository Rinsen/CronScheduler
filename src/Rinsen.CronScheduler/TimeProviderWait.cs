namespace Rinsen.CronScheduler;

/// <summary>
/// Internal helpers for waiting on a <see cref="TimeProvider"/>-driven clock.
/// </summary>
internal static class TimeProviderWait
{
    /// <summary>
    /// Waits for <paramref name="delay"/> as measured by <paramref name="provider"/>'s clock.
    /// Completes when the provider's clock has advanced by <paramref name="delay"/> (or immediately
    /// when <paramref name="cancellationToken"/> is cancelled). This is the testable seam: a fake
    /// <see cref="TimeProvider"/> can override <see cref="TimeProvider.CreateTimer"/> to drive the
    /// wait from its own clock.
    /// </summary>
    public static Task Delay(TimeProvider provider, TimeSpan delay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);

        // Timeout.InfiniteTimeSpan is a *negative* TimeSpan (-1 ms), so the infinite check
        // must come before the "already elapsed" check. Task.Delay treats it as infinite.
        if (delay == Timeout.InfiniteTimeSpan)
        {
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        if (delay <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = provider.CreateTimer(_ => tcs.TrySetResult(true), null, delay, Timeout.InfiniteTimeSpan);
        var registration = cancellationToken.Register(() =>
        {
            timer.Dispose();
            tcs.TrySetCanceled(cancellationToken);
        });

        tcs.Task.ContinueWith(_ =>
        {
            registration.Dispose();
            timer.Dispose();
        }, TaskContinuationOptions.ExecuteSynchronously);

        return tcs.Task;
    }
}
