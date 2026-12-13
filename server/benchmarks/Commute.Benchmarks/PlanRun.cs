using System.Diagnostics;
using Commute.Core.Contracts;
using Commute.Core.Geocoding;
using Commute.Core.Planning;
using Commute.Core.Transit;

namespace Commute.Benchmarks;

/// <summary>Times whole plans with random stops on the real timetable, without geocoding or drawing.</summary>
internal static class PlanRun
{
    private const int PlansPerSize = 30;

    public static async Task RunAsync()
    {
        var router = await RealTimetable.LoadAsync();
        var feed = new LoadedTimetable(0, router, new TransitPlaces([], []));
        var options = new PlannerOptions();
        var planner = new TripPlanner(
            new PlaceLocator(new NoGeocoder()), new StraightLineStreetRouter(options.Driving), new NoShapes(), options, TimeProvider.System);

        // The first plans are for the JIT
        foreach (var (stops, isWarmUp) in new[] { (5, true), (3, false), (5, false), (10, false), (15, false) })
        {
            var requests = CreateRequests(router, stops).Select(request => PlanInput.TryRead(request, out var error)
                ?? throw new InvalidOperationException(error)).ToList();
            var milliseconds = new List<double>();
            foreach (var request in requests)
            {
                var start = Stopwatch.GetTimestamp();
                await planner.PlanAsync(request, feed, CancellationToken.None);
                milliseconds.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            if (!isWarmUp)
            {
                milliseconds.Sort();
                Console.WriteLine($"{stops,2} stops: median {milliseconds[milliseconds.Count / 2],6:F0} ms, p95 {milliseconds[(int)(milliseconds.Count * 0.95)],6:F0} ms, max {milliseconds[^1],6:F0} ms");
            }
        }
    }

    /// <summary>Each starts on a Wednesday at 9:00. A third of the stops has a window of an hour.</summary>
    private static IEnumerable<Constraint> CreateRequests(RaptorRouter router, int stops)
    {
        var random = new Random(stops);
        var points = RealTimetable.CreatePairs(router).SelectMany(pair => new[] { pair.From, pair.To }).ToArray();
        for (var i = 0; i < PlansPerSize; i++)
        {
            // Not from one end of the city to the other
            var center = points[random.Next(points.Length)];
            var near = points.Where(point => Math.Abs(point.Lat - center.Lat) < 0.05 && Math.Abs(point.Lon - center.Lon) < 0.07).ToArray();
            yield return new Constraint
            {
                Origin = new StopRef { Name = "Origin", Lat = center.Lat, Lon = center.Lon },
                Date = "2026-12-09",
                StartAfter = "09:00",
                Stops =
                [
                    .. Enumerable.Range(0, stops).Select(stop =>
                    {
                        var point = near[random.Next(near.Length)];
                        var opens = random.Next(9, 17);
                        return new Stop
                        {
                            Name = $"Stop {stop}",
                            Lat = point.Lat,
                            Lon = point.Lon,
                            ServiceMin = random.Next(5, 30),
                            ArriveWindow = random.Next(3) == 0 ? [$"{opens:00}:00", $"{opens + 1:00}:00"] : null,
                            IsFinal = stop == stops - 1,
                        };
                    }),
                ],
            };
        }
    }

    private sealed class NoGeocoder : IGeocoder
    {
        public Task<GeocodeResult> FindAsync(string text, CancellationToken cancellationToken) => Task.FromResult(GeocodeResult.Unavailable);
    }

    private sealed class NoShapes : IShapeSource
    {
        public Task<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>> GetShapesAsync(
            int feedId, IReadOnlyCollection<string> shapeIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>>(new Dictionary<string, IReadOnlyList<GeoPoint>>());
    }
}
