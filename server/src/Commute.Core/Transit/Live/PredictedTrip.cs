namespace Commute.Core.Transit.Live;

/// <summary>The TTC publishes its predictions in two feeds. Lines 5 and 6 are in the subway's, although GTFS calls them streetcars.</summary>
public enum LiveFeed
{
    Surface,
    Subway,
}

public enum PredictedTripStatus
{
    Scheduled,
    Cancelled,

    /// <summary>Not in the timetable, or no longer like it.</summary>
    Added,
}

/// <summary>What a live feed says about one trip.</summary>
/// <param name="ServiceDate">Null when the feed doesn't say, and the TTC's never does.</param>
/// <param name="Stops">The stops the vehicle still has to serve. Those it has passed are missing.</param>
public sealed record PredictedTrip(
    string TripId, PredictedTripStatus Status, DateOnly? ServiceDate, IReadOnlyList<PredictedStop> Stops);

/// <param name="Number">The stop_sequence of the timetable.</param>
/// <param name="StopId">A different stop than the timetable has at this number means a detour.</param>
/// <param name="Arrival">Null when unknown, like <paramref name="Departure"/>. Both are null for a stop without a prediction.</param>
public readonly record struct PredictedStop(int Number, string? StopId, DateTimeOffset? Arrival, DateTimeOffset? Departure);

/// <summary>Beyond these a prediction is taken for a mistake, and the trip keeps its scheduled times.</summary>
public sealed record PredictionLimits
{
    /// <summary>
    /// At the first predicted stop, like <see cref="MaxLate"/>. Further along a bus is often predicted even earlier,
    /// because the TTC doesn't expect it to wait.
    /// </summary>
    public TimeSpan MaxEarly { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan MaxLate { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>How long ago the first stop that a vehicle has not passed yet can have been predicted for.</summary>
    public TimeSpan MaxOverdue { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The same for the last predicted stop. Not zero, because a train standing in a station was predicted for a moment
    /// ago.
    /// </summary>
    public TimeSpan MaxEnded { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The TTC predicts up to 30 minutes ahead. A few routes on detour also repeat the timetable for hours, which
    /// says nothing about how late the bus will be.
    /// </summary>
    public TimeSpan MaxAhead { get; init; } = TimeSpan.FromMinutes(60);
}
