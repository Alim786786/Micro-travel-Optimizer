using Commute.Core.Contracts;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Core.Planning;

/// <summary>
/// Searches the timetable at the exact time of departure. There is no table of times: which trip can be caught
/// changes from minute to minute. Without a timetable for the date it guesses from the distance.
/// </summary>
/// <param name="router">Null when no feed is loaded.</param>
/// <param name="live">Current delays, or null to use the published times.</param>
public sealed class TransitTravelTimeProvider(RaptorRouter? router, LiveTimetable? live = null) : ITravelTimeProvider
{
    public Task<ITravelTimes> PrepareAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken) =>
        Task.FromResult<ITravelTimes>(new TransitTravelTimes(router, live, points));
}

internal sealed class TransitTravelTimes(RaptorRouter? router, LiveTimetable? live, IReadOnlyList<GeoPoint> points) : ITravelTimes
{
    /// <summary>
    /// The router also returns journeys that arrive hours later with a transfer less. Beyond this nobody wants them.
    /// </summary>
    private static readonly TimeSpan MaxDelayForFewerTransfers = TimeSpan.FromMinutes(30);

    private const double EstimatedMetersPerSecond = 20 / 3.6;
    private static readonly TimeSpan EstimatedWait = TimeSpan.FromMinutes(5);

    private readonly Dictionary<(int From, int To), List<Answer>> _answers = [];

    /// <summary>How often the router was asked.</summary>
    internal int SearchCount { get; private set; }

    public IReadOnlyList<TravelOption> Find(int from, int to, DateTimeOffset departAt)
    {
        if (!_answers.TryGetValue((from, to), out var answers))
        {
            _answers.Add((from, to), answers = []);
        }

        foreach (var answer in answers)
        {
            if (answer.From <= departAt && departAt <= answer.Until)
            {
                return answer.Options;
            }
        }

        var found = Search(points[from], points[to], departAt);
        answers.Add(found);
        return found.Options;
    }

    private Answer Search(GeoPoint from, GeoPoint to, DateTimeOffset departAt)
    {
        if (router is null || !router.Timetable.Covers(departAt.DateTime))
        {
            return new Answer(departAt, departAt, [Estimate(from, to, departAt)]);
        }

        SearchCount++;
        var journeys = router.FindJourneys(from, to, departAt, live);
        if (journeys.Count == 0)
        {
            return new Answer(departAt, departAt, []);
        }

        // Leaving later can't find anything better, as long as the first of these can still be caught. Journeys that
        // only walk are the exception: those leave right away, so then this holds for this minute alone.
        var until = journeys.Min(journey => journey.DepartAt);
        var latest = journeys[0].ArriveAt + MaxDelayForFewerTransfers;
        return new Answer(departAt, until, [.. journeys
            .Where(journey => journey.ArriveAt <= latest)
            .Select(journey => new TravelOption(
                journey.Legs.Any(leg => leg is RideLeg) ? TravelMode.Transit : TravelMode.Walk,
                journey.DepartAt,
                journey.ArriveAt,
                journey.Legs.OfType<WalkLeg>().Sum(walk => walk.DistanceMeters),
                IsEstimated: false,
                journey))]);
    }

    private static TravelOption Estimate(GeoPoint from, GeoPoint to, DateTimeOffset departAt)
    {
        var meters = Walking.DistanceMeters(from, to) * Walking.DetourFactor;
        var duration = TimeSpan.FromSeconds(meters / EstimatedMetersPerSecond) + EstimatedWait;
        return new TravelOption(TravelMode.Transit, departAt, departAt + duration, meters, IsEstimated: true);
    }

    private sealed record Answer(DateTimeOffset From, DateTimeOffset Until, IReadOnlyList<TravelOption> Options);
}
