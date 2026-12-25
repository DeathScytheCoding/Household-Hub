using System.Globalization;

/// <summary>When a reminder is sent, in the item's own time zone.</summary>
public static class ReminderTiming
{
    public const int MinutesPerDay = 1440;
    public static readonly TimeOnly DefaultTime = new(9, 0);

    /// <summary>
    /// A timed item counts back from its start. Whole days keep the clock time, so "1 day before" 5 PM is 5 PM even when
    /// the clocks change in between. An item without a time is reminded at <paramref name="localTime"/>, and only whole
    /// days count back from it.
    /// </summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly? time, TimeOnly? localTime, int offsetMinutes, TimeZoneInfo zone)
    {
        var day = date.AddDays(-(offsetMinutes / MinutesPerDay));
        return time is { } start
            ? Recurrence.InstantAt(day, start, zone).AddMinutes(-(offsetMinutes % MinutesPerDay))
            : Recurrence.InstantAt(day, localTime ?? DefaultTime, zone);
    }

    /// <summary>The end time itself is not quiet. Quiet hours may run past midnight.</summary>
    public static bool IsQuiet(DateTimeOffset now, TimeOnly? start, TimeOnly? end, TimeZoneInfo zone)
    {
        if (start is not { } from || end is not { } to)
        {
            return false;
        }

        var time = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return from < to ? time >= from && time < to : time >= from || time < to;
    }

    public static bool TryOffset(string value, out int minutes)
    {
        minutes = value switch { "" or "0" => 0, "15" => 15, "60" => 60, "1440" => MinutesPerDay, "10080" => 7 * MinutesPerDay, _ => -1 };
        return minutes >= 0;
    }

    /// <summary>An empty value is allowed and means the default time.</summary>
    public static bool TryTime(string value, out TimeOnly? time)
    {
        time = null;
        if (value.Length == 0)
        {
            return true;
        }

        if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        time = parsed;
        return true;
    }

    public static string DescribeOffset(int minutes, bool timed) => minutes switch
    {
        MinutesPerDay => "1 day before",
        7 * MinutesPerDay => "1 week before",
        _ when !timed => "on the day",
        0 => "at the time",
        60 => "1 hour before",
        _ => $"{minutes} minutes before"
    };

    /// <summary>A sentence for the item's page, such as "1 day before, at 9:00 AM".</summary>
    public static string Describe(int minutes, bool timed, TimeOnly? localTime) =>
        DescribeOffset(minutes, timed) + (timed ? "" : $", at {(localTime ?? DefaultTime).ToString("h:mm tt", CultureInfo.InvariantCulture)}");
}
