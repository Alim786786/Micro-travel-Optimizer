using NetTopologySuite.Geometries;

namespace Commute.Infrastructure.Persistence;

// What the worker read from the TTC's live feeds.

/// <summary>The latest predictions of one live feed, already matched to the timetable. Every new snapshot replaces it.</summary>
public sealed class LiveSnapshot
{
    /// <summary>"surface" or "subway".</summary>
    public required string Feed { get; set; }

    /// <summary>When the TTC made it.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>The import it was matched to. The delays mean nothing for another one.</summary>
    public int GtfsFeedId { get; set; }

    /// <summary>A JSON object with the number of trips per <see cref="Core.Transit.Live.TripOutcome"/>.</summary>
    public required string Outcomes { get; set; }
}

/// <summary>A trip of a <see cref="LiveSnapshot"/>.</summary>
public sealed class LiveTripDelay
{
    public required string Feed { get; set; }
    public required string TripId { get; set; }
    public DateOnly ServiceDate { get; set; }

    /// <summary>Seconds per stop of the trip, in order. Empty when the trip is cancelled.</summary>
    public required int[] Delays { get; set; }

    /// <summary>Per stop, whether the delay is a prediction for that stop itself.</summary>
    public required bool[] IsLive { get; set; }
}

/// <summary>Where a bus or streetcar was last seen.</summary>
public sealed class LiveVehicle
{
    public required string VehicleId { get; set; }
    public required Point Position { get; set; }

    /// <summary>Degrees clockwise from north.</summary>
    public float? Bearing { get; set; }

    /// <summary>Null when the vehicle isn't on a trip. Extra trips have one that the timetable doesn't know.</summary>
    public string? TripId { get; set; }
    public string? RouteId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}

/// <summary>The current service alerts of the TTC. There is only one row.</summary>
public sealed class LiveServiceAlerts
{
    public int Id { get; set; }

    /// <summary>When the TTC made the list.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>A JSON array of <see cref="Core.Transit.Live.ServiceAlert"/>.</summary>
    public required string Alerts { get; set; }
}

/// <summary>How late a route was during 5 minutes: one look at its trips, not an average over that time.</summary>
public sealed class RouteDelayHistory
{
    /// <summary>A whole multiple of 5 minutes.</summary>
    public DateTimeOffset PeriodStart { get; set; }
    public required string RouteId { get; set; }

    /// <summary>On the road, with a current prediction.</summary>
    public int Trips { get; set; }

    /// <summary>Negative when early.</summary>
    public int AverageDelaySeconds { get; set; }

    /// <summary>Trips from 1 minute early to 5 minutes late.</summary>
    public int OnTime { get; set; }
}
