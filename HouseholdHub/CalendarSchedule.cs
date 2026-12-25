/// <summary>An event as entered: wall-clock dates and times in <see cref="TimeZoneId"/>. An all-day event has no start time.</summary>
public sealed record CalendarEvent(Guid Id, Guid? OwnerId, string Title, string Location, string Notes, bool IsShared, DateOnly StartDate, TimeOnly? StartTime, DateOnly EndDate, TimeOnly? EndTime,
    string TimeZoneId, string Frequency, int Interval, DateOnly? UntilDate, int Version, DateTimeOffset UpdatedAt, string? UpdatedBy, IReadOnlyCollection<DateOnly> SkippedDates, int? ReminderOffset = null, TimeOnly? ReminderTime = null)
{
    public bool AllDay => StartTime is null;
    public bool Repeats => Frequency != "none";
    public RecurrenceRule? Rule => Repeats ? new(Frequency, Interval, StartDate, StartTime, TimeZoneId, UntilDate) : null;
}

/// <summary>
/// One date of an event. <paramref name="Date"/> is the date in the event's own schedule and identifies the occurrence.
/// The days and times are in the household's time zone. An all-day occurrence has no times.
/// </summary>
public sealed record EventOccurrence(CalendarEvent Event, DateOnly Date, DateOnly FirstDay, DateOnly LastDay, DateTime? Start, DateTime? End);

public static class CalendarSchedule
{
    public const int MaxDays = 366;

    /// <summary>Returns a message for the member, or an empty string when the dates are usable.</summary>
    public static string Validate(DateOnly start, TimeOnly? startTime, DateOnly end, TimeOnly? endTime, RecurrenceRule? rule, TimeZoneInfo zone)
    {
        if (start.Year is < 2000 or > 2199 || end.Year is < 2000 or > 2199)
        {
            return "Choose dates from 2000 to 2199.";
        }

        if (end < start)
        {
            return "The end date must be on or after the start date.";
        }

        if (end.DayNumber - start.DayNumber > MaxDays)
        {
            return "An event can last up to a year.";
        }

        if (startTime is { } from)
        {
            if (zone.IsInvalidTime(start.ToDateTime(from)))
            {
                return "That start time does not exist because the clocks change that day. Choose another time.";
            }

            if (endTime is null && end != start)
            {
                return "Enter an end time, or clear the end date.";
            }

            if (endTime is { } to && end.ToDateTime(to) <= start.ToDateTime(from))
            {
                return "The event must end after it starts. If it runs past midnight, enter the end date too.";
            }
        }
        if (rule is null)
        {
            return "";
        }

        if (Recurrence.Validate(rule.Frequency, rule.Interval, rule.AnchorDate, rule.AnchorTime, rule.UntilDate) is { Length: > 0 } problem)
        {
            return problem;
        }

        var next = Recurrence.DateAt(rule, 1);
        return next < end || (next == end && (startTime is null || endTime > startTime)) ? "The event repeats before it ends. Shorten it or repeat it less often." : "";
    }

    /// <summary>Occurrences that touch the days from <paramref name="from"/> to <paramref name="to"/>, in schedule order.</summary>
    public static IEnumerable<EventOccurrence> Between(CalendarEvent item, DateOnly from, DateOnly to, TimeZoneInfo display) =>
        // Showing an event in another time zone can move it by a day.
        From(item, from, display).TakeWhile(o => o.Date <= to.AddDays(1)).Where(o => o.FirstDay <= to);

    /// <summary>Occurrences that end on or after <paramref name="from"/>. A repeating event without an end date never runs out.</summary>
    public static IEnumerable<EventOccurrence> From(CalendarEvent item, DateOnly from, TimeZoneInfo display)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId);
        if (item.Rule is not { } rule)
        {
            var only = At(item, item.StartDate, zone, display);
            if (only.LastDay >= from)
            {
                yield return only;
            }

            yield break;
        }
        for (var index = Recurrence.IndexOnOrAfter(rule, from.AddDays(item.StartDate.DayNumber - item.EndDate.DayNumber - 1)); ; index++)
        {
            var date = Recurrence.DateAt(rule, index);
            if (date > rule.UntilDate)
            {
                yield break;
            }

            if (item.SkippedDates.Contains(date))
            {
                continue;
            }

            var occurrence = At(item, date, zone, display);
            if (occurrence.LastDay >= from)
            {
                yield return occurrence;
            }
        }
    }

    /// <summary>The occurrence on this date of the event's own schedule, or null if there is none.</summary>
    public static EventOccurrence? On(CalendarEvent item, DateOnly date, TimeZoneInfo display) =>
        IsScheduled(item, date) && !item.SkippedDates.Contains(date) ? At(item, date, TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId), display) : null;

    /// <summary>Whether the schedule includes this date, even if the date was removed.</summary>
    public static bool IsScheduled(CalendarEvent item, DateOnly date) =>
        item.Rule is not { } rule ? date == item.StartDate : date >= item.StartDate && date.Year <= 2300 && !(date > rule.UntilDate) && Recurrence.DateAt(rule, Recurrence.IndexOnOrAfter(rule, date)) == date;

    public static EventOccurrence First(CalendarEvent item, TimeZoneInfo display) => At(item, item.StartDate, TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId), display);

    private static EventOccurrence At(CalendarEvent item, DateOnly date, TimeZoneInfo zone, TimeZoneInfo display)
    {
        var endDate = date.AddDays(item.EndDate.DayNumber - item.StartDate.DayNumber);
        if (item.StartTime is not { } startTime)
        {
            return new(item, date, date, endDate, null, null);
        }

        var startsAt = Recurrence.InstantAt(date, startTime, zone);
        var start = TimeZoneInfo.ConvertTime(startsAt, display).DateTime;
        if (item.EndTime is not { } endTime)
        {
            return new(item, date, DateOnly.FromDateTime(start), DateOnly.FromDateTime(start), start, null);
        }

        var endsAt = Recurrence.InstantAt(endDate, endTime, zone);
        // A clock change can swallow a short event.
        if (endsAt <= startsAt)
        {
            return new(item, date, DateOnly.FromDateTime(start), DateOnly.FromDateTime(start), start, null);
        }

        var end = TimeZoneInfo.ConvertTime(endsAt, display).DateTime;
        // An event that ends at midnight does not take up the next day.
        var last = DateOnly.FromDateTime(end.TimeOfDay == TimeSpan.Zero ? end.AddTicks(-1) : end);
        return new(item, date, DateOnly.FromDateTime(start), last, start, end);
    }
}
