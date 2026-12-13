using System.Collections.Immutable;
using Commute.Core.Contracts;
using Commute.Core.Geocoding;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Core.Planning;

/// <summary>Plans a day with several stops: finds the places, prepares the travel times and searches for the best order.</summary>
public sealed class TripPlanner(
    PlaceLocator locator, IStreetRouter streets, IShapeSource shapes, PlannerOptions options, TimeProvider timeProvider)
{
    private static readonly TravelMode[] DefaultModes = [TravelMode.Transit, TravelMode.Drive, TravelMode.Walk];
    private static readonly TimeOnly DefaultStart = new(9, 0);
    private const int DefaultServiceMinutes = 10;

    private sealed record LocatedStop(Stop Request, TimeOnly? Open, TimeOnly? Close, LocatedPlace Place);

    /// <param name="feed">Null when none is loaded; transit times are then guessed.</param>
    public async Task<PlanWithAlternatives> PlanAsync(PlanInput input, LoadedTimetable? feed, CancellationToken cancellationToken)
    {
        var request = input.Request;
        var timeZone = feed?.Router.Timetable.TimeZone ?? TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var now = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone);
        var today = DateOnly.FromDateTime(now.DateTime);
        var clock = new PlanClock(input.Date ?? today, timeZone);

        var (origin, stops, notes) = await LocateAsync(input, feed, cancellationToken);
        if (stops.Count == 0)
        {
            notes.Add("There are no stops to plan");
            return Empty(clock, notes);
        }

        int? startStop = origin is null ? FindStartStop(stops) : null;
        if (startStop is { } index)
        {
            notes.Add($"The plan starts at {stops[index].Request.Name}, because it has no other starting point");
        }

        var start = FindStartMinute(
            input.Start, clock, clock.Date == today ? now : null, startStop is { } s ? stops[s].Open : null, notes);

        var firstStopPoint = origin is null ? 0 : 1;
        GeoPoint[] points = [.. stops.Select(stop => stop.Place.Location)];
        if (origin is not null)
        {
            points = [new GeoPoint(origin.Lat!.Value, origin.Lon!.Value), .. points];
        }

        var problem = new RouteProblem(
            [.. stops.Select((stop, i) => ToProblemStop(stop, firstStopPoint + i, start, clock))],
            StartPoint: startStop ?? 0,
            start,
            startStop,
            input.End is { } end ? NextOccurrence(end, start, clock) : null,
            request.Preferences?.DriveWith ?? DriveWith.OwnCar);

        var times = await PrepareTravelTimesAsync(points, feed, cancellationToken);
        var preferences = new SearchPreferences(
            request.Preferences?.ModePriority is { Count: > 0 } modes ? [.. modes.Distinct()] : DefaultModes,
            request.Preferences?.MinimizeTransfers ?? false,
            request.Preferences?.MinimizeCost ?? false);
        var result = PlanSearch.Run(problem, times, preferences, clock, options);

        var writer = new PlanWriter(
            problem,
            clock,
            options,
            origin,
            stops.ConvertAll(stop => ToStopRef(stop.Request, stop.Place)),
            stops.ConvertAll(stop => (stop.Open, stop.Close)),
            request.Preferences?.AvoidHighways ?? false,
            GetTransitProblem(feed, clock.ToTime(start)),
            now,
            feed?.Live?.Feeds ?? ImmutableHashSet<LiveFeed>.Empty,
            feed?.Alerts,
            notes);
        var plan = writer.Write(result.Best, await PrepareDrawingAsync(result.Best, feed, cancellationToken));
        return new PlanWithAlternatives
        {
            Plan = plan,
            Alternatives = new Alternatives
            {
                Faster = result.Faster is null ? null : writer.Write(result.Faster),
                Cheaper = result.Cheaper is null ? null : writer.Write(result.Cheaper),
            },
            FeasibilityNotes = plan.FeasibilityNotes,
        };
    }

    /// <returns>The origin, if there is one, and the stops that were found.</returns>
    private async Task<(StopRef? Origin, List<LocatedStop> Stops, List<string> Notes)> LocateAsync(
        PlanInput input, LoadedTimetable? feed, CancellationToken cancellationToken)
    {
        var origin = input.Request.Origin;
        if (origin is { Lat: null } or { Lon: null } && string.IsNullOrWhiteSpace(origin.Name))
        {
            origin = null;
        }

        var requested = input.Request.Stops;
        var firstStop = origin is null ? 0 : 1;
        var (places, notes) = await locator.LocateAsync(
            origin is null ? [.. requested] : [origin, .. requested], feed?.Places, cancellationToken);

        var stops = new List<LocatedStop>();
        for (var i = 0; i < requested.Count; i++)
        {
            if (places[firstStop + i] is { } place)
            {
                stops.Add(new LocatedStop(requested[i], input.Windows[i].Open, input.Windows[i].Close, place));
            }
        }

        return (origin is not null && places[0] is { } start ? ToStopRef(origin, start) : null, stops, notes);
    }

    /// <summary>Without an origin the day starts at the stop with the earliest window, or else at the first one.</summary>
    private static int FindStartStop(List<LocatedStop> stops)
    {
        var indexes = Enumerable.Range(0, stops.Count).ToList();
        return indexes.Where(i => stops[i].Open is not null).OrderBy(i => stops[i].Open)
            .Concat(indexes.OrderBy(i => stops[i].Request.IsFinal ?? false))
            .First();
    }

    /// <param name="now">Null when the plan isn't for today.</param>
    /// <param name="firstWindow">When the stop where the day starts opens.</param>
    private static int FindStartMinute(TimeOnly? start, PlanClock clock, DateTimeOffset? now, TimeOnly? firstWindow, List<string> notes)
    {
        if (start is { } given)
        {
            return clock.ToMinute(given);
        }

        var earliest = now is { } time ? clock.Ceiling(time) : 0;
        if (firstWindow is { } opens)
        {
            return Math.Max(earliest, clock.ToMinute(opens));
        }

        if (now is null)
        {
            earliest = clock.ToMinute(DefaultStart);
            notes.Add($"There is no start time, so the plan starts at {clock.Format(earliest)}");
        }

        return earliest;
    }

    private static ProblemStop ToProblemStop(LocatedStop stop, int point, int start, PlanClock clock)
    {
        var open = stop.Open is { } opens ? NextOccurrence(opens, start, clock) : int.MinValue;
        var close = stop.Close is { } closes ? NextOccurrence(closes, start, clock) : int.MaxValue;
        if (stop is { Open: { } from, Close: { } to })
        {
            // The same day as the end of the window, or the day before for a window such as 23:30 to 00:30
            open = clock.ToMinute(from, close == clock.ToMinute(to) ? 0 : 1);
            open = open <= close ? open : open - PlanClock.MinutesPerDay;
        }

        var request = stop.Request;
        return new ProblemStop(
            point,
            (int)Math.Ceiling(request.ServiceMin ?? DefaultServiceMinutes),
            (int)(request.Priority ?? 1),
            request.IsFinal ?? false,
            request.By,
            open,
            close);
    }

    /// <summary>
    /// A time before the start is on the next day if that isn't far away, such as "home by 01:00" after an evening
    /// out. Otherwise it has simply passed.
    /// </summary>
    private static int NextOccurrence(TimeOnly time, int start, PlanClock clock)
    {
        var sameDay = clock.ToMinute(time);
        var nextDay = clock.ToMinute(time, daysLater: 1);
        return sameDay < start && nextDay - start < PlanClock.MinutesPerDay / 2 ? nextDay : sameDay;
    }

    private async Task<PreparedTravelTimes> PrepareTravelTimesAsync(
        GeoPoint[] points, LoadedTimetable? feed, CancellationToken cancellationToken)
    {
        ITravelTimeProvider[] providers =
        [
            new TransitTravelTimeProvider(feed?.Router, feed?.Live),
            new WalkTravelTimeProvider(streets),
            new DriveTravelTimeProvider(streets, options.Driving),
        ];
        var times = await Task.WhenAll(providers.Select(provider => provider.PrepareAsync(points, cancellationToken)));
        return new PreparedTravelTimes(times[0], times[1], times[2]);
    }

    /// <summary>Reads the shapes of every ride in the schedule, so that each can be drawn.</summary>
    private async Task<Func<RideLeg, IReadOnlyList<GeoPoint>>?> PrepareDrawingAsync(
        Schedule schedule, LoadedTimetable? feed, CancellationToken cancellationToken)
    {
        if (feed is null)
        {
            return null;
        }

        var shapeIds = schedule.Legs
            .SelectMany(visit => visit.Option!.Journey?.Legs ?? [])
            .Select(leg => (leg as RideLeg)?.Path.ShapeId)
            .OfType<string>()
            .ToHashSet();
        var found = await shapes.GetShapesAsync(feed.FeedId, shapeIds, cancellationToken);
        return ride => ShapeCutter.Cut(
            (ride.Path.ShapeId is { } id ? found.GetValueOrDefault(id) : null) ?? [],
            feed.Router.Timetable.GetStops(ride.Path),
            ride.Path.BoardPosition,
            ride.Path.AlightPosition);
    }

    private static string? GetTransitProblem(LoadedTimetable? feed, DateTimeOffset start)
    {
        if (feed is null)
        {
            return "No TTC timetable is loaded, so transit times are estimated from the distance";
        }

        var timetable = feed.Router.Timetable;
        return timetable.Covers(start.DateTime)
            ? null
            : $"The TTC timetable covers {PlanWriter.Format(timetable.StartDate)} to {PlanWriter.Format(timetable.EndDate)}, "
                + "so transit times are estimated from the distance";
    }

    private static StopRef ToStopRef(StopRef place, LocatedPlace located) => new()
    {
        Name = string.IsNullOrWhiteSpace(place.Name) ? "Start" : place.Name,
        Lat = located.Location.Lat,
        Lon = located.Location.Lon,
        Address = located.Address ?? place.Address,
    };

    private static PlanWithAlternatives Empty(PlanClock clock, List<string> notes) => new()
    {
        Plan = new Plan { Legs = [], TotalMinutes = 0, FeasibilityNotes = notes, Date = PlanWriter.Format(clock.Date), TotalCost = 0 },
        Alternatives = new Alternatives(),
        FeasibilityNotes = notes,
    };
}
