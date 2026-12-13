namespace Commute.Core.Transit;

public readonly record struct GeoPoint(double Lat, double Lon);

/// <summary>A way to get from one point to another.</summary>
/// <param name="DepartAt">When to leave, which is as late as the first ride allows and not when the search started.</param>
/// <param name="Transfers">Rides after the first one; 0 for walking all the way.</param>
public sealed record Journey(DateTimeOffset DepartAt, DateTimeOffset ArriveAt, int Transfers, IReadOnlyList<Leg> Legs);

public abstract record Leg(Place From, Place To, DateTimeOffset DepartAt, DateTimeOffset ArriveAt);

/// <param name="DistanceMeters">Estimated distance along streets, not the straight line.</param>
public sealed record WalkLeg(Place From, Place To, DateTimeOffset DepartAt, DateTimeOffset ArriveAt, double DistanceMeters)
    : Leg(From, To, DepartAt, ArriveAt);

/// <param name="Path">For looking up where the ride goes.</param>
/// <param name="Timing">What <paramref name="DepartAt"/> is based on.</param>
public sealed record RideLeg(
    Place From,
    Place To,
    DateTimeOffset DepartAt,
    DateTimeOffset ArriveAt,
    TransitRoute Route,
    string? Headsign,
    string TripId,
    RidePath Path,
    RideTiming Timing = default) : Leg(From, To, DepartAt, ArriveAt);

/// <param name="IsLive">Whether the departure is a current prediction.</param>
/// <param name="Delay">
/// Compared to the timetable; negative when early. Without a prediction for this stop it can still be known that the
/// trip is late.
/// </param>
public readonly record struct RideTiming(bool IsLive, TimeSpan Delay);

/// <param name="ShapeId">The line the trip follows on the map, if the feed has one.</param>
/// <param name="Pattern">Which of the timetable's patterns the trip belongs to.</param>
/// <param name="BoardPosition">Counts the stops of the pattern. A trip can pass the same stop twice.</param>
public sealed record RidePath(string? ShapeId, int Pattern, int BoardPosition, int AlightPosition);

/// <summary>Either a stop, or the start or end of the journey, which has no ID or name.</summary>
public sealed record Place(string? StopId, string? Name, double Lat, double Lon);
