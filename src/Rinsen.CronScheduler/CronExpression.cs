namespace Rinsen.CronScheduler;

/// <summary>
/// A validated cron expression:
/// <c>minute hour day-of-month month day-of-week [year]</c>.
/// </summary>
/// <remarks>
/// <para>
/// All times are wall-clock times in <see cref="TimeZone"/> (default <see cref="TimeZoneInfo.Local"/>).
/// <see cref="GetNextTimeToRun(DateTime)"/> returns the first matching minute strictly after the
/// supplied time. Wall-clock times that do not exist because of a DST spring-forward transition are
/// skipped; wall-clock times that occur twice because of a DST fall-back transition fire exactly once.
/// </para>
/// <para>
/// When both day-of-month and day-of-week are constrained, a day matches if either one matches
/// (standard cron OR-semantics). Day-of-week values 0 and 7 both mean Sunday; 7 is normalized to 0
/// at parse time.
/// </para>
/// </remarks>
public sealed class CronExpression
{
    public CronExpression(
        IReadOnlyCollection<int> minutes,
        IReadOnlyCollection<int> hours,
        IReadOnlyCollection<int> daysOfMonth,
        IReadOnlyCollection<int> months,
        IReadOnlyCollection<int> daysOfWeek,
        IReadOnlyCollection<int> years,
        TimeZoneInfo? timeZone = null)
    {
        Minutes = ValidateField(minutes, 0, 59, nameof(minutes));
        Hours = ValidateField(hours, 0, 23, nameof(hours));
        DayOfMonth = ValidateField(daysOfMonth, 1, 31, nameof(daysOfMonth));
        Month = ValidateField(months, 1, 12, nameof(months));
        DayOfWeek = ValidateField(daysOfWeek, 0, 6, nameof(daysOfWeek));
        Year = ValidateField(years, 1, 9999, nameof(years));
        TimeZone = timeZone ?? TimeZoneInfo.Local;
    }

    private static int[] ValidateField(IReadOnlyCollection<int> values, int min, int max, string name)
    {
        ArgumentNullException.ThrowIfNull(values);

        var sorted = values.Distinct().OrderBy(value => value).ToArray();
        if (sorted.Length > 0 && (sorted[0] < min || sorted[^1] > max))
        {
            throw new ArgumentOutOfRangeException(name, $"All values must be between {min} and {max}.");
        }

        return sorted;
    }

    /// <summary>Matching minutes (0-59). Empty means any minute.</summary>
    public int[] Minutes { get; }

    /// <summary>Matching hours (0-23). Empty means any hour.</summary>
    public int[] Hours { get; }

    /// <summary>Matching days of month (1-31). Empty means any day.</summary>
    public int[] DayOfMonth { get; }

    /// <summary>Matching months (1-12). Empty means any month.</summary>
    public int[] Month { get; }

    /// <summary>Matching days of week (0-6, Sunday=0). Empty means any day.</summary>
    public int[] DayOfWeek { get; }

    /// <summary>Matching years (1-9999). Empty means any year.</summary>
    public int[] Year { get; }

    /// <summary>The time zone the expression is evaluated in.</summary>
    public TimeZoneInfo TimeZone { get; }

    /// <summary>True when the day-of-month field is constrained.</summary>
    public bool IsDayOfMonthConstrained => DayOfMonth.Length > 0;

    /// <summary>True when the day-of-week field is constrained.</summary>
    public bool IsDayOfWeekConstrained => DayOfWeek.Length > 0;

    /// <summary>
    /// Returns the first time strictly after <paramref name="now"/> (wall-clock time in
    /// <see cref="TimeZone"/>) that matches the expression, or <see langword="null"/> when no
    /// future match exists (for example when the year field has passed).
    /// </summary>
    public DateTime? GetNextTimeToRun(DateTime now)
    {
        var candidate = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(1);
        var limit = now.AddYears(5);

        while (candidate <= limit)
        {
            if (Year.Length > 0 && !Year.Contains(candidate.Year))
            {
                var nextYear = Year.FirstOrDefault(year => year > candidate.Year);
                if (nextYear == 0)
                {
                    return null;
                }

                candidate = new DateTime(nextYear, 1, 1, 0, 0, 0);
                continue;
            }

            if (Month.Length > 0 && !Month.Contains(candidate.Month))
            {
                var nextMonth = Month.FirstOrDefault(month => month > candidate.Month);
                candidate = nextMonth == 0
                    ? new DateTime(candidate.Year + 1, 1, 1, 0, 0, 0)
                    : new DateTime(candidate.Year, nextMonth, 1, 0, 0, 0);
                continue;
            }

            if (!MatchesDay(candidate))
            {
                candidate = candidate.Date.AddDays(1);
                continue;
            }

            if (Hours.Length > 0 && !Hours.Contains(candidate.Hour))
            {
                var nextHour = Hours.FirstOrDefault(hour => hour > candidate.Hour);
                candidate = nextHour == 0
                    ? candidate.Date.AddDays(1)
                    : new DateTime(candidate.Year, candidate.Month, candidate.Day, nextHour, 0, 0);
                continue;
            }

            if (Minutes.Length > 0 && !Minutes.Contains(candidate.Minute))
            {
                var nextMinute = Minutes.FirstOrDefault(minute => minute > candidate.Minute);
                if (nextMinute == 0)
                {
                    // No matching minute remains in this hour: move to the next hour and
                    // use the earliest allowed minute.
                    var nextHourStart = candidate.AddHours(1);
                    candidate = new DateTime(nextHourStart.Year, nextHourStart.Month, nextHourStart.Day, nextHourStart.Hour, Minutes[0], 0);
                }
                else
                {
                    candidate = new DateTime(candidate.Year, candidate.Month, candidate.Day, candidate.Hour, nextMinute, 0);
                }

                continue;
            }

            if (!TimeZone.IsInvalidTime(candidate))
            {
                return candidate;
            }

            // The wall-clock time does not exist (DST spring-forward gap): skip it.
            candidate = candidate.AddMinutes(1);
        }

        return null;
    }

    /// <summary>True when <paramref name="now"/> (wall-clock time in <see cref="TimeZone"/>) matches the expression.</summary>
    public bool ShouldRunNow(DateTime now)
    {
        if (Minutes.Length > 0 && !Minutes.Contains(now.Minute))
        {
            return false;
        }

        if (Hours.Length > 0 && !Hours.Contains(now.Hour))
        {
            return false;
        }

        if (!MatchesDay(now))
        {
            return false;
        }

        if (Year.Length > 0 && !Year.Contains(now.Year))
        {
            return false;
        }

        return true;
    }

    /// <summary>Returns the expression as a cron string, e.g. <c>30 9 * * 1-5</c> (year field <c>*</c> when unconstrained).</summary>
    public string ToCronString()
        => string.Join(' ', new[] { Format(Minutes), Format(Hours), Format(DayOfMonth), Format(Month), Format(DayOfWeek), Format(Year) });

    private static string Format(int[] values)
        => values.Length == 0 ? CronParser.Asterisk : string.Join(',', values);

    private bool MatchesDay(DateTime value)
    {
        if (DayOfMonth.Length > 0 && DayOfWeek.Length > 0)
        {
            // Standard cron: when both day-of-month and day-of-week are constrained,
            // a day matches if either one matches.
            return DayOfMonth.Contains(value.Day) || DayOfWeek.Contains((int)value.DayOfWeek);
        }

        if (DayOfMonth.Length > 0)
        {
            return DayOfMonth.Contains(value.Day);
        }

        if (DayOfWeek.Length > 0)
        {
            return DayOfWeek.Contains((int)value.DayOfWeek);
        }

        return true;
    }
}
