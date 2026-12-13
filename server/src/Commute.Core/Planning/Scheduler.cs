using Commute.Core.Contracts;

namespace Commute.Core.Planning;

internal sealed record PreparedTravelTimes(ITravelTimes Transit, ITravelTimes Walk, ITravelTimes Drive);

/// <summary>
/// Plays a day forward, one stop at a time. For each leg it takes the way to travel with the best score, so the whole
/// schedule follows from the order of the stops.
/// </summary>
internal sealed class Scheduler(
    RouteProblem problem, PreparedTravelTimes times, ModeSet modes, ScoreWeights weights, PlanClock clock, PlannerOptions options)
{
    private readonly CostModel _costs = new(options);
    private readonly List<TravelOption> _candidates = [];

    public RouteProblem Problem => problem;

    public ScoreWeights Weights => weights;

    public Schedule Start()
    {
        var empty = new Schedule(null, null, problem.StartPoint, problem.StartMinute, problem.Deadline);
        if (problem.StartStop is not { } stop)
        {
            return empty with { Last = new Visit(null, problem.StartPoint, null, problem.StartMinute, problem.StartMinute, problem.StartMinute, problem.StartMinute, problem.StartMinute, 0, 0) };
        }

        var visit = Arrive(stop, null, problem.StartMinute, problem.StartMinute, problem.StartMinute);
        return empty with { Last = visit, Minute = visit.End };
    }

    /// <summary>Goes on to another stop, or skips it when there is no way to get there.</summary>
    public Schedule Visit(Schedule schedule, int stopIndex)
    {
        Visit? best = null;
        var bestScore = double.PositiveInfinity;
        DateTimeOffset? bestFareUntil = null;

        foreach (var option in FindOptions(schedule, stopIndex))
        {
            var leave = clock.Floor(option.LeaveAt);
            var arrive = clock.Ceiling(option.ArriveAt);
            if (option.Mode == TravelMode.Walk && arrive - leave > weights.MaxWalkMinutes)
            {
                continue;
            }

            var visit = Arrive(stopIndex, option, schedule.Minute, leave, arrive);
            var (cost, fareUntil) = Cost(visit, schedule.FareUntil);
            visit = visit with { Cost = cost };
            var score = weights.Leg(visit);
            if (score < bestScore)
            {
                (best, bestScore, bestFareUntil) = (visit, score, fareUntil);
            }
        }

        if (best is null)
        {
            return schedule with { Previous = schedule, Last = null, SkippedStop = stopIndex, SkippedCount = schedule.SkippedCount + 1 };
        }

        return new Schedule(
            schedule,
            best,
            best.Point,
            best.End,
            schedule.Deadline,
            bestFareUntil,
            schedule.LegScore + bestScore,
            schedule.Inversions + CountInversions(schedule, stopIndex),
            schedule.SkippedCount);
    }

    /// <summary>Lower is better. It only grows as stops are added, so a part that is already worse can't win.</summary>
    public double Score(Schedule schedule) => weights.Total(schedule, schedule.LegScore);

    private Visit Arrive(int stopIndex, TravelOption? option, int ready, int leave, int arrive)
    {
        var stop = problem.Stops[stopIndex];
        var start = Math.Max(arrive, stop.Open);
        return new Visit(
            stopIndex, stop.Point, option, ready, leave, arrive, start, start + stop.ServiceMinutes, Math.Max(0, arrive - stop.Close), Cost: 0);
    }

    private List<TravelOption> FindOptions(Schedule schedule, int stopIndex)
    {
        _candidates.Clear();
        var stop = problem.Stops[stopIndex];
        var (transit, walk, drive) = stop.By is { } by
            ? (by == TravelMode.Transit, by == TravelMode.Walk, by == TravelMode.Drive)
            : (modes.Transit, modes.Walk, modes.Drive);

        if (transit)
        {
            var found = times.Transit.Find(schedule.Point, stop.Point, clock.ToTime(schedule.Minute));

            // The router says to walk where no ride is faster. With walking allowed, that is found below anyway
            _candidates.AddRange(found.Where(option => !walk || option.Mode == TravelMode.Transit));
            walk |= _candidates.Count == 0;
        }

        if (walk)
        {
            _candidates.AddRange(times.Walk.Find(schedule.Point, stop.Point, clock.ToTime(schedule.Minute)));
        }

        if (drive)
        {
            var wait = problem.DriveWith == DriveWith.RideService ? options.RideService.PickupMinutes : 0;
            _candidates.AddRange(times.Drive.Find(schedule.Point, stop.Point, clock.ToTime(schedule.Minute + wait)));
        }

        return _candidates;
    }

    private (double Cost, DateTimeOffset? FareUntil) Cost(Visit visit, DateTimeOffset? fareUntil)
    {
        var option = visit.Option!;
        return option.Mode switch
        {
            TravelMode.Transit => _costs.Transit(option, fareUntil),
            TravelMode.Walk => (0, fareUntil),
            _ when problem.DriveWith == DriveWith.RideService => (_costs.RideService(option.Meters, visit.Arrive - visit.Leave), fareUntil),
            _ => (_costs.OwnCar(option.Meters, problem.Stops[visit.Stop!.Value].IsFinal ? 0 : visit.End - visit.Arrive), fareUntil),
        };
    }

    private int CountInversions(Schedule schedule, int stopIndex)
    {
        var stop = problem.Stops[stopIndex];
        if (stop.IsFinal)
        {
            return 0;
        }

        var inversions = 0;
        for (var earlier = schedule; earlier is not null; earlier = earlier.Previous)
        {
            if (earlier.Last?.Stop is { } visited && visited != problem.StartStop)
            {
                inversions += Math.Max(0, problem.Stops[visited].Priority - stop.Priority);
            }
        }

        return inversions;
    }
}
