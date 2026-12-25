public static class CalendarScheduleChecks
{
    private static readonly TimeZoneInfo Home = TimeZoneInfo.FindSystemTimeZoneById("America/Indiana/Indianapolis");

    public static void Run()
    {
        var allDay = Item("2026-12-30", null, "2027-01-02", null);
        Require(Dates(allDay, "2027-01-01", "2027-01-31") == "2026-12-30", "a trip that began last month still shows this month");
        Require(Dates(allDay, "2027-01-03", "2027-01-31") == "", "an all-day event ends on its last day");
        Require(CalendarSchedule.First(allDay, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")).FirstDay == Day("2026-12-30"), "all-day dates do not move between time zones");

        var monthly = Item("2026-01-31", "09:00", "2026-01-31", "10:00", "monthly");
        Require(Dates(monthly, "2026-02-01", "2026-04-30") == "2026-02-28 2026-03-31 2026-04-30", "monthly dates clamp to short months without drifting");
        Require(Dates(Item("2024-02-29", null, "2024-02-29", null, "yearly"), "2025-01-01", "2028-12-31") == "2025-02-28 2026-02-28 2027-02-28 2028-02-29", "a leap-day birthday shows every year");
        Require(Dates(Item("2026-01-01", "09:00", "2026-01-01", null, "custom-weeks", 2, "2026-01-29"), "2026-01-10", "2026-12-31") == "2026-01-15 2026-01-29", "an interval counts from the first date and stops after the end date");
        Require(Dates(Item("2000-01-01", null, "2000-01-01", null, "daily"), "2199-12-30", "2199-12-31") == "2199-12-30 2199-12-31", "a distant month of an old daily event is found");
        Require(Dates(Item("2026-12-01", "09:00", "2026-12-01", null, "weekly") with { SkippedDates = [Day("2026-12-08")] }, "2026-12-01", "2026-12-15") == "2026-12-01 2026-12-15", "a removed date is left out");
        Require(Dates(Item("2026-12-20", null, "2026-12-24", null, "custom-weeks", 2), "2027-01-05", "2027-01-05") == "2027-01-03", "a later repeat that began before the first day shown is found");

        foreach (var (date, offset) in new[] { ("2026-03-07", -5), ("2026-03-08", -4), ("2026-11-01", -5) })
        {
            var start = CalendarSchedule.On(Item("2026-01-01", "09:00", "2026-01-01", "10:00", "daily"), Day(date), TimeZoneInfo.Utc)!.Start!.Value;
            Require(start.Hour == 9 - offset, $"a repeating event keeps its local time across the clock change on {date}");
        }
        var gap = CalendarSchedule.On(Item("2026-01-01", "02:30", "2026-01-01", "02:45", "daily"), Day("2026-03-08"), Home)!;
        Require(gap.Start!.Value.TimeOfDay == TimeSpan.FromHours(3) && gap.End is null, "a skipped local time moves to the next valid time");
        var party = CalendarSchedule.First(Item("2026-12-31", "21:00", "2027-01-01", "00:00"), Home);
        Require(party.LastDay == Day("2026-12-31"), "an event ending at midnight does not fill the next day");
        var moved = Item("2026-12-31", "22:00", "2026-12-31", "23:00");
        Require(CalendarSchedule.Between(moved, Day("2027-01-01"), Day("2027-01-01"), TimeZoneInfo.Utc).Single().FirstDay == Day("2027-01-01"), "a timed event shows on its day in the household time zone");

        Require(CalendarSchedule.IsScheduled(monthly, Day("2026-02-28")) && !CalendarSchedule.IsScheduled(monthly, Day("2026-02-27")), "only scheduled dates can be removed");
        Require(Problem("2026-12-24", "10:00", "2026-12-24", "09:00").Contains("after it starts"), "an event cannot end before it starts");
        Require(Problem("2026-12-24", "22:00", "2026-12-25", "06:00", "daily") == "", "a nightly event may run past midnight");
        Require(Problem("2026-12-24", "10:00", "2026-12-25", "11:00", "daily").Contains("repeats before it ends"), "a timed event cannot run into its next repeat");
        Require(Problem("2026-12-24", "10:00", "2026-12-25", "10:00", "daily") == "", "a repeat may start when the last one ends");
        Require(Problem("2026-12-24", null, "2026-12-25", null, "daily").Contains("repeats before it ends"), "an event cannot overlap its own repeats");
        Require(Problem("2026-03-08", "02:30", "2026-03-08", null).Contains("does not exist"), "a start time skipped by the clock change is refused");
        Require(Problem("2026-12-24", null, "2026-12-24", null, "hourly") != "", "an unknown schedule is refused");
        Console.WriteLine("PASS: calendar dates, repeats, clock changes, and event checks.");
    }

    private static CalendarEvent Item(string start, string? startTime, string end, string? endTime, string frequency = "none", int interval = 1, string? until = null) =>
        new(Guid.NewGuid(), null, "Event", "", "", true, Day(start), Time(startTime), Day(end), Time(endTime), Home.Id, frequency, interval, until is null ? null : Day(until), 1, default, null, []);

    private static string Problem(string start, string? startTime, string end, string? endTime, string frequency = "none")
    {
        var item = Item(start, startTime, end, endTime, frequency);
        return CalendarSchedule.Validate(item.StartDate, item.StartTime, item.EndDate, item.EndTime, item.Rule, Home);
    }

    private static string Dates(CalendarEvent item, string from, string to) => string.Join(' ', CalendarSchedule.Between(item, Day(from), Day(to), Home).Select(o => o.Date.ToString("yyyy-MM-dd")));
    private static DateOnly Day(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd");
    private static TimeOnly? Time(string? value) => value is null ? null : TimeOnly.ParseExact(value, "HH:mm");

    private static void Require(bool condition, string check)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Calendar check failed: {check}.");
        }
    }
}
