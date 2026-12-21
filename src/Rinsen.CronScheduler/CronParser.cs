using System.Globalization;

namespace Rinsen.CronScheduler;

/// <summary>
/// Parses cron expressions of the form:
/// <c>minute hour day-of-month month day-of-week [year]</c>
/// where the optional sixth field is a year (1-9999), not seconds.
/// </summary>
/// <remarks>
/// Supported syntax per field:
/// <list type="bullet">
///   <item><description><c>*</c> — any value</description></item>
///   <item><description><c>5</c> — a single value</description></item>
///   <item><description><c>5,8</c> — a list of values</description></item>
///   <item><description><c>5-8</c> — an inclusive range</description></item>
///   <item><description><c>*/10</c> — a step over the full range</description></item>
///   <item><description><c>5-20/5</c> — a step over a range</description></item>
///   <item><description><c>JAN-MAR</c>, <c>MON-FRI</c> — symbolic month/day names (case-insensitive)</description></item>
/// </list>
/// Named shortcuts are also accepted: <c>@midnight</c>/<c>@daily</c>, <c>@hourly</c>, <c>@weekly</c>,
/// <c>@monthly</c> and <c>@yearly</c>/<c>@annually</c>.
/// <c>?</c>, <c>L</c>, <c>W</c> and <c>#</c> are not supported and are rejected.
/// All values are validated at parse time; invalid expressions throw
/// <see cref="ArgumentException"/> or <see cref="ArgumentOutOfRangeException"/>.
/// </remarks>
public sealed class CronParser
{
    public const string Asterisk = "*";

    /// <summary>
    /// Parses <paramref name="expression"/> into a validated <see cref="CronExpression"/>
    /// evaluated in the local time zone.
    /// </summary>
    /// <exception cref="ArgumentException">The expression is empty, has the wrong number of parts, or contains unsupported syntax.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A field value is outside its valid range.</exception>
    public static CronExpression Parse(string expression)
        => Parse(expression, null);

    /// <summary>
    /// Parses <paramref name="expression"/> into a validated <see cref="CronExpression"/>
    /// evaluated in <paramref name="timeZone"/> (default <see cref="TimeZoneInfo.Local"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The expression is empty, has the wrong number of parts, or contains unsupported syntax.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A field value is outside its valid range.</exception>
    public static CronExpression Parse(string expression, TimeZoneInfo? timeZone)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new ArgumentException("Cron expression must not be null or empty.", nameof(expression));
        }

        if (expression.TrimStart().StartsWith('@'))
        {
            var shortcut = ResolveShortcut(expression);
            if (shortcut is null)
            {
                throw new ArgumentException(
                    $"Unknown cron shortcut '{expression}'. Supported: @midnight, @hourly, @daily, @weekly, @monthly, @yearly.",
                    nameof(expression));
            }

            return Parse(shortcut, timeZone);
        }

        // Note: the Quartz tokens '?', 'L', 'W' and '#' are not pre-checked here because 'L' and
        // 'W' are also letters inside valid names (JUL, WED). Instead they are rejected naturally
        // by the field parser, which only accepts numbers and symbolic names.
        var parts = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 5 or > 6)
        {
            throw new ArgumentException(
                $"Cron expression must have 5 or 6 parts, but '{expression}' has {parts.Length}.",
                nameof(expression));
        }

        var minutes = ParseField(parts[0], "minute", 0, 59, expression);
        var hours = ParseField(parts[1], "hour", 0, 23, expression);
        var daysOfMonth = ParseField(parts[2], "day-of-month", 1, 31, expression);
        var months = ParseField(parts[3], "month", 1, 12, expression, ResolveMonthName);
        var daysOfWeek = ParseField(parts[4], "day-of-week", 0, 7, expression, ResolveDayName)
            .Select(day => day == 7 ? 0 : day)
            .Distinct()
            .OrderBy(day => day)
            .ToArray();
        var years = parts.Length == 6
            ? ParseField(parts[5], "year", 1, 9999, expression)
            : Array.Empty<int>();

        return new CronExpression(minutes, hours, daysOfMonth, months, daysOfWeek, years, timeZone);
    }

    private static int[] ParseField(string data, string fieldName, int min, int max, string expression, Func<string, int?>? nameResolver = null)
    {
        if (data == Asterisk)
        {
            return Array.Empty<int>();
        }

        var values = new HashSet<int>();
        foreach (var element in data.Split(','))
        {
            foreach (var value in ParseElement(element, fieldName, min, max, expression, nameResolver))
            {
                values.Add(value);
            }
        }

        return values.OrderBy(value => value).ToArray();
    }

    private static IEnumerable<int> ParseElement(string element, string fieldName, int min, int max, string expression, Func<string, int?>? nameResolver)
    {
        var step = 1;
        var range = element;

        var slashIndex = element.IndexOf('/');
        if (slashIndex >= 0)
        {
            range = element[..slashIndex];
            if (!TryParseInt(element[(slashIndex + 1)..], out var parsedStep) || parsedStep < 1)
            {
                throw new ArgumentException(
                    $"Invalid step in '{element}' for {fieldName} in '{expression}'. A step must be a positive integer.",
                    nameof(expression));
            }

            step = parsedStep;
        }

        int start;
        int end;

        if (range == Asterisk)
        {
            if (slashIndex < 0)
            {
                throw new InvalidOperationException("A bare '*' is handled by the caller.");
            }

            start = min;
            end = max;
        }
        else
        {
            var dashIndex = range.IndexOf('-');
            if (dashIndex >= 0)
            {
                if (!TryParseValue(range[..dashIndex], nameResolver, out var parsedStart) ||
                    !TryParseValue(range[(dashIndex + 1)..], nameResolver, out var parsedEnd))
                {
                    throw new ArgumentException(
                        $"Invalid range '{range}' for {fieldName} in '{expression}'.",
                        nameof(expression));
                }

                start = parsedStart;
                end = parsedEnd;
            }
            else
            {
                if (slashIndex >= 0)
                {
                    throw new ArgumentException(
                        $"A step can only be applied to '*' or a range, not to '{element}' ({fieldName} in '{expression}').",
                        nameof(expression));
                }

                if (!TryParseValue(range, nameResolver, out var parsedValue))
                {
                    throw new ArgumentException(
                        $"Invalid {fieldName} value '{range}' in '{expression}'.",
                        nameof(expression));
                }

                start = end = parsedValue;
            }
        }

        if (start < min || start > max || end < min || end > max)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expression),
                $"The {fieldName} value in '{element}' must be between {min} and {max}.");
        }

        if (start > end)
        {
            throw new ArgumentException(
                $"Reversed range '{element}' for {fieldName} in '{expression}'.",
                nameof(expression));
        }

        for (var value = start; value <= end; value += step)
        {
            yield return value;
        }
    }

    private static bool TryParseInt(string text, out int value)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Parses a numeric value, or falls back to a symbolic name (e.g. <c>JAN</c>, <c>MON</c>) when
    /// <paramref name="nameResolver"/> is supplied and recognizes it.
    /// </summary>
    private static bool TryParseValue(string text, Func<string, int?>? nameResolver, out int value)
    {
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        if (nameResolver is not null && nameResolver(text) is { } resolved)
        {
            value = resolved;
            return true;
        }

        value = 0;
        return false;
    }

    private static readonly Dictionary<string, int> MonthNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JAN"] = 1, ["FEB"] = 2, ["MAR"] = 3, ["APR"] = 4, ["MAY"] = 5, ["JUN"] = 6,
        ["JUL"] = 7, ["AUG"] = 8, ["SEP"] = 9, ["OCT"] = 10, ["NOV"] = 11, ["DEC"] = 12,
    };

    private static readonly Dictionary<string, int> DayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SUN"] = 0, ["MON"] = 1, ["TUE"] = 2, ["WED"] = 3, ["THU"] = 4, ["FRI"] = 5, ["SAT"] = 6,
    };

    private static int? ResolveMonthName(string name)
        => MonthNames.TryGetValue(name, out var value) ? value : null;

    private static int? ResolveDayName(string name)
        => DayNames.TryGetValue(name, out var value) ? value : null;

    /// <summary>Maps a named shortcut (e.g. <c>@daily</c>) to its equivalent 5-field expression, or <c>null</c> when unknown.</summary>
    private static string? ResolveShortcut(string expression)
    {
        var name = expression.AsSpan(1).Trim().ToString().ToLowerInvariant();
        return name switch
        {
            "midnight" or "daily" => "0 0 * * *",
            "hourly" => "0 * * * *",
            "weekly" => "0 0 * * 0",
            "monthly" => "0 0 1 * *",
            "yearly" or "annually" => "0 0 1 1 *",
            _ => null,
        };
    }
}
