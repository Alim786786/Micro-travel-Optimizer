using System.Globalization;
using Commute.Core.Contracts;
using Commute.Core.Transit;

namespace Commute.Core.Planning;

/// <summary>Turns a schedule into the contract's plan, with notes about everything that doesn't work out.</summary>
/// <param name="stops">The stops of the problem, located.</param>
/// <param name="windows">What the user asked for at each of these stops.</param>
/// <param name="transitProblem">Why transit times are guesses, or null when they come from the timetable.</param>
/// <param name="notes">About the request, so the same for every plan.</param>
internal sealed class PlanWriter(
    RouteProblem problem,
    PlanClock clock,
    PlannerOptions options,
    StopRef? origin,
    IReadOnlyList<StopRef> stops,
    IReadOnlyList<(TimeOnly? Open, TimeOnly? Close)> windows,
    bool avoidHighways,
    string? transitProblem,
    IReadOnlyList<string> notes)
{
    private static readonly TimeSpan TightChange = TimeSpan.FromMinutes(2);

    /// <param name="drawRide">Finds the line of a ride on the map; null to leave the lines out.</param>
    public Plan Write(Schedule schedule, Func<RideLeg, IReadOnlyList<GeoPoint>>? drawRide = null)
    {
        var legs = new List<PlanLeg>();
        var from = origin;
        foreach (var visit in schedule.Visits)
        {
            var to = visit.Stop is { } stop ? stops[stop] : origin;
            if (visit.Option is not null)
            {
                legs.Add(WriteLeg(visit, from!, to!, drawRide));
            }

            from = to;
        }

        string[] allNotes = [.. GetNotes(schedule), .. notes];
        return new Plan
        {
            Legs = legs,
            TotalMinutes = legs.Sum(leg => leg.Minutes),
            FeasibilityNotes = allNotes.Length > 0 ? allNotes : null,
            Date = Format(clock.Date),
            TotalCost = Math.Round(legs.Sum(leg => leg.Cost ?? 0), 2),
        };
    }

    public static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private IEnumerable<string> GetNotes(Schedule schedule)
    {
        if (schedule.DeadlineLateMinutes > 0)
        {
            yield return $"Cannot meet end time of {clock.Format(problem.Deadline!.Value)} - current plan ends at {clock.Format(schedule.End)}";
        }

        foreach (var visit in schedule.Visits.Where(visit => visit.LateMinutes > 0))
        {
            var stop = visit.Stop!.Value;
            yield return $"Arrives at {stops[stop].Name} at {clock.Format(visit.Arrive)}, after its window closes at {clock.Format(problem.Stops[stop].Close)}";
        }

        foreach (var stop in schedule.Skipped)
        {
            yield return $"Couldn't find a way to get to {stops[stop].Name}, so it isn't in the plan";
        }

        var modes = schedule.Legs.Select(visit => visit.Option!.Mode).ToHashSet();
        if (problem.DriveWith == DriveWith.OwnCar && modes.Contains(TravelMode.Drive) && modes.Count > 1)
        {
            yield return "Only part of this plan is by car, so check that your car is where you need it";
        }

        if (avoidHighways && modes.Contains(TravelMode.Drive))
        {
            yield return "Driving times may include highways, because avoiding them isn't supported yet";
        }

        if (transitProblem is not null && modes.Contains(TravelMode.Transit))
        {
            yield return transitProblem;
        }
    }

    private PlanLeg WriteLeg(Visit visit, StopRef from, StopRef to, Func<RideLeg, IReadOnlyList<GeoPoint>>? drawRide)
    {
        var option = visit.Option!;
        var journey = option.Mode == TravelMode.Transit ? option.Journey : null;
        return new PlanLeg
        {
            From = from,
            To = to,
            Mode = option.Mode,
            DepartTime = clock.Format(visit.Leave),
            ArriveTime = clock.Format(visit.Arrive),
            Minutes = visit.Arrive - visit.Leave,
            Notes = string.Join(" • ", GetLegNotes(visit, journey)),
            Cost = Math.Round(visit.Cost, 2),
            Transfers = journey?.Transfers,
            Estimated = option.IsEstimated,
            Steps = journey is null ? null : WriteSteps(journey, clock.Format(visit.Arrive), from.Name, to.Name, drawRide),
        };
    }

    private IEnumerable<string> GetLegNotes(Visit visit, Journey? journey)
    {
        var stop = visit.Stop!.Value;
        switch (visit.Option!.Mode)
        {
            case TravelMode.Transit when journey is not null:
                yield return "TTC " + string.Join(", then ", journey.Legs.OfType<RideLeg>().Select(Name));
                yield return "Scheduled times, not live";
                foreach (var change in GetTightChanges(journey))
                {
                    yield return change;
                }

                break;
            case TravelMode.Transit:
                yield return "Public transit";
                break;
            case TravelMode.Walk:
                yield return problem.Stops[stop].By == TravelMode.Transit ? "Walking, because no TTC trip is faster" : "Walking";
                break;
            case TravelMode.Drive when problem.DriveWith == DriveWith.RideService:
                yield return "Uber, Lyft or taxi";
                yield return $"Allows {options.RideService.PickupMinutes} min for pickup";
                yield return "Our own price estimate, not a quote";
                yield return "Typical traffic, not live";
                break;
            default:
                yield return "Driving";
                yield return "Typical traffic, not live";
                break;
        }

        if (visit.Option.IsEstimated)
        {
            yield return "Time estimated from the distance";
        }

        switch (windows[stop])
        {
            case ({ } open, { } close):
                yield return $"Arrive between {Format(open)}-{Format(close)}";
                break;
            case ({ } open, null):
                yield return $"Arrive from {Format(open)}";
                break;
            case (null, { } close):
                yield return $"Arrive by {Format(close)}";
                break;
        }
    }

    private static IEnumerable<string> GetTightChanges(Journey journey)
    {
        // Not the first ride: the walk to it is timed to arrive just then
        foreach (var (index, leg) in journey.Legs.Index().Where(leg => leg.Item is RideLeg).Skip(1))
        {
            if (leg.DepartAt - journey.Legs[index - 1].ArriveAt < TightChange)
            {
                yield return $"Tight change to {Name((RideLeg)leg)} at {leg.From.Name}";
            }
        }
    }

    private List<Step> WriteSteps(
        Journey journey, string arriveTime, string fromName, string toName, Func<RideLeg, IReadOnlyList<GeoPoint>>? drawRide) =>
        [.. journey.Legs.Select((leg, index) =>
        {
            var ride = leg as RideLeg;
            return new Step
            {
                Mode = ride is null ? TravelMode.Walk : TravelMode.Transit,
                From = ToStopRef(leg.From, fromName),
                To = ToStopRef(leg.To, toName),

                // Seconds are dropped, like on a TTC timetable, so that no step starts before the one before it ends.
                // Only the arrival at the end is rounded up, to be the same as the leg's
                DepartTime = clock.Format(leg.DepartAt),
                ArriveTime = index == journey.Legs.Count - 1 ? arriveTime : clock.Format(leg.ArriveAt),
                Route = ride is null ? null : ToStepRoute(ride.Route),
                Headsign = ride?.Headsign,
                Geometry = ride is null || drawRide is null
                    ? null
                    : [.. drawRide(ride).Select(point => new[] { Math.Round(point.Lon, 5), Math.Round(point.Lat, 5) })],
            };
        })];

    private static string Name(RideLeg ride) => ride.Route.ShortName ?? ride.Route.LongName ?? ride.Route.Id;

    /// <param name="endName">For the start and the end of the journey, which the router doesn't know the names of.</param>
    private static StopRef ToStopRef(Place place, string endName) =>
        new() { Name = place.StopId is null ? endName : place.Name ?? place.StopId, Lat = place.Lat, Lon = place.Lon };

    private static StepRoute ToStepRoute(TransitRoute route) => new(
        route.Id,
        route.ShortName,
        route.LongName,
        route.Type,
        route.Color is null ? null : "#" + route.Color,
        route.TextColor is null ? null : "#" + route.TextColor);
}
