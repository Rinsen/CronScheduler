using Xunit;

namespace Rinsen.CronScheduler.Tests;

public class CronParserTests
{
    [Fact]
    public void WhenOnlyAsterisks_GetEmptyFields()
    {
        var expression = CronParser.Parse("* * * * * *");

        Assert.Empty(expression.Minutes);
        Assert.Empty(expression.Hours);
        Assert.Empty(expression.DayOfMonth);
        Assert.Empty(expression.Month);
        Assert.Empty(expression.DayOfWeek);
        Assert.Empty(expression.Year);
    }

    [Fact]
    public void WhenAllValuesSet_GetCorrespondingFieldsSet()
    {
        var expression = CronParser.Parse("5 12 1 2 0 2018");

        Assert.Equal([5], expression.Minutes);
        Assert.Equal([12], expression.Hours);
        Assert.Equal([1], expression.DayOfMonth);
        Assert.Equal([2], expression.Month);
        Assert.Equal([0], expression.DayOfWeek);
        Assert.Equal([2018], expression.Year);
    }

    [Fact]
    public void WhenNoYearIsSet_GetEmptyYear()
    {
        var expression = CronParser.Parse("5 12 1 2 0");

        Assert.Empty(expression.Year);
    }

    [Fact]
    public void WhenRangeIsSet_GetAllValuesInRange()
    {
        var expression = CronParser.Parse("5-8 * * * * *");

        Assert.Equal([5, 6, 7, 8], expression.Minutes);
    }

    [Fact]
    public void WhenListIsSet_GetThoseValues()
    {
        var expression = CronParser.Parse("5,8 * * * * *");

        Assert.Equal([5, 8], expression.Minutes);
    }

    [Theory]
    [InlineData("*/2", new[] { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32, 34, 36, 38, 40, 42, 44, 46, 48, 50, 52, 54, 56, 58 })]
    [InlineData("*/3", new[] { 0, 3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45, 48, 51, 54, 57 })]
    [InlineData("*/10", new[] { 0, 10, 20, 30, 40, 50 })]
    [InlineData("*/30", new[] { 0, 30 })]
    public void WhenStepIsSet_GetSteppedValues(string minutes, int[] expected)
    {
        var expression = CronParser.Parse($"{minutes} * * * * *");

        Assert.Equal(expected, expression.Minutes);
    }

    [Fact]
    public void WhenStepIsOne_GetAllValues()
    {
        var expression = CronParser.Parse("*/1 * * * * *");

        Assert.Equal(Enumerable.Range(0, 60).ToArray(), expression.Minutes);
    }

    [Fact]
    public void WhenRangeWithStepIsSet_GetSteppedRange()
    {
        var expression = CronParser.Parse("5-20/5 * * * * *");

        Assert.Equal([5, 10, 15, 20], expression.Minutes);
    }

    [Fact]
    public void WhenMixedListIsSet_GetSortedUnion()
    {
        var expression = CronParser.Parse("5,8-10,*/30 * * * * *");

        Assert.Equal([0, 5, 8, 9, 10, 30], expression.Minutes);
    }

    [Fact]
    public void WhenDayOfWeekIsSeven_GetNormalizedToZero()
    {
        var expression = CronParser.Parse("0 0 * * 7");

        Assert.Equal([0], expression.DayOfWeek);
    }

    [Fact]
    public void WhenDayOfWeekRangeEndsAtSeven_GetZeroAndSix()
    {
        var expression = CronParser.Parse("0 0 * * 6-7");

        Assert.Equal([0, 6], expression.DayOfWeek);
    }

    [Fact]
    public void WhenValuesAreUnordered_GetSorted()
    {
        var expression = CronParser.Parse("0 0 1 12,3 * *");

        Assert.Equal([3, 12], expression.Month);
    }

    [Fact]
    public void WhenValuesAreDuplicated_GetDistinctValues()
    {
        var expression = CronParser.Parse("5,5 * * * * *");

        Assert.Equal([5], expression.Minutes);
    }

    [Fact]
    public void WhenExpressionHasTabsAndExtraWhitespace_Parse()
    {
        var expression = CronParser.Parse("  30\t9 * * *  ");

        Assert.Equal([30], expression.Minutes);
        Assert.Equal([9], expression.Hours);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WhenExpressionIsEmpty_ThrowArgumentException(string? expression)
    {
        // expression! — passing null is the point of this test.
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression!));
    }

    [Fact]
    public void WhenExpressionHasFourParts_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse("* * * *"));
    }

    [Fact]
    public void WhenExpressionHasSevenParts_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse("* * * * * * *"));
    }

    [Theory]
    [InlineData("99 * * * * *")]
    [InlineData("* 24 * * * *")]
    [InlineData("* * 0 * * *")]
    [InlineData("* * 32 * * *")]
    [InlineData("* * * 0 * *")]
    [InlineData("* * * 13 * *")]
    [InlineData("* * * * 8")]
    [InlineData("* * * * * 0")]
    [InlineData("* * * * * 10000")]
    public void WhenValueOutOfRange_ThrowArgumentOutOfRangeException(string expression)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CronParser.Parse(expression));
    }

    [Theory]
    [InlineData("8-5 * * * * *")]
    [InlineData("* 23-1 * * * *")]
    public void WhenRangeIsReversed_ThrowArgumentException(string expression)
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression));
    }

    [Theory]
    [InlineData("*/0 * * * * *")]
    [InlineData("*/-5 * * * * *")]
    public void WhenStepIsNotPositive_ThrowArgumentException(string expression)
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression));
    }

    [Fact]
    public void WhenStepIsAppliedToSingleValue_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse("5/10 * * * * *"));
    }

    [Theory]
    [InlineData("a * * * * *")]
    [InlineData("1,,2 * * * * *")]
    [InlineData("1- * * * * *")]
    [InlineData("-5 * * * * *")]
    public void WhenPartIsMalformed_ThrowArgumentException(string expression)
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression));
    }

    [Theory]
    [InlineData("? * * * * *")]
    [InlineData("* * * * L *")]
    [InlineData("* * * * W *")]
    [InlineData("* * * * # *")]
    public void WhenUnsupportedCharacterPresent_ThrowArgumentException(string expression)
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression));
    }

    [Fact]
    public void WhenExpressionIsValid_ParseIsDeterministic()
    {
        var first = CronParser.Parse("30 9 * * 1-5");
        var second = CronParser.Parse("30 9 * * 1-5");

        Assert.Equal(first.ToCronString(), second.ToCronString());
    }

    // --- Symbolic month and day names ---

    [Fact]
    public void WhenMonthNameIsSet_GetCorrespondingMonth()
    {
        var expression = CronParser.Parse("0 9 * JAN *");

        Assert.Equal([1], expression.Month);
    }

    [Fact]
    public void WhenMonthRangeIsSet_GetAllMonthsInRange()
    {
        var expression = CronParser.Parse("0 9 * JAN-MAR *");

        Assert.Equal([1, 2, 3], expression.Month);
    }

    [Fact]
    public void WhenMonthRangeWithStepIsSet_GetSteppedMonths()
    {
        var expression = CronParser.Parse("0 9 * JAN-MAR/2 *");

        Assert.Equal([1, 3], expression.Month);
    }

    [Fact]
    public void WhenMonthListIsSet_GetThoseMonths()
    {
        var expression = CronParser.Parse("0 9 * JAN,JUL *");

        Assert.Equal([1, 7], expression.Month);
    }

    [Fact]
    public void WhenDayNameIsSet_GetCorrespondingDay()
    {
        var expression = CronParser.Parse("0 9 * * MON");

        Assert.Equal([1], expression.DayOfWeek);
    }

    [Fact]
    public void WhenDayRangeIsSet_GetAllDaysInRange()
    {
        var expression = CronParser.Parse("0 9 * * MON-FRI");

        Assert.Equal([1, 2, 3, 4, 5], expression.DayOfWeek);
    }

    [Fact]
    public void WhenDayRangeWithStepIsSet_GetSteppedDays()
    {
        var expression = CronParser.Parse("0 9 * * MON-FRI/2");

        Assert.Equal([1, 3, 5], expression.DayOfWeek);
    }

    [Fact]
    public void WhenSundayNameIsSet_GetZero()
    {
        var expression = CronParser.Parse("0 9 * * SUN");

        Assert.Equal([0], expression.DayOfWeek);
    }

    [Fact]
    public void WhenMonthNameContainsLetterL_Parse()
    {
        // Regression: JUL contains 'L', which a blanket character check used to reject.
        var expression = CronParser.Parse("0 9 * JUL *");

        Assert.Equal([7], expression.Month);
    }

    [Fact]
    public void WhenDayNameContainsLetterW_Parse()
    {
        // Regression: WED contains 'W', which a blanket character check used to reject.
        var expression = CronParser.Parse("0 9 * * WED");

        Assert.Equal([3], expression.DayOfWeek);
    }

    [Fact]
    public void WhenMonthNameIsLowercase_ParseCaseInsensitive()
    {
        var expression = CronParser.Parse("0 9 * jan *");

        Assert.Equal([1], expression.Month);
    }

    [Fact]
    public void WhenDayNameIsLowercase_ParseCaseInsensitive()
    {
        var expression = CronParser.Parse("0 9 * * mon");

        Assert.Equal([1], expression.DayOfWeek);
    }

    [Fact]
    public void WhenNameMatchesNumericValue_GetSameResult()
    {
        var byName = CronParser.Parse("0 9 * JAN *");
        var byNumber = CronParser.Parse("0 9 * 1 *");

        Assert.Equal(byNumber.ToCronString(), byName.ToCronString());
    }

    // --- Named shortcuts ---

    [Fact]
    public void WhenMidnightShortcut_ParseAsMidnight()
    {
        var expression = CronParser.Parse("@midnight");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
        Assert.Empty(expression.DayOfMonth);
        Assert.Empty(expression.Month);
        Assert.Empty(expression.DayOfWeek);
        Assert.Empty(expression.Year);
    }

    [Fact]
    public void WhenHourlyShortcut_ParseAsHourly()
    {
        var expression = CronParser.Parse("@hourly");

        Assert.Equal([0], expression.Minutes);
        Assert.Empty(expression.Hours);
        Assert.Empty(expression.DayOfMonth);
        Assert.Empty(expression.Month);
        Assert.Empty(expression.DayOfWeek);
    }

    [Fact]
    public void WhenDailyShortcut_ParseAsMidnight()
    {
        var expression = CronParser.Parse("@daily");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
    }

    [Fact]
    public void WhenWeeklyShortcut_ParseAsSundayMidnight()
    {
        var expression = CronParser.Parse("@weekly");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
        Assert.Equal([0], expression.DayOfWeek);
    }

    [Fact]
    public void WhenMonthlyShortcut_ParseAsFirstOfMonthMidnight()
    {
        var expression = CronParser.Parse("@monthly");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
        Assert.Equal([1], expression.DayOfMonth);
    }

    [Fact]
    public void WhenYearlyShortcut_ParseAsNewYearsMidnight()
    {
        var expression = CronParser.Parse("@yearly");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
        Assert.Equal([1], expression.DayOfMonth);
        Assert.Equal([1], expression.Month);
    }

    [Fact]
    public void WhenAnnuallyShortcut_ParseSameAsYearly()
    {
        var yearly = CronParser.Parse("@yearly");
        var annually = CronParser.Parse("@annually");

        Assert.Equal(yearly.ToCronString(), annually.ToCronString());
    }

    [Fact]
    public void WhenShortcutIsUppercase_ParseCaseInsensitive()
    {
        var expression = CronParser.Parse("@DAILY");

        Assert.Equal([0], expression.Minutes);
        Assert.Equal([0], expression.Hours);
    }

    [Fact]
    public void WhenShortcutEqualsExplicitExpression_GetSameResult()
    {
        var shortcut = CronParser.Parse("@daily");
        var explicitExpression = CronParser.Parse("0 0 * * *");

        Assert.Equal(explicitExpression.ToCronString(), shortcut.ToCronString());
    }

    [Theory]
    [InlineData("JAN * * * * *")]     // name in the minute field
    [InlineData("0 9 * JAN-X *")]     // unknown name in a month range
    [InlineData("0 9 * * MON-XX")]    // unknown name in a day range
    [InlineData("0 9 * * FOO")]       // unknown day name
    [InlineData("@")]                 // empty shortcut
    [InlineData("@foo")]              // unknown shortcut
    public void WhenNameOrShortcutIsInvalid_ThrowArgumentException(string expression)
    {
        Assert.Throws<ArgumentException>(() => CronParser.Parse(expression));
    }
}
