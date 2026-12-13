namespace Commute.Infrastructure.Persistence;

// The latest predictions of each live feed, already matched to the timetable. Every new snapshot replaces a feed's rows.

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
