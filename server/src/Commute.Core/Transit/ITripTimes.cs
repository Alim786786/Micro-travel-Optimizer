namespace Commute.Core.Transit;

/// <summary>
/// When trips arrive and depart, in seconds from the start of the query's date. The router is generic over this
/// and implementations are structs, so the JIT inlines the calls: live delays can be added without slowing the
/// scheduled case down.
/// </summary>
/// <remarks>
/// Times must never go backwards along a trip. They may make one trip overtake another, as long as the
/// <see cref="ServiceWindow"/> was rebuilt for them with <see cref="ServiceWindow.WithTimes"/>.
/// </remarks>
internal interface ITripTimes
{
    /// <param name="stopTime">Index into the timetable's stop times.</param>
    /// <param name="day">Index into the window's service days: the same trip can be late on one day and not on another.</param>
    int Arrival(int stopTime, int day);

    /// <inheritdoc cref="Arrival"/>
    int Departure(int stopTime, int day);

    /// <summary>Whether the time of this stop is a current prediction.</summary>
    /// <inheritdoc cref="Arrival" path="/param"/>
    bool IsLive(int stopTime, int day);

    /// <summary>Only asked while a <see cref="ServiceWindow"/> is built, not during a search.</summary>
    /// <inheritdoc cref="Arrival" path="/param[@name='day']"/>
    bool IsCancelled(int trip, int day);
}

/// <summary>The published timetable, without delays.</summary>
internal readonly struct ScheduledTimes(int[] arrivals, int[] departures, int[] dayOffsets) : ITripTimes
{
    public ScheduledTimes(Timetable timetable, ServiceWindow window)
        : this(timetable.Arrivals, timetable.Departures, window.DayOffsets)
    {
    }

    public int Arrival(int stopTime, int day) => arrivals[stopTime] + dayOffsets[day];

    public int Departure(int stopTime, int day) => departures[stopTime] + dayOffsets[day];

    public bool IsLive(int stopTime, int day) => false;

    public bool IsCancelled(int trip, int day) => false;
}
