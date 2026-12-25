public static class RoutineChecks
{
    public static void Run()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Indiana/Indianapolis");
        RecurrenceRule Rule(string frequency, int interval, DateOnly anchor, int hour = 4, int minute = 0) => new(frequency, interval, anchor, new TimeOnly(hour, minute), zone.Id, null);
        DateTimeOffset Next(RecurrenceRule rule, string instant) => Recurrence.NextAfter(rule, DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture), zone).DueAt;
        static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        var daily = Rule("daily", 1, new(2026, 12, 24));
        Require(Next(daily, "2026-12-24T08:59:00Z") == Utc("2026-12-24T09:00:00Z"), "a reset later on the first day is not skipped");
        Require(Next(daily, "2026-12-24T09:00:00Z") == Utc("2026-12-25T09:00:00Z"), "the reset that just ran is not repeated");
        Require(Next(daily, "2027-01-10T20:00:00Z") == Utc("2027-01-11T09:00:00Z"), "missed resets are skipped to the next one");
        Require(Next(Rule("weekly", 1, new(2026, 12, 27)), "2026-12-24T12:00:00Z") == Utc("2026-12-27T09:00:00Z"), "a schedule that has not started waits for its first date");
        Require(Next(Rule("custom-days", 3, new(2026, 12, 1)), "2026-12-24T12:00:00Z") == Utc("2026-12-25T09:00:00Z"), "a custom schedule keeps counting from its first date");
        Require(Next(Rule("custom-months", 1, new(2026, 1, 31)), "2026-02-01T12:00:00Z") == Utc("2026-02-28T09:00:00Z"), "a month without the day uses its last day");
        Require(Next(Rule("daily", 1, new(2026, 3, 1), 2, 30), "2026-03-08T00:00:00Z") == Utc("2026-03-08T07:00:00Z"), "a reset in the skipped hour runs when the clock moves forward");
        Require(Next(Rule("daily", 1, new(2026, 10, 1), 1, 30), "2026-11-01T05:30:00Z") == Utc("2026-11-02T06:30:00Z"), "a reset in the repeated hour runs once");

        Require(RoutinePages.DescribeReset(Rule("custom-weeks", 2, new(2026, 12, 27))) == "Resets every 2 weeks on Sunday at 4:00 AM.", "a custom schedule is described");
        Require(RoutinePages.DescribeReset(Rule("custom-days", 1, new(2026, 12, 27))) == "Resets every day at 4:00 AM.", "an interval of one is described in the singular");
        Console.WriteLine("PASS: routine reset schedule checks.");
    }

    private static void Require(bool condition, string check)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Routine check failed: {check}.");
        }
    }
}
