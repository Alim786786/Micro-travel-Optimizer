namespace Commute.Core.Transit;

/// <summary>Turns stop indexes and seconds into legs, starting from the end of the journey.</summary>
internal sealed class JourneyBuilder(Timetable timetable, GeoPoint from, GeoPoint to, DateTimeOffset dayStart, int departure)
{
    private readonly Place _from = new(null, null, from.Lat, from.Lon);
    private readonly Place _to = new(null, null, to.Lat, to.Lon);
    private readonly List<Leg> _legs = [];

    /// <summary>The last leg: from the last ride to the destination.</summary>
    public void AddEgress(int stop, int arrival, int walkSeconds)
    {
        _legs.Clear();

        // No walk at all if the destination is the stop itself
        if (walkSeconds > 0)
        {
            _legs.Add(Walk(PlaceOf(stop), _to, arrival, arrival + walkSeconds));
        }
    }

    public void AddRide(
        TransitTrip trip, RidePath path, RideTiming timing, int boardStop, int boardAt, int alightStop, int alightAt) => _legs.Add(new RideLeg(
        PlaceOf(boardStop), PlaceOf(alightStop), ToLocal(boardAt), ToLocal(alightAt), trip.Route, trip.Headsign, trip.Id, path, timing));

    public void AddTransferWalk(int fromStop, int departAt, int toStop, int arriveAt) =>
        _legs.Add(Walk(PlaceOf(fromStop), PlaceOf(toStop), departAt, arriveAt));

    /// <param name="ready">The earliest time at the first stop when leaving as soon as possible.</param>
    /// <param name="boardAt">When the first ride leaves; the walk is timed to arrive just then.</param>
    public Journey Finish(int firstStop, int ready, int boardAt)
    {
        var walkSeconds = ready - departure;
        if (walkSeconds > 0)
        {
            _legs.Add(Walk(_from, PlaceOf(firstStop), boardAt - walkSeconds, boardAt));
        }

        return CreateJourney(Enumerable.Reverse(_legs));
    }

    public Journey WalkOnly(int seconds) => CreateJourney([Walk(_from, _to, departure, departure + seconds)]);

    private static Journey CreateJourney(IEnumerable<Leg> legs)
    {
        Leg[] ordered = [.. legs];
        var transfers = Math.Max(0, ordered.OfType<RideLeg>().Count() - 1);
        return new Journey(ordered[0].DepartAt, ordered[^1].ArriveAt, transfers, ordered);
    }

    private WalkLeg Walk(Place start, Place end, int departAt, int arriveAt) => new(
        start, end, ToLocal(departAt), ToLocal(arriveAt),
        Walking.DistanceMeters(start.Lat, start.Lon, end.Lat, end.Lon) * Walking.DetourFactor);

    private Place PlaceOf(int stop)
    {
        var (id, name, lat, lon, _) = timetable.Stops[stop];
        return new Place(id, name, lat, lon);
    }

    private DateTimeOffset ToLocal(int seconds) => TimeZoneInfo.ConvertTime(dayStart.AddSeconds(seconds), timetable.TimeZone);
}
