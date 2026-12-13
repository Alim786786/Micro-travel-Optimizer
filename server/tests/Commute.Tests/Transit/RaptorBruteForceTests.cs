using Commute.Core;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Tests.Transit;

/// <summary>
/// Compares the router with a search that simply tries every possible journey, on thousands of small random
/// networks. The search works on the network's input and shares only the walking estimate with the router.
/// </summary>
public sealed class RaptorBruteForceTests
{
    private const int MaxRides = 5;
    private const int NetworksPerCase = 3000;

    private static readonly RaptorOptions Options = new() { MaxRides = MaxRides };

    // One query in the morning, one that needs the previous service day and one that needs the next
    [Theory]
    [InlineData(8 * 60, false)]
    [InlineData(20, false)]
    [InlineData((23 * 60) + 30, false)]
    [InlineData(8 * 60, true)]
    [InlineData(20, true)]
    [InlineData((23 * 60) + 30, true)]
    public void Finds_the_same_journeys_as_trying_everything(int minuteOfDay, bool withDelays)
    {
        var (found, withTransfers, walks, resplit, live) = (0, 0, 0, 0, 0);
        Parallel.For(0, NetworksPerCase, seed =>
        {
            var random = new Random((seed * 10_000) + minuteOfDay);
            var network = CreateNetwork(random, minuteOfDay);
            var ends = random.GetItems([.. network.Stops.Values], 2);
            var (from, to) = (Nearby(random, ends[0]), Nearby(random, ends[1]));
            var delays = withDelays ? CreateDelays(random, network) : [];

            var timetable = network.Build();
            var local = Date.ToDateTime(default).AddMinutes(minuteOfDay);
            Assert.True(timetable.TryFromLocal(local, out var departAt));
            var router = new RaptorRouter(timetable, Options);

            LiveTimetable? liveTimetable = null;
            if (withDelays)
            {
                var tripDelays = delays.Select(item => item.Value.ToTripDelay(network, item.Key.Trip, Date.AddDays(item.Key.DayDelta))).ToList();
                liveTimetable = LiveTimetable.Create(router, tripDelays, new HashSet<LiveFeed>(), Date);
                Interlocked.Add(ref resplit, Math.Max(0, liveTimetable.GetDay(Date)!.Value.Window.Runs.Length - router.GetWindow(Date).Runs.Length));
            }

            var journeys = router.FindJourneys(from, to, departAt, liveTimetable);

            var expected = new BruteForce(network, delays, to, minuteOfDay * 60).FindFrom(from);
            var actual = journeys.Select(j => ((int)(j.ArriveAt - departAt).TotalSeconds + (minuteOfDay * 60), j.Transfers));

            Assert.True(
                expected.SequenceEqual(actual),
                $"Network {seed}: expected {string.Join(' ', expected)} but found {string.Join(' ', actual)}");
            Assert.All(journeys, journey => CheckLegs(network, delays, journey, from, to, departAt));

            Interlocked.Add(ref found, journeys.Count);
            Interlocked.Add(ref withTransfers, journeys.Count(j => j.Transfers > 0));
            Interlocked.Add(ref walks, journeys.Count(j => j.Legs is [WalkLeg]));
            Interlocked.Add(ref live, journeys.Sum(j => j.Legs.Count(leg => leg is RideLeg { Timing.IsLive: true })));
        });

        // The comparison proves little if the networks are too sparse to travel in
        TestContext.Current.TestOutputHelper!.WriteLine($"{found} journeys, {withTransfers} with transfers, {walks} walks, {resplit} runs split, {live} live rides");
        Assert.True(found > NetworksPerCase / 2, $"Only {found} journeys");
        Assert.True(withTransfers > NetworksPerCase / 8, $"Only {withTransfers} journeys with transfers");
        Assert.InRange(walks, 1, found / 2);
        Assert.True(!withDelays || resplit > NetworksPerCase / 10, $"Delays split only {resplit} runs");
        Assert.Equal(withDelays, live > 0);
    }

    // A Wednesday, with no clock change near it
    private static DateOnly Date => new(2026, 12, 9);

    /// <summary>Up to about 550 m away.</summary>
    private static GeoPoint Nearby(Random random, GeoPoint point) =>
        point with { Lat = point.Lat + ((random.NextDouble() - 0.5) * 0.01) };

    private static TestNetwork CreateNetwork(Random random, int minuteOfDay)
    {
        var network = new TestNetwork()
            .Service("today-only", Date.DayOfWeek)
            .Service("not-today", Date.AddDays(-1).DayOfWeek, Date.AddDays(1).DayOfWeek)
            .Exception("exceptions", Date, random.Next(2) == 0)
            .Exception("exceptions", Date.AddDays(random.Next(2) == 0 ? 1 : -1), added: true);
        string[] services = [TestNetwork.Daily, TestNetwork.Daily, TestNetwork.Daily, "today-only", "not-today", "exceptions"];

        var stopCount = random.Next(4, 9);
        for (var i = 0; i < stopCount; i++)
        {
            network.Stop($"S{i}", random.Next(0, 25_000));
        }

        for (var i = random.Next(0, 7); i > 0; i--)
        {
            var (a, b) = (random.Next(stopCount), random.Next(stopCount));
            if (a != b && !network.Footpaths.Any(path => path.From == $"S{a}" && path.To == $"S{b}"))
            {
                network.Footpath($"S{a}", $"S{b}", random.Next(0, 8));
            }
        }

        // Several trips along each line, so that patterns have something to order, split and choose from
        var lineCount = random.Next(4, 12);
        for (var line = 0; line < lineCount; line++)
        {
            // Stops can repeat: that makes a loop
            var stops = Enumerable.Range(0, random.Next(2, 6)).Select(_ => random.Next(stopCount)).ToArray();
            var rules = stops.Select(_ => random.Next(12)).ToArray();
            var tripCount = random.Next(1, 6);
            for (var trip = 0; trip < tripCount; trip++)
            {
                // Near the query, as seen from the same service day or sometimes the previous or the next one
                var minute = minuteOfDay + random.Next(-20, 90) + ((random.Next(6) switch { 0 => -1, 1 => 1, _ => 0 }) * 24 * 60);
                minute = minute < 0 ? minute + (24 * 60) : minute;

                var calls = new List<TestNetwork.Call>();
                foreach (var (stop, rule) in stops.Zip(rules))
                {
                    var departure = minute + random.Next(0, 2);
                    calls.Add(new TestNetwork.Call($"S{stop}", minute * 60, departure * 60, CanBoard: rule != 0, CanAlight: rule != 1));
                    minute = departure + random.Next(0, 12);
                }

                network.Trips.Add(new TestNetwork.Trip($"L{line}-{trip}", services[random.Next(services.Length)], calls));
            }
        }

        return network;
    }

    /// <summary>
    /// Made-up live data for a third of the trips on each service day: delays that start somewhere along the trip and
    /// are large enough to overtake, trips that are early from the start, and cancelled ones.
    /// </summary>
    private static Dictionary<(string Trip, int DayDelta), Delay> CreateDelays(Random random, TestNetwork network)
    {
        var delays = new Dictionary<(string, int), Delay>();
        foreach (var trip in network.Trips)
        {
            for (var delta = -1; delta <= 1; delta++)
            {
                if (random.Next(3) == 0)
                {
                    delays.Add((trip.Id, delta), random.Next(6) switch
                    {
                        0 => new Delay(0, 0, IsCancelled: true),
                        1 => new Delay(0, random.Next(-10, 0) * 60),
                        _ => new Delay(random.Next(trip.Calls.Count), random.Next(1, 40) * 60),
                    });
                }
            }
        }

        return delays;
    }

    /// <summary>Checks that a journey can really be made: each leg exists, and starts where and after the one before ended.</summary>
    private static void CheckLegs(
        TestNetwork network,
        Dictionary<(string Trip, int DayDelta), Delay> delays,
        Journey journey,
        GeoPoint from,
        GeoPoint to,
        DateTimeOffset departAt)
    {
        Assert.True(journey.DepartAt >= departAt);
        Assert.Equal(journey.DepartAt, journey.Legs[0].DepartAt);
        Assert.Equal(journey.ArriveAt, journey.Legs[^1].ArriveAt);
        Assert.Equal(from, PointOf(journey.Legs[0].From));
        Assert.Equal(to, PointOf(journey.Legs[^1].To));

        foreach (var (previous, next) in journey.Legs.Zip(journey.Legs.Skip(1)))
        {
            Assert.Equal(previous.To, next.From);
            Assert.True(previous.ArriveAt <= next.DepartAt);
            Assert.False(previous is WalkLeg && next is WalkLeg);
        }

        foreach (var leg in journey.Legs)
        {
            if (leg is RideLeg ride)
            {
                var trip = network.Trips.Single(t => t.Id == ride.TripId);
                Assert.Contains(Enumerable.Range(-1, 3), delta =>
                {
                    var times = BruteForce.TimesOn(trip, delta, delays);
                    var start = (int)(ride.DepartAt.DateTime - departAt.Date).TotalSeconds;
                    var end = (int)(ride.ArriveAt.DateTime - departAt.Date).TotalSeconds;
                    var delay = delays.GetValueOrDefault((trip.Id, delta));
                    return !delay.IsCancelled && network.Runs(trip.Service, Date.AddDays(delta))
                        && Enumerable.Range(0, times.Count).Any(i =>
                            times[i].Stop == ride.From.StopId && times[i].CanBoard && times[i].Departure == start
                            && ride.Timing == delay.At(i)
                            && times.Skip(i + 1).Any(c => c.Stop == ride.To.StopId && c.CanAlight && c.Arrival == end));
                });
            }
            else
            {
                var seconds = (int)(leg.ArriveAt - leg.DepartAt).TotalSeconds;
                var isFootpath = network.Footpaths.Contains((leg.From.StopId!, leg.To.StopId!, seconds));
                Assert.True(isFootpath || seconds == BruteForce.WalkSeconds(PointOf(leg.From), PointOf(leg.To)));
            }
        }
    }

    private readonly record struct Delay(int FromPosition, int Seconds, bool IsCancelled = false)
    {
        public RideTiming At(int position) =>
            Seconds != 0 && position >= FromPosition ? new RideTiming(IsLive: true, TimeSpan.FromSeconds(Seconds)) : default;

        public TripDelay ToTripDelay(TestNetwork network, string tripId, DateOnly date)
        {
            if (IsCancelled)
            {
                return TripDelay.Cancelled(tripId, date);
            }

            RideTiming[] timings = [.. Enumerable.Range(0, network.Trips.Single(trip => trip.Id == tripId).Calls.Count).Select(At)];
            return new TripDelay(
                tripId, date, [.. timings.Select(timing => (int)timing.Delay.TotalSeconds)], [.. timings.Select(timing => timing.IsLive)]);
        }
    }

    private static GeoPoint PointOf(Place place) => new(place.Lat, place.Lon);

    private sealed class BruteForce(
        TestNetwork network,
        Dictionary<(string Trip, int DayDelta), Delay> delays,
        GeoPoint to,
        int departure)
    {
        private readonly int _latestArrival = departure + (12 * 3600);

        /// <summary>Earliest arrival per number of rides; index 0 is walking all the way.</summary>
        private readonly int[] _best = [.. Enumerable.Repeat(int.MaxValue, MaxRides + 1)];

        private readonly Dictionary<(string Stop, int Rides), int> _earliest = [];

        private readonly List<TestNetwork.Call[]> _trips =
        [
            .. from delta in Enumerable.Range(-1, 3)
               from trip in network.Trips
               where network.Runs(trip.Service, Date.AddDays(delta)) && !delays.GetValueOrDefault((trip.Id, delta)).IsCancelled
               select TimesOn(trip, delta, delays).ToArray(),
        ];

        public List<(int Arrival, int Transfers)> FindFrom(GeoPoint from)
        {
            foreach (var (stop, point) in network.Stops)
            {
                if (Walking.DistanceMeters(from.Lat, from.Lon, point.Lat, point.Lon) <= 800)
                {
                    Board(stop, departure + WalkSeconds(from, point), rides: 0);
                }
            }

            if (Walking.DistanceMeters(from.Lat, from.Lon, to.Lat, to.Lon) <= 2000)
            {
                _best[0] = departure + WalkSeconds(from, to);
            }

            // Walking has no transfers, like a single ride
            var options = _best.Select((arrival, rides) => (Arrival: arrival, Transfers: Math.Max(0, rides - 1)))
                .Where(option => option.Arrival <= _latestArrival)
                .ToList();
            return
            [
                .. options
                    .Where(a => !options.Any(b => b != a && b.Arrival <= a.Arrival && b.Transfers <= a.Transfers))
                    .Distinct()
                    .OrderBy(option => option.Arrival),
            ];
        }

        public static int WalkSeconds(GeoPoint a, GeoPoint b) =>
            Walking.EstimateSeconds(Walking.DistanceMeters(a.Lat, a.Lon, b.Lat, b.Lon));

        /// <summary>A trip's stops on one service day, in seconds from the start of the query's date.</summary>
        public static List<TestNetwork.Call> TimesOn(
            TestNetwork.Trip trip,
            int dayDelta,
            Dictionary<(string Trip, int DayDelta), Delay> delays)
        {
            var (fromPosition, seconds, _) = delays.GetValueOrDefault((trip.Id, dayDelta));
            return [.. trip.Calls.Select((call, position) =>
            {
                var shift = (dayDelta * 86_400) + (position >= fromPosition ? seconds : 0);
                return call with { Arrival = call.Arrival + shift, Departure = call.Departure + shift };
            })];
        }

        private void Board(string stop, int ready, int rides)
        {
            if (rides == MaxRides)
            {
                return;
            }

            foreach (var trip in _trips)
            {
                for (var i = 0; i < trip.Length; i++)
                {
                    if (trip[i].Stop != stop || !trip[i].CanBoard || trip[i].Departure < ready)
                    {
                        continue;
                    }

                    for (var j = i + 1; j < trip.Length; j++)
                    {
                        if (trip[j].CanAlight)
                        {
                            Alight(trip[j].Stop, trip[j].Arrival!.Value, rides + 1);
                        }
                    }
                }
            }
        }

        private void Alight(string stop, int arrival, int rides)
        {
            // Already been here by now with as many rides: whatever comes next has been tried
            if (_earliest.TryGetValue((stop, rides), out var earliest) && earliest <= arrival)
            {
                return;
            }

            _earliest[(stop, rides)] = arrival;

            var point = network.Stops[stop];
            if (Walking.DistanceMeters(point.Lat, point.Lon, to.Lat, to.Lon) <= 800)
            {
                _best[rides] = Math.Min(_best[rides], arrival + WalkSeconds(point, to));
            }

            Board(stop, arrival, rides);
            foreach (var path in network.Footpaths)
            {
                if (path.From == stop)
                {
                    Board(path.To, arrival + path.Seconds, rides);
                }
            }
        }
    }
}
