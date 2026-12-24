using Xunit;

public sealed class ReminderTimingChecks
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void TimedItemsCountBackFromTheirTime()
    {
        var date = new DateOnly(2026, 6, 2); var time = new TimeOnly(10, 0);
        Assert.Equal(Utc(6, 2, 14), ReminderTiming.At(date, time, new TimeOnly(7, 0), 0, Zone));
        Assert.Equal(Utc(6, 2, 13, 45), ReminderTiming.At(date, time, null, 15, Zone));
        Assert.Equal(Utc(6, 2, 13), ReminderTiming.At(date, time, null, 60, Zone));
        Assert.Equal(Utc(6, 1, 14), ReminderTiming.At(date, time, null, 1440, Zone));
        Assert.Equal(Utc(5, 26, 14), ReminderTiming.At(date, time, null, 10080, Zone));
    }

    [Fact]
    public void ItemsWithoutATimeUseTheReminderTime()
    {
        var date = new DateOnly(2026, 6, 2);
        Assert.Equal(Utc(6, 2, 13), ReminderTiming.At(date, null, null, 0, Zone));
        Assert.Equal(Utc(6, 2, 11, 30), ReminderTiming.At(date, null, new TimeOnly(7, 30), 60, Zone));
        Assert.Equal(Utc(6, 1, 11, 30), ReminderTiming.At(date, null, new TimeOnly(7, 30), 1440, Zone));
    }

    [Fact]
    public void ClockChangesKeepTheLocalTimeForDaysAndTheRealTimeForMinutes()
    {
        // Clocks go forward at 2 AM on March 8, 2026 and back at 2 AM on November 1, 2026.
        Assert.Equal(Utc(3, 7, 15), ReminderTiming.At(new(2026, 3, 8), new TimeOnly(10, 0), null, 1440, Zone));
        Assert.Equal(Utc(3, 8, 6, 45), ReminderTiming.At(new(2026, 3, 8), new TimeOnly(3, 0), null, 15, Zone));
        Assert.Equal(Utc(3, 8, 7), ReminderTiming.At(new(2026, 3, 8), null, new TimeOnly(2, 30), 0, Zone));
        Assert.Equal(Utc(11, 1, 5, 30), ReminderTiming.At(new(2026, 11, 1), null, new TimeOnly(1, 30), 0, Zone));
    }

    [Theory]
    [InlineData(21, 59, false)]
    [InlineData(22, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    public void OvernightQuietHoursEndAtTheirEndTime(int hour, int minute, bool quiet) =>
        Assert.Equal(quiet, ReminderTiming.IsQuiet(new DateTimeOffset(2026, 6, 1, hour, minute, 0, TimeSpan.Zero), new(22, 0), new(7, 0), TimeZoneInfo.Utc));

    [Fact]
    public void DaytimeQuietHoursUseTheHouseholdTimeZone()
    {
        Assert.True(ReminderTiming.IsQuiet(Utc(6, 1, 17), new(12, 0), new(14, 0), Zone));
        Assert.False(ReminderTiming.IsQuiet(Utc(6, 1, 12), new(12, 0), new(14, 0), Zone));
        Assert.False(ReminderTiming.IsQuiet(Utc(6, 1, 17), null, null, Zone));
    }

    [Fact]
    public void OnlyOfferedReminderChoicesAreAccepted()
    {
        Assert.All(new[] { "", "0", "15", "60", "1440", "10080" }, value => Assert.True(ReminderTiming.TryOffset(value, out _)));
        Assert.All(new[] { "-1", "7", "none", "1e3", " 15" }, value => Assert.False(ReminderTiming.TryOffset(value, out _)));
        Assert.All(new[] { "24:00", "9:00", "noon" }, value => Assert.False(ReminderTiming.TryTime(value, out _)));
    }
}
