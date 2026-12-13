namespace Commute.Core.Transit;

/// <param name="StationId">The station it is a platform or bus bay of, or null.</param>
public sealed record TransitStop(string Id, string? Name, double Lat, double Lon, string? StationId = null);

/// <param name="Type">GTFS route type: 0 = streetcar, 1 = subway, 3 = bus.</param>
/// <param name="Color">"RRGGBB", or null when the feed has none. Likewise <paramref name="TextColor"/>.</param>
public sealed record TransitRoute(string Id, string? ShortName, string? LongName, int Type, string? Color, string? TextColor);

/// <param name="Route">Trips with the same stops can belong to different routes, so it is kept per trip.</param>
internal readonly record struct TransitTrip(string Id, TransitRoute Route, string? Headsign, string? ShapeId);

/// <summary>
/// Trips that serve the same stops in the same order under the same service, and never overtake each other (the
/// RAPTOR paper calls this a route).
/// </summary>
/// <param name="FirstStop">Where its stops start in <see cref="Timetable.PatternStops"/>.</param>
/// <param name="FirstTrip">Where its trips start in <see cref="Timetable.PatternTrips"/>.</param>
internal readonly record struct Pattern(int Service, int FirstStop, int StopCount, int FirstTrip, int TripCount);

[Flags]
internal enum StopUse : byte
{
    None = 0,
    Board = 1,
    Alight = 2,
}

/// <summary>
/// One GTFS feed in memory, as flat arrays. Immutable, so any number of queries can share it. Build one with
/// <see cref="TimetableBuilder"/> and query it with <see cref="RaptorRouter"/>.
/// </summary>
public sealed class Timetable
{
    // Only TimetableBuilder creates one, and it sets every array
    internal Timetable(TimeZoneInfo timeZone, DateOnly startDate, DateOnly endDate) =>
        (TimeZone, StartDate, EndDate) = (timeZone, startDate, endDate);

    public TimeZoneInfo TimeZone { get; }

    /// <summary>First and last service date.</summary>
    public DateOnly StartDate { get; }
    public DateOnly EndDate { get; }

    public int StopCount => Stops.Length;
    public int PatternCount => Patterns.Length;
    public int TripCount => Trips.Length;
    public int StopTimeCount => Arrivals.Length;
    public int FootpathCount => FootpathStops.Length;

    internal TransitStop[] Stops { get; init; } = [];

    internal Pattern[] Patterns { get; init; } = [];
    internal int[] PatternStops { get; init; } = [];
    internal StopUse[] PatternStopUses { get; init; } = [];
    internal int[] PatternTrips { get; init; } = [];

    internal TransitTrip[] Trips { get; init; } = [];

    /// <summary>Where each trip's stop times start; they are consecutive, one per stop of its pattern.</summary>
    internal int[] TripFirstStopTime { get; init; } = [];

    /// <summary>Per trip, the pattern it belongs to.</summary>
    internal int[] TripPatterns { get; init; } = [];

    internal Dictionary<string, int> TripIndexes { get; init; } = [];

    /// <summary>
    /// The feed's stop numbers (stop_sequence), only for trips that aren't numbered 1, 2, 3 and so on. The stops of
    /// a few thousand TTC trips start at 2.
    /// </summary>
    internal Dictionary<int, int[]> StopNumbers { get; init; } = [];

    /// <summary>Seconds from the start of the service day, per stop time. Can exceed 86400.</summary>
    internal int[] Arrivals { get; init; } = [];
    internal int[] Departures { get; init; } = [];

    /// <summary>The footpaths from stop s are at FirstFootpath[s] up to, not including, FirstFootpath[s + 1].</summary>
    internal int[] FirstFootpath { get; init; } = [];
    internal int[] FootpathStops { get; init; } = [];
    internal int[] FootpathSeconds { get; init; } = [];

    /// <summary>Per service, the dates it runs on.</summary>
    internal HashSet<DateOnly>[] ServiceDates { get; init; } = [];

    /// <summary>The latest arrival, in seconds from the start of its service day.</summary>
    internal int LastArrival { get; init; }

    /// <summary>
    /// Whether the feed says anything about this local time. The last date's trips run on after midnight, and until
    /// they end the next morning still counts.
    /// </summary>
    public bool Covers(DateTime local)
    {
        var date = DateOnly.FromDateTime(local);
        var lastArrival = TimeZoneInfo.ConvertTime(DayStart(EndDate).AddSeconds(LastArrival), TimeZone).DateTime;
        return date >= StartDate && (date <= EndDate || local <= lastArrival);
    }

    /// <summary>
    /// Adds the UTC offset to a local time. False when the clocks skip that time in spring. A time that happens
    /// twice in autumn means the first one.
    /// </summary>
    public bool TryFromLocal(DateTime local, out DateTimeOffset time)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (TimeZone.IsInvalidTime(local))
        {
            time = default;
            return false;
        }

        var offset = TimeZone.IsAmbiguousTime(local)
            ? TimeZone.GetAmbiguousTimeOffsets(local).Max()
            : TimeZone.GetUtcOffset(local);
        time = new DateTimeOffset(local, offset);
        return true;
    }

    /// <summary>Where the trip of a ride stops, from its first stop to its last.</summary>
    public GeoPoint[] GetStops(RidePath path)
    {
        var pattern = Patterns[path.Pattern];
        var stops = PatternStops.AsSpan(pattern.FirstStop, pattern.StopCount);
        var points = new GeoPoint[stops.Length];
        for (var i = 0; i < stops.Length; i++)
        {
            points[i] = new GeoPoint(Stops[stops[i]].Lat, Stops[stops[i]].Lon);
        }

        return points;
    }

    /// <summary>The position within its pattern of the stop with this number, or -1 if the trip has none.</summary>
    internal int FindPosition(int trip, int stopNumber)
    {
        if (StopNumbers.TryGetValue(trip, out var numbers))
        {
            return Math.Max(-1, Array.BinarySearch(numbers, stopNumber));
        }

        return stopNumber >= 1 && stopNumber <= Patterns[TripPatterns[trip]].StopCount ? stopNumber - 1 : -1;
    }

    internal DateOnly ToLocalDate(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, TimeZone).DateTime);

    /// <summary>GTFS times count from noon minus 12 hours, which isn't midnight on days the clocks change.</summary>
    internal DateTimeOffset DayStart(DateOnly date)
    {
        var noon = date.ToDateTime(new TimeOnly(12, 0));
        return new DateTimeOffset(noon, TimeZone.GetUtcOffset(noon)).AddHours(-12);
    }
}
