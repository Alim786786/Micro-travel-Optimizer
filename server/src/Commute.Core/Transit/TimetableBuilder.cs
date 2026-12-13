using System.Runtime.InteropServices;

namespace Commute.Core.Transit;

/// <summary>
/// Collects the rows of a GTFS feed and turns them into a <see cref="Timetable"/>. Add stops, routes and trips
/// before the stop times that refer to them.
/// </summary>
public sealed class TimetableBuilder(TimeZoneInfo timeZone, DateOnly startDate, DateOnly endDate)
{
    private readonly List<TransitStop> _stops = [];
    private readonly Dictionary<string, int> _stopIndexes = [];
    private readonly Dictionary<string, TransitRoute> _routes = [];
    private readonly List<HashSet<DateOnly>> _serviceDates = [];
    private readonly Dictionary<string, int> _serviceIndexes = [];
    private readonly List<(string Service, DateOnly Date, bool Added)> _serviceExceptions = [];
    private readonly Dictionary<string, (TransitTrip Trip, int Service)> _trips = [];
    private readonly List<(int From, int To, int Seconds)> _footpaths = [];

    // Many trips share a shape, and this way also its ID
    private readonly Dictionary<string, string> _shapeIds = [];

    // Trips with the same service, stops and stop uses
    private readonly Dictionary<PatternKey, List<TripTimes>> _groups = [];

    // The trip whose stop times are being added
    private string? _currentTrip;
    private readonly HashSet<string> _finishedTrips = [];
    private readonly List<int> _currentStops = [];
    private readonly List<StopUse> _currentUses = [];
    private readonly List<int?> _currentArrivals = [];
    private readonly List<int?> _currentDepartures = [];
    private readonly List<int> _currentNumbers = [];
    private int _lastNumber;

    /// <summary>
    /// Trips left out because nobody could ride them: fewer than two stops, no time at the first or last stop, or
    /// times or stop numbers that go backwards.
    /// </summary>
    public int SkippedTrips { get; private set; }

    /// <param name="stationId">The same for all platforms and bus bays of a station.</param>
    public void AddStop(string id, string? name, double lat, double lon, string? stationId = null)
    {
        _stopIndexes.Add(id, _stops.Count);
        _stops.Add(new TransitStop(id, name, lat, lon, stationId));
    }

    public void AddRoute(TransitRoute route) => _routes.Add(route.Id, route);

    /// <summary>A row of calendar.txt. Both dates are inclusive.</summary>
    public void AddService(string id, IReadOnlyCollection<DayOfWeek> days, DateOnly firstDate, DateOnly lastDate)
    {
        var dates = _serviceDates[ServiceIndex(id)];
        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            if (days.Contains(date.DayOfWeek))
            {
                dates.Add(date);
            }
        }
    }

    /// <summary>A row of calendar_dates.txt, which wins over calendar.txt. A service can exist only here.</summary>
    public void AddServiceException(string id, DateOnly date, bool added) => _serviceExceptions.Add((id, date, added));

    public void AddTrip(string id, string routeId, string serviceId, string? headsign, string? shapeId = null)
    {
        if (shapeId is not null && !_shapeIds.TryAdd(shapeId, shapeId))
        {
            shapeId = _shapeIds[shapeId];
        }

        _trips.Add(id, (new TransitTrip(id, _routes[routeId], headsign, shapeId), ServiceIndex(serviceId)));
    }

    /// <summary>
    /// Adds the next stop of a trip. All stops of a trip must be added together and in order. Stops that were
    /// never added (the feed doesn't say where they are) are passed without stopping.
    /// </summary>
    /// <param name="arrival">Seconds from the start of the service day. Null is estimated from the stops around it.</param>
    /// <param name="departure"><inheritdoc cref="AddStopTime" path="/param[@name='arrival']"/></param>
    /// <param name="number">The feed's stop_sequence, which live data refers to. By default one more than the last.</param>
    public void AddStopTime(
        string tripId, string stopId, int? arrival, int? departure, bool canBoard = true, bool canAlight = true, int? number = null)
    {
        if (tripId != _currentTrip)
        {
            FinishTrip();
            if (!_finishedTrips.Add(tripId))
            {
                throw new InvalidOperationException($"The stop times of trip '{tripId}' are not together.");
            }

            _currentTrip = tripId;
            _lastNumber = 0;
        }

        _lastNumber = number ?? _lastNumber + 1;
        if (_stopIndexes.TryGetValue(stopId, out var stop))
        {
            _currentStops.Add(stop);
            _currentUses.Add((canBoard ? StopUse.Board : StopUse.None) | (canAlight ? StopUse.Alight : StopUse.None));
            _currentArrivals.Add(arrival ?? departure);
            _currentDepartures.Add(departure ?? arrival);
            _currentNumbers.Add(_lastNumber);
        }
    }

    /// <summary>A walk between two stops, in one direction.</summary>
    public void AddFootpath(string fromStopId, string toStopId, int seconds)
    {
        if (_stopIndexes.TryGetValue(fromStopId, out var from) && _stopIndexes.TryGetValue(toStopId, out var to))
        {
            _footpaths.Add((from, to, seconds));
        }
    }

    public Timetable Build()
    {
        FinishTrip();
        foreach (var (service, date, added) in _serviceExceptions)
        {
            var dates = _serviceDates[ServiceIndex(service)];
            _ = added ? dates.Add(date) : dates.Remove(date);
        }

        var patterns = new List<Pattern>();
        var patternStops = new List<int>();
        var patternStopUses = new List<StopUse>();
        var patternTrips = new List<int>();

        var tripCount = _groups.Values.Sum(trips => trips.Count);
        var stopTimeCount = _groups.Sum(group => group.Key.Stops.Length * group.Value.Count);
        var trips = new TransitTrip[tripCount];
        var tripFirstStopTime = new int[tripCount];
        var tripPatterns = new int[tripCount];
        var stopNumbers = new Dictionary<int, int[]>();
        var arrivals = new int[stopTimeCount];
        var departures = new int[stopTimeCount];
        var times = new ScheduledTimes(arrivals, departures, dayOffsets: [0]);

        var (trip, stopTime) = (0, 0);
        foreach (var (key, group) in _groups)
        {
            // Stored in order of departure, so that neighbouring trips are close together in memory
            group.Sort((a, b) => a.Departures[0].CompareTo(b.Departures[0]));
            var groupTrips = new int[group.Count];
            for (var i = 0; i < group.Count; i++)
            {
                groupTrips[i] = trip;
                trips[trip] = group[i].Trip;
                tripFirstStopTime[trip] = stopTime;
                group[i].Arrivals.CopyTo(arrivals, stopTime);
                group[i].Departures.CopyTo(departures, stopTime);
                if (group[i].StopNumbers is { } numbers)
                {
                    stopNumbers.Add(trip, numbers);
                }

                stopTime += key.Stops.Length;
                trip++;
            }

            foreach (var ordered in TripOrder.Split(groupTrips, tripFirstStopTime, key.Stops.Length, times, day: 0))
            {
                foreach (var member in ordered)
                {
                    tripPatterns[member] = patterns.Count;
                }

                patterns.Add(new Pattern(key.Service, patternStops.Count, key.Stops.Length, patternTrips.Count, ordered.Length));
                patternStops.AddRange(key.Stops);
                patternStopUses.AddRange(key.Uses);
                patternTrips.AddRange(ordered);
            }
        }

        _footpaths.Sort();
        var firstFootpath = new int[_stops.Count + 1];
        foreach (var (from, _, _) in _footpaths)
        {
            firstFootpath[from + 1]++;
        }

        for (var stop = 0; stop < _stops.Count; stop++)
        {
            firstFootpath[stop + 1] += firstFootpath[stop];
        }

        return new Timetable(timeZone, startDate, endDate)
        {
            Stops = [.. _stops],
            Patterns = [.. patterns],
            PatternStops = [.. patternStops],
            PatternStopUses = [.. patternStopUses],
            PatternTrips = [.. patternTrips],
            Trips = trips,
            TripFirstStopTime = tripFirstStopTime,
            TripPatterns = tripPatterns,
            TripIndexes = trips.Index().ToDictionary(item => item.Item.Id, item => item.Index),
            StopNumbers = stopNumbers,
            Arrivals = arrivals,
            Departures = departures,
            FirstFootpath = firstFootpath,
            FootpathStops = [.. _footpaths.Select(f => f.To)],
            FootpathSeconds = [.. _footpaths.Select(f => f.Seconds)],
            ServiceDates = [.. _serviceDates],
            LastArrival = arrivals.DefaultIfEmpty().Max(),
        };
    }

    private int ServiceIndex(string id)
    {
        if (!_serviceIndexes.TryGetValue(id, out var index))
        {
            index = _serviceDates.Count;
            _serviceIndexes.Add(id, index);
            _serviceDates.Add([]);
        }

        return index;
    }

    private void FinishTrip()
    {
        if (_currentTrip is null)
        {
            return;
        }

        if (TryGetTimes(out var arrivals, out var departures))
        {
            // Nobody can get off before the trip starts, or on when it has ended
            _currentUses[0] &= ~StopUse.Alight;
            _currentUses[^1] &= ~StopUse.Board;

            var (trip, service) = _trips[_currentTrip];
            var key = new PatternKey(service, [.. _currentStops], [.. _currentUses]);
            if (!_groups.TryGetValue(key, out var group))
            {
                _groups.Add(key, group = []);
            }

            group.Add(new TripTimes(trip, arrivals, departures, GetUnusualNumbers()));
        }
        else
        {
            SkippedTrips++;
        }

        _currentTrip = null;
        _currentStops.Clear();
        _currentUses.Clear();
        _currentArrivals.Clear();
        _currentDepartures.Clear();
        _currentNumbers.Clear();
    }

    /// <summary>Null for the usual 1, 2, 3 and so on. Keeping those would take as much memory as the arrivals.</summary>
    private int[]? GetUnusualNumbers() =>
        _currentNumbers.Index().All(item => item.Item == item.Index + 1) ? null : [.. _currentNumbers];

    private bool TryGetTimes(out int[] arrivals, out int[] departures)
    {
        var count = _currentStops.Count;
        arrivals = new int[count];
        departures = new int[count];
        if (count < 2 || _currentArrivals[0] is null || _currentArrivals[^1] is null
            || _currentNumbers.Zip(_currentNumbers.Skip(1)).Any(pair => pair.Second <= pair.First))
        {
            return false;
        }

        var known = 0;
        for (var i = 0; i < count; i++)
        {
            if (_currentArrivals[i] is not { } arrival || _currentDepartures[i] is not { } departure)
            {
                continue;
            }

            (arrivals[i], departures[i]) = (arrival, departure);

            // Spread the stops without a time evenly between the two around them
            for (var blank = known + 1; blank < i; blank++)
            {
                var elapsed = (long)(arrival - departures[known]) * (blank - known) / (i - known);
                arrivals[blank] = departures[blank] = departures[known] + (int)elapsed;
            }

            if (departure < arrival || (i > 0 && arrival < departures[known]))
            {
                return false;
            }

            known = i;
        }

        return true;
    }

    private sealed record TripTimes(TransitTrip Trip, int[] Arrivals, int[] Departures, int[]? StopNumbers);

    private readonly struct PatternKey(int service, int[] stops, StopUse[] uses) : IEquatable<PatternKey>
    {
        public int Service => service;
        public int[] Stops => stops;
        public StopUse[] Uses => uses;

        public bool Equals(PatternKey other) =>
            service == other.Service && stops.AsSpan().SequenceEqual(other.Stops) && uses.AsSpan().SequenceEqual(other.Uses);

        public override bool Equals(object? obj) => obj is PatternKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(service);
            hash.AddBytes(MemoryMarshal.AsBytes(stops.AsSpan()));
            hash.AddBytes(MemoryMarshal.AsBytes(uses.AsSpan()));
            return hash.ToHashCode();
        }
    }
}
