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

public sealed record RideLeg(
    Place From,
    Place To,
    DateTimeOffset DepartAt,
    DateTimeOffset ArriveAt,
    TransitRoute Route,
    string? Headsign,
    string TripId) : Leg(From, To, DepartAt, ArriveAt);

/// <summary>Either a stop, or the start or end of the journey, which has no ID or name.</summary>
public sealed record Place(string? StopId, string? Name, double Lat, double Lon);
