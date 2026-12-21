using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Rinsen.CronScheduler;

/// <summary>
/// Dependency injection extensions for the cron scheduler.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="Scheduler"/> and <see cref="IScheduler"/> as singletons.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="timeZone">
    /// The time zone the expressions are evaluated in. Defaults to <see cref="TimeZoneInfo.Local"/>.
    /// </param>
    public static IServiceCollection AddCronScheduler(this IServiceCollection services, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(timeZone ?? TimeZoneInfo.Local);
        services.TryAddSingleton<Scheduler>();
        services.TryAddSingleton<IScheduler>(sp => sp.GetRequiredService<Scheduler>());
        return services;
    }
}
