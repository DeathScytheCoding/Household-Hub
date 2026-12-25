using Xunit;

public sealed class RecurrenceChecks
{
    [Fact]
    public void MonthlyThirtyFirstClampsWithoutDrifting()
    {
        var rule = new RecurrenceRule("monthly", 1, new DateOnly(2025, 1, 31), null, "UTC", null);
        Assert.Equal(new DateOnly(2025, 2, 28), Recurrence.DateAt(rule, 1));
        Assert.Equal(new DateOnly(2025, 3, 31), Recurrence.DateAt(rule, 2));
    }

    [Fact]
    public void LeapDayYearlyClampsWithoutDrifting()
    {
        var rule = new RecurrenceRule("yearly", 1, new DateOnly(2024, 2, 29), null, "UTC", null);
        Assert.Equal(new DateOnly(2025, 2, 28), Recurrence.DateAt(rule, 1));
        Assert.Equal(new DateOnly(2028, 2, 29), Recurrence.DateAt(rule, 4));
    }

    [Fact]
    public void WeeklyCadenceDoesNotDependOnCompletionDate()
    {
        var rule = new RecurrenceRule("weekly", 1, new DateOnly(2026, 11, 30), new TimeOnly(9, 0), "America/Indiana/Indianapolis", null);
        Assert.Equal(new DateOnly(2026, 12, 7), Recurrence.DateAt(rule, 1));
    }

    [Fact]
    public void DaylightSavingGapMovesToFirstValidTime()
    {
        var rule = new RecurrenceRule("yearly", 1, new DateOnly(2026, 3, 8), new TimeOnly(2, 30), "America/Indiana/Indianapolis", null);
        var occurrence = Recurrence.At(rule, 0, TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Equal(new DateOnly(2026, 3, 8), occurrence.Date);
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 0, 0, TimeSpan.Zero), occurrence.DueAt);
    }

    [Fact]
    public void DaylightSavingOverlapSelectsEarlierInstant()
    {
        var rule = new RecurrenceRule("yearly", 1, new DateOnly(2026, 11, 1), new TimeOnly(1, 30), "America/Indiana/Indianapolis", null);
        var occurrence = Recurrence.At(rule, 0, TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero), occurrence.DueAt);
    }

    [Fact]
    public void ValidationRequiresAnAnchorAndBoundedInterval()
    {
        Assert.NotEmpty(Recurrence.Validate("weekly", 1, null, null, null));
        Assert.NotEmpty(Recurrence.Validate("custom-days", 1000, new DateOnly(2026, 1, 1), null, null));
        Assert.Empty(Recurrence.Validate("custom-days", 3, new DateOnly(2026, 1, 1), null, new DateOnly(2026, 1, 10)));
    }

    [Fact]
    public void CustomMonthlyIntervalUsesOriginalAnchorDay()
    {
        var rule = new RecurrenceRule("custom-months", 2, new DateOnly(2025, 1, 31), null, "UTC", null);
        Assert.Equal(new DateOnly(2025, 3, 31), Recurrence.DateAt(rule, 1));
        Assert.Equal(new DateOnly(2025, 5, 31), Recurrence.DateAt(rule, 2));
    }

    [Fact]
    public void CustomDayWeekAndYearIntervalsUseCalendarAnchors()
    {
        var anchor = new DateOnly(2024, 2, 29);
        Assert.Equal(new DateOnly(2024, 3, 2), Recurrence.DateAt(new("custom-days", 2, anchor, null, "UTC", null), 1));
        Assert.Equal(new DateOnly(2024, 3, 14), Recurrence.DateAt(new("custom-weeks", 2, anchor, null, "UTC", null), 1));
        var years = new RecurrenceRule("custom-years", 2, anchor, null, "UTC", null);
        Assert.Equal(new DateOnly(2026, 2, 28), Recurrence.DateAt(years, 1));
        Assert.Equal(new DateOnly(2028, 2, 29), Recurrence.DateAt(years, 2));
    }

    [Fact]
    public void EndDateBeforeAnchorIsRejected()
    {
        Assert.NotEmpty(Recurrence.Validate("daily", 1, new DateOnly(2026, 5, 2), null, new DateOnly(2026, 5, 1)));
    }

    [Fact]
    public void DateOnlyOccurrenceResolvesToLocalMidnight()
    {
        var rule = new RecurrenceRule("daily", 1, new DateOnly(2026, 6, 10), null, "America/Indiana/Indianapolis", null);
        var item = Recurrence.At(rule, 0, TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Null(item.Time);
        Assert.Equal(new DateTimeOffset(2026, 6, 10, 4, 0, 0, TimeSpan.Zero), item.DueAt);
    }
}
