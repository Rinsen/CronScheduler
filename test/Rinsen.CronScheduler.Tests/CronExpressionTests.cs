using Xunit;

namespace Rinsen.CronScheduler.Tests;

public class CronExpressionTests
{
    private static readonly DateTime Base = new(2018, 9, 29, 20, 22, 15);

    // --- minute field ---

    [Fact]
    public void GivenOnlyMinute_WhenMinuteExistsLaterInThisHour_ThenGetThatMinute()
    {
        var expression = CronParser.Parse("30 * * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 20, 30, 0), expression.GetNextTimeToRun(Base));
    }

    [Fact]
    public void GivenOnlyMinute_WhenMinuteIsNow_ThenGetNextHourMatch()
    {
        var expression = CronParser.Parse("30 * * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 21, 30, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 20, 30, 15)));
    }

    [Fact]
    public void GivenOnlyMinute_WhenMinuteIsZero_ThenGetNextHourMatch()
    {
        var expression = CronParser.Parse("0 * * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 21, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 20, 59, 59)));
    }

    [Fact]
    public void GivenOnlyMinute_WhenMinuteIsNextDay_ThenGetMatchInTheNextDay()
    {
        var expression = CronParser.Parse("10 * * * * *");

        Assert.Equal(new DateTime(2018, 9, 30, 0, 10, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 23, 30, 0)));
    }

    [Fact]
    public void GivenOnlyMinutes_WhenMinutesExistBeforeAndAfterNow_ThenGetNextStep()
    {
        var expression = CronParser.Parse("*/10 * * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 22, 20, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 22, 15, 15)));
    }

    // --- hour field ---

    [Fact]
    public void GivenOnlyHour_WhenHourExistsLaterInTheDay_ThenGetThatHour()
    {
        var expression = CronParser.Parse("* 23 * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 23, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 22, 15, 15)));
    }

    [Fact]
    public void GivenOnlyHour_WhenHourPassed_ThenGetHourInNextDay()
    {
        var expression = CronParser.Parse("* 15 * * * *");

        Assert.Equal(new DateTime(2018, 9, 30, 15, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 22, 15, 15)));
    }

    [Fact]
    public void GivenOnlyHours_WhenHoursExistBeforeAndAfterNow_ThenGetNextHour()
    {
        var expression = CronParser.Parse("* 15,23 * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 23, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 22, 15, 15)));
    }

    [Fact]
    public void GivenOnlyHour_WhenHourIsNowButLastMinute_ThenGetHourInNextDay()
    {
        var expression = CronParser.Parse("* 22 * * * *");

        Assert.Equal(new DateTime(2018, 9, 30, 22, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 22, 59, 15)));
    }

    // --- minute + hour ---

    [Fact]
    public void GivenMinuteAndHour_WhenTimeExistsLaterInTheDay_ThenGetThatTime()
    {
        var expression = CronParser.Parse("20 18 * * * *");

        Assert.Equal(new DateTime(2018, 9, 29, 18, 20, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 15, 15, 15)));
    }

    [Fact]
    public void GivenMinuteAndHour_WhenTimePassed_ThenGetTimeInNextDay()
    {
        var expression = CronParser.Parse("20 18 * * * *");

        Assert.Equal(new DateTime(2018, 9, 30, 18, 20, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 29, 23, 15, 15)));
    }

    // --- day of month ---

    [Fact]
    public void GivenDayOfMonth_WhenDayIsLaterInTheMonth_ThenGetThatDay()
    {
        var expression = CronParser.Parse("* * 16 * * *");

        Assert.Equal(new DateTime(2018, 9, 16, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 15, 15, 0, 15)));
    }

    [Fact]
    public void GivenDayOfMonth_WhenDayIsEarlierInTheMonth_ThenGetThatDayNextMonth()
    {
        var expression = CronParser.Parse("* * 9 * * *");

        Assert.Equal(new DateTime(2018, 10, 9, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 15, 15, 0, 15)));
    }

    [Fact]
    public void GivenDayOfMonth_WhenDayIsToday_ThenGetNextMinuteOnThatDay()
    {
        var expression = CronParser.Parse("* * 15 * * *");

        Assert.Equal(new DateTime(2018, 9, 15, 15, 1, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 15, 15, 0, 15)));
    }

    [Fact]
    public void GivenDayOfMonth_WhenDayIsTodayAndLastMinute_ThenGetThatDayNextMonth()
    {
        var expression = CronParser.Parse("* * 15 * * *");

        Assert.Equal(new DateTime(2018, 10, 15, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 15, 23, 59, 15)));
    }

    // --- month ---

    [Fact]
    public void GivenMonth_WhenMonthIsLaterInTheYear_ThenGetFirstDayOfThatMonth()
    {
        var expression = CronParser.Parse("* * * 10 * *");

        Assert.Equal(new DateTime(2018, 10, 1, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 9, 15, 15, 0, 15)));
    }

    [Fact]
    public void GivenMonth_WhenMonthIsEarlierInTheYear_ThenGetFirstDayOfThatMonthNextYear()
    {
        var expression = CronParser.Parse("* * * 1 * *");

        Assert.Equal(new DateTime(2019, 1, 1, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 12, 30, 15, 0, 15)));
    }

    [Fact]
    public void GivenMonth_WhenNowIsInsideTargetMonth_ThenGetNextMinuteInThisMonth()
    {
        // Regression: the old code skipped the entire current month (2020-01-01 instead of 2019-01-15 10:23).
        var expression = CronParser.Parse("* * * 1 * *");

        Assert.Equal(new DateTime(2019, 1, 15, 10, 23, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 15, 10, 22, 7)));
    }

    [Fact]
    public void GivenMonth_WhenMonthIsPreviousYear_ThenGetFirstDayOfNextYear()
    {
        // Regression: the old code returned 2019-12-02 (12 h later) instead of 2020-01-01.
        var expression = CronParser.Parse("0 0 1 1 * *");

        Assert.Equal(new DateTime(2020, 1, 1, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2019, 12, 1, 12, 0, 0)));
    }

    [Fact]
    public void GivenUnorderedMonths_ThenGetClosestMatchRegardlessOfOrder()
    {
        // Regression: the old code picked December for "12,3" from January.
        var first = CronParser.Parse("0 0 1 12,3 * *");
        var second = CronParser.Parse("0 0 1 3,12 * *");
        var now = new DateTime(2019, 1, 15, 10, 22, 7);

        Assert.Equal(new DateTime(2019, 3, 1, 0, 0, 0), first.GetNextTimeToRun(now));
        Assert.Equal(first.GetNextTimeToRun(now), second.GetNextTimeToRun(now));
    }

    // --- day of week ---

    [Fact]
    public void GivenDayOfWeek_WhenNowIsSaturday_ThenGetMonday()
    {
        // Regression: the old code returned a past time on the same day.
        var expression = CronParser.Parse("* * * * 1");

        Assert.Equal(new DateTime(2019, 1, 21, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 19, 10, 22, 7)));
    }

    [Fact]
    public void GivenDayOfWeekSeven_WhenNowIsSaturday_ThenGetSunday()
    {
        // Regression: the old code parsed 7 but it could never match (.NET Sunday == 0).
        var expression = CronParser.Parse("0 0 * * 7");

        Assert.Equal(new DateTime(2019, 1, 20, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 19, 10, 22, 7)));
    }

    [Fact]
    public void GivenDayOfWeek_WhenNowIsTheTargetDay_ThenGetNextDayAtSameTime()
    {
        var expression = CronParser.Parse("30 9 * * 1");

        Assert.Equal(new DateTime(2019, 1, 28, 9, 30, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 21, 9, 30, 0)));
    }

    [Fact]
    public void GivenDayOfMonthAndDayOfWeek_ThenUseOrSemantics()
    {
        // Standard cron: 13th of the month OR Friday.
        var expression = CronParser.Parse("0 0 13 * 5");

        // 2019-01-10 is a Thursday; the next match is Friday 2019-01-11 (before the 13th).
        Assert.Equal(new DateTime(2019, 1, 11, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 10, 0, 0, 0)));

        // 2019-01-13 is a Sunday (the 13th); the next match is Friday 2019-01-18.
        Assert.Equal(new DateTime(2019, 1, 18, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2019, 1, 13, 12, 0, 0)));
    }

    // --- year ---

    [Fact]
    public void GivenYear_WhenNextYear_ThenGetFirstMinuteOfThatYear()
    {
        var expression = CronParser.Parse("* * * * * 2019");

        Assert.Equal(new DateTime(2019, 1, 1, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2018, 12, 30, 0, 0, 0)));
    }

    [Fact]
    public void GivenYear_WhenPreviousYear_ThenGetNull()
    {
        var expression = CronParser.Parse("* * * * * 2017");

        Assert.Null(expression.GetNextTimeToRun(new DateTime(2018, 12, 30, 0, 0, 0)));
    }

    [Fact]
    public void GivenYear_WhenYearIsNow_ThenGetNextMinuteInThisYear()
    {
        var expression = CronParser.Parse("* * * * * 2018");

        Assert.Equal(new DateTime(2018, 12, 30, 15, 23, 0), expression.GetNextTimeToRun(new DateTime(2018, 12, 30, 15, 22, 7)));
    }

    [Fact]
    public void GivenYearAndTimeOfDay_WhenYearIsNow_ThenGetNextMinuteMatch()
    {
        var expression = CronParser.Parse("23 15 * * * 2018");

        Assert.Equal(new DateTime(2018, 12, 30, 15, 23, 0), expression.GetNextTimeToRun(new DateTime(2018, 12, 30, 15, 22, 7)));
    }

    [Fact]
    public void GivenYearMonthDayAndTimeOfDay_WhenYearIsNow_ThenGetNextMinuteMatch()
    {
        var expression = CronParser.Parse("23 15 5 8 * 2018");

        Assert.Equal(new DateTime(2018, 8, 5, 15, 23, 0), expression.GetNextTimeToRun(new DateTime(2018, 6, 15, 15, 22, 7)));
    }

    [Fact]
    public void GivenLeapDay_ThenGetNextLeapYear()
    {
        var expression = CronParser.Parse("0 0 29 2 * *");

        Assert.Equal(new DateTime(2028, 2, 29, 0, 0, 0), expression.GetNextTimeToRun(new DateTime(2025, 3, 1, 0, 0, 0)));
    }

    // --- post-fire (regression: the old code oscillated between invalid times) ---

    [Fact]
    public void GivenFixedTimeOfDay_WhenNowIsTheFireTime_ThenGetSameTimeNextDay()
    {
        var expression = CronParser.Parse("44 14 * * * *");

        Assert.Equal(new DateTime(2019, 11, 7, 14, 44, 0), expression.GetNextTimeToRun(new DateTime(2019, 11, 6, 14, 44, 0)));
    }

    [Fact]
    public void GivenFixedTimeOfDay_WhenChainedFromFireTime_ThenAlwaysSameTimeNextDay()
    {
        var expression = CronParser.Parse("30 9 * * * *");
        var now = new DateTime(2019, 11, 6, 9, 30, 0);

        for (var i = 0; i < 5; i++)
        {
            var next = expression.GetNextTimeToRun(now);
            Assert.Equal(new DateTime(now.Year, now.Month, now.Day, 9, 30, 0).AddDays(1), next);
            now = next!.Value;
        }
    }

    // --- ShouldRunNow ---

    [Fact]
    public void GivenMonthConstraint_WhenNowIsInsideMonth_ThenShouldRunNow()
    {
        // Regression: the old code checked _hours.Contains(now.Month).
        var expression = CronParser.Parse("* * * 1 * *");

        Assert.True(expression.ShouldRunNow(new DateTime(2019, 1, 15, 10, 22, 7)));
    }

    [Fact]
    public void GivenDayOfWeekConstraint_WhenNowIsThatDay_ThenShouldRunNow()
    {
        var expression = CronParser.Parse("* * * * 1");

        Assert.True(expression.ShouldRunNow(new DateTime(2019, 1, 21, 10, 22, 7)));
        Assert.False(expression.ShouldRunNow(new DateTime(2019, 1, 22, 10, 22, 7)));
    }

    // --- DST ---

    [Fact]
    public void GivenDstSpringForward_WhenFireTimeDoesNotExist_ThenSkipToNextDay()
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var expression = CronParser.Parse("30 2 * * * *", timeZone);

        // 2026-03-08 02:30 does not exist in America/New_York (02:00 -> 03:00).
        Assert.Equal(new DateTime(2026, 3, 9, 2, 30, 0), expression.GetNextTimeToRun(new DateTime(2026, 3, 7, 23, 0, 0)));
    }

    [Fact]
    public void GivenDstFallBack_WhenFireTimeOccursTwice_ThenGetFirstOccurrence()
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var expression = CronParser.Parse("30 1 * * * *", timeZone);

        Assert.Equal(new DateTime(2026, 11, 1, 1, 30, 0), expression.GetNextTimeToRun(new DateTime(2026, 11, 1, 0, 0, 0)));
    }

    [Fact]
    public void GivenDstFallBack_WhenNowIsTheRepeatedTime_ThenGetNextDay()
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var expression = CronParser.Parse("30 1 * * * *", timeZone);

        // Exactly one fire per wall-clock time: from 01:30 the next match is the next day.
        Assert.Equal(new DateTime(2026, 11, 2, 1, 30, 0), expression.GetNextTimeToRun(new DateTime(2026, 11, 1, 1, 30, 0)));
    }

    // --- misc ---

    [Fact]
    public void GivenExpression_ThenToCronStringRoundTrips()
    {
        var original = CronParser.Parse("30 9 * * 1-5");
        var roundTripped = CronParser.Parse(original.ToCronString());

        Assert.Equal(original.Minutes, roundTripped.Minutes);
        Assert.Equal(original.Hours, roundTripped.Hours);
        Assert.Equal(original.DayOfMonth, roundTripped.DayOfMonth);
        Assert.Equal(original.Month, roundTripped.Month);
        Assert.Equal(original.DayOfWeek, roundTripped.DayOfWeek);
        Assert.Equal(original.Year, roundTripped.Year);
    }

    [Fact]
    public void GivenOutOfRangeValue_ThenConstructorThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CronExpression([60], [], [], [], [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CronExpression([], [], [], [], [7], []));
    }
}
