// Checks when a task counts as late.
public sealed class TaskDueChecks
{
    private const string Zone = "America/Indiana/Indianapolis";

    private static TaskOccurrenceSummary Occurrence(TimeOnly? time, DateTimeOffset dueAt) =>
        new(Guid.NewGuid(), 0, new(2026, 12, 26), time, Zone, dueAt, "pending", null, null, null);

    [Fact]
    public void ATaskWithoutATimeHasItsWholeDay()
    {
        var midnight = new DateTimeOffset(2026, 12, 26, 5, 0, 0, TimeSpan.Zero);
        Assert.Equal(midnight.AddDays(1), Occurrence(null, midnight).LateAfter);
    }

    [Fact]
    public void ATaskWithATimeIsLateFromThatTime()
    {
        var nine = new DateTimeOffset(2026, 12, 26, 14, 0, 0, TimeSpan.Zero);
        Assert.Equal(nine, Occurrence(new(9, 0), nine).LateAfter);
    }
}
