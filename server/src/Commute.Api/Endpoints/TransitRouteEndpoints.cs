using System.Globalization;
using System.Text.Json.Serialization;
using Commute.Core.Transit;
using Commute.Infrastructure.Transit;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Commute.Api.Endpoints;

/// <param name="DepartAt">When to leave. Later than the requested time if the first ride allows it.</param>
/// <param name="Transfers">Rides after the first one; 0 for walking all the way.</param>
public sealed record JourneyResponse(DateTimeOffset DepartAt, DateTimeOffset ArriveAt, int Transfers, IReadOnlyList<LegResponse> Legs);

/// <remarks>"mode" uses the same words as the planner's contract.</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(WalkLegResponse), "walk")]
[JsonDerivedType(typeof(TransitLegResponse), "transit")]
public abstract record LegResponse(Place From, Place To, DateTimeOffset DepartAt, DateTimeOffset ArriveAt);

/// <param name="DistanceMeters">Estimated distance along streets.</param>
public sealed record WalkLegResponse(Place From, Place To, DateTimeOffset DepartAt, DateTimeOffset ArriveAt, double DistanceMeters)
    : LegResponse(From, To, DepartAt, ArriveAt);

/// <param name="Timing">"live" when the departure is a current prediction, or else "scheduled".</param>
/// <param name="DelayMinutes">Compared to the timetable, and included in the times. Null for 0 when scheduled.</param>
public sealed record TransitLegResponse(
    Place From,
    Place To,
    DateTimeOffset DepartAt,
    DateTimeOffset ArriveAt,
    RouteSummary Route,
    string? Headsign,
    string TripId,
    string Timing,
    double? DelayMinutes) : LegResponse(From, To, DepartAt, ArriveAt);

/// <summary>Journeys by public transit between two points, from the published timetable and current delays.</summary>
public static class TransitRouteEndpoints
{
    public static RouteGroupBuilder MapTransitRouteEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/transit/route", GetRoute);
        return group;
    }

    private static Results<Ok<JourneyResponse[]>, BadRequest<ErrorResponse>, JsonHttpResult<ErrorResponse>> GetRoute(
        string? fromLat,
        string? fromLon,
        string? toLat,
        string? toLon,
        string? departAt,
        TimetableProvider timetables)
    {
        if (Coordinates.Read(nameof(fromLat), fromLat, nameof(fromLon), fromLon, out var startLat, out var startLon) is { } startError)
        {
            return BadRequest(startError);
        }

        if (Coordinates.Read(nameof(toLat), toLat, nameof(toLon), toLon, out var endLat, out var endLon) is { } endError)
        {
            return BadRequest(endError);
        }

        if (!DateTime.TryParseExact(
            departAt, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return BadRequest("departAt must be a local time in Toronto without an offset, such as 2026-12-09T08:00.");
        }

        // Read once, so that the whole request uses the same feed
        if (timetables.Current is not { Router: var router } loaded)
        {
            return TypedResults.Json(
                new ErrorResponse("No timetable is loaded. Run the import-gtfs command, or wait a moment if the server has just started."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var timetable = router.Timetable;
        if (!timetable.Covers(local))
        {
            return BadRequest(string.Create(
                CultureInfo.InvariantCulture,
                $"departAt must be from {timetable.StartDate:yyyy-MM-dd} to {timetable.EndDate:yyyy-MM-dd}, the dates in the imported timetable."));
        }

        if (!timetable.TryFromLocal(local, out var time))
        {
            return BadRequest("departAt does not exist: the clocks skip that hour.");
        }

        var journeys = router.FindJourneys(new GeoPoint(startLat, startLon), new GeoPoint(endLat, endLon), time, loaded.Live);
        return TypedResults.Ok(journeys.Select(ToResponse).ToArray());
    }

    private static JourneyResponse ToResponse(Journey journey) =>
        new(journey.DepartAt, journey.ArriveAt, journey.Transfers, [.. journey.Legs.Select(ToResponse)]);

    private static LegResponse ToResponse(Leg leg) => leg switch
    {
        WalkLeg walk => new WalkLegResponse(walk.From, walk.To, walk.DepartAt, walk.ArriveAt, walk.DistanceMeters),
        RideLeg ride => new TransitLegResponse(
            ride.From,
            ride.To,
            ride.DepartAt,
            ride.ArriveAt,
            RouteSummary.From(ride.Route),
            ride.Headsign,
            ride.TripId,
            ride.Timing.IsLive ? "live" : "scheduled",
            ride.Timing.IsLive || ride.Timing.Delay != TimeSpan.Zero ? Math.Round(ride.Timing.Delay.TotalMinutes, 1) : null),
        _ => throw new NotSupportedException($"Unknown leg {leg.GetType()}."),
    };

    private static BadRequest<ErrorResponse> BadRequest(string error) => TypedResults.BadRequest(new ErrorResponse(error));
}
