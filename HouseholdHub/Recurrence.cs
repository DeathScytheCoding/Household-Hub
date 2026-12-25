public sealed record RecurrenceRule(string Frequency, int Interval, DateOnly AnchorDate, TimeOnly? AnchorTime, string TimeZoneId, DateOnly? UntilDate, bool Enabled = true);
public sealed record ScheduledOccurrence(DateOnly Date, TimeOnly? Time, DateTimeOffset DueAt);

public static class Recurrence
{
    public static string Validate(string frequency, int interval, DateOnly? anchor, TimeOnly? time, DateOnly? until)
    {
        if (frequency is not ("none" or "daily" or "weekly" or "monthly" or "yearly" or "custom-days" or "custom-weeks" or "custom-months" or "custom-years"))
        {
            return "Choose a supported recurrence.";
        }

        if (frequency == "none")
        {
            return anchor is null && time is null && until is null && interval == 1 ? "" : "Clear recurrence fields for a one-time task.";
        }

        if (anchor is null)
        {
            return "Choose a start due date for a recurring task.";
        }

        if (interval is < 1 or > 999)
        {
            return "Repeat interval must be between 1 and 999.";
        }

        if ((frequency is "daily" or "weekly" or "monthly" or "yearly") && interval != 1)
        {
            return "Built-in recurrence intervals are fixed at one.";
        }

        if (until is not null && until < anchor)
        {
            return "The end date must be on or after the start date.";
        }

        return "";
    }

    public static DateOnly DateAt(RecurrenceRule rule, long index)
    {
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        long step = rule.Frequency switch { "daily" => index, "weekly" => checked(index * 7), "custom-days" => checked(index * rule.Interval), "custom-weeks" => checked(index * rule.Interval * 7), _ => -1 };
        if (step >= 0)
        {
            return rule.AnchorDate.AddDays(checked((int)step));
        }

        var months = rule.Frequency switch { "monthly" => index, "yearly" => checked(index * 12), "custom-months" => checked(index * rule.Interval), "custom-years" => checked(index * rule.Interval * 12), _ => throw new ArgumentException("Unsupported recurrence frequency.") };
        var monthIndex = checked((long)rule.AnchorDate.Year * 12 + rule.AnchorDate.Month - 1 + months);
        var year = checked((int)(monthIndex / 12)); var month = (int)(monthIndex % 12) + 1;
        if (year is < 1 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return new DateOnly(year, month, Math.Min(rule.AnchorDate.Day, DateTime.DaysInMonth(year, month)));
    }

    public static ScheduledOccurrence At(RecurrenceRule rule, long index, TimeZoneInfo zone)
    {
        var date = DateAt(rule, index);
        return new(date, rule.AnchorTime, InstantAt(date, rule.AnchorTime ?? TimeOnly.MinValue, zone));
    }

    /// <summary>Turns a local time into an instant. A time skipped by a clock change moves to the next valid one; a repeated time uses the earlier one.</summary>
    public static DateTimeOffset InstantAt(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var end = local;
            do { end = end.AddMinutes(1); } while (zone.IsInvalidTime(end));
            local = end;
        }
        var due = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, due).ToUniversalTime();
    }

    /// <summary>The first occurrence whose calendar date is on or after <paramref name="date"/>, ignoring the rule's end date.</summary>
    public static long IndexOnOrAfter(RecurrenceRule rule, DateOnly date)
    {
        if (date <= rule.AnchorDate)
        {
            return 0;
        }

        long days = rule.Frequency switch { "daily" => 1, "weekly" => 7, "custom-days" => rule.Interval, "custom-weeks" => rule.Interval * 7L, _ => 0 };
        if (days > 0)
        {
            return (date.DayNumber - rule.AnchorDate.DayNumber + days - 1) / days;
        }

        var months = rule.Frequency switch { "monthly" => 1, "yearly" => 12, "custom-months" => rule.Interval, "custom-years" => rule.Interval * 12, _ => throw new ArgumentException("Unsupported recurrence frequency.") };
        long index = ((date.Year - rule.AnchorDate.Year) * 12 + date.Month - rule.AnchorDate.Month) / months;
        return DateAt(rule, index) < date ? index + 1 : index;
    }

    public static long IndexAtOrBefore(RecurrenceRule rule, DateTimeOffset instant, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
        if (today < rule.AnchorDate)
        {
            return -1;
        }

        long low = 0, high = 1;
        while (At(rule, high, zone).DueAt <= instant && high < int.MaxValue)
        {
            high = checked(high * 2);
        }

        while (low + 1 < high)
        {
            var mid = low + (high - low) / 2; if (At(rule, mid, zone).DueAt <= instant)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }
        return At(rule, high, zone).DueAt <= instant ? high : low;
    }

    /// <summary>The first scheduled time later than <paramref name="instant"/>, ignoring any end date.</summary>
    public static ScheduledOccurrence NextAfter(RecurrenceRule rule, DateTimeOffset instant, TimeZoneInfo zone)
    {
        var first = At(rule, 0, zone);
        return first.DueAt > instant ? first : At(rule, IndexAtOrBefore(rule, instant, zone) + 1, zone);
    }

    public static string Describe(RecurrenceRule? rule) => rule is null || !rule.Enabled ? "Does not repeat" : rule.Frequency switch
    {
        "daily" => "Every day",
        "weekly" => "Every week",
        "monthly" => "Every month",
        "yearly" => "Every year",
        "custom-days" => $"Every {rule.Interval} days",
        "custom-weeks" => $"Every {rule.Interval} weeks",
        "custom-months" => $"Every {rule.Interval} months",
        "custom-years" => $"Every {rule.Interval} years",
        _ => "Does not repeat"
    };
}
