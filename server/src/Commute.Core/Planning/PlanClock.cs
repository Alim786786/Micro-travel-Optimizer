using System.Globalization;

namespace Commute.Core.Planning;

/// <summary>
/// Converts between local times and the planner's: whole minutes since midnight on the day of the plan. They count on
/// past 24:00, so nothing else has to think about midnight or clock changes.
/// </summary>
public sealed class PlanClock(DateOnly date, TimeZoneInfo timeZone)
{
    public const int MinutesPerDay = 24 * 60;

    private readonly DateTimeOffset _midnight = ToInstant(date.ToDateTime(TimeOnly.MinValue), timeZone);

    public DateOnly Date => date;

    /// <param name="daysLater">1 for a time on the day after the plan's date.</param>
    public int ToMinute(TimeOnly time, int daysLater = 0) =>
        Floor(ToInstant(date.AddDays(daysLater).ToDateTime(time), timeZone));

    public DateTimeOffset ToTime(int minute) => TimeZoneInfo.ConvertTime(_midnight.AddMinutes(minute), timeZone);

    /// <summary>For leaving: a minute too early is harmless, a minute too late misses the bus.</summary>
    public int Floor(DateTimeOffset time) => (int)Math.Floor((time - _midnight).TotalMinutes);

    /// <summary>For arriving.</summary>
    public int Ceiling(DateTimeOffset time) => (int)Math.Ceiling((time - _midnight).TotalMinutes);

    /// <summary>"HH:MM" local time; a time after midnight starts again at 00:00.</summary>
    public string Format(int minute) => Format(ToTime(minute));

    public string Format(DateTimeOffset time) =>
        TimeZoneInfo.ConvertTime(time, timeZone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A time the clocks skip in spring becomes the one an hour later.</summary>
    private static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo timeZone) => new(local, timeZone.GetUtcOffset(local));
}
