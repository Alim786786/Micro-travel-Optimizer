namespace Commute.Core.Transit.Live;

/// <summary>How far one trip is from its timetable on one service date.</summary>
/// <param name="Delays">Seconds for each stop of the trip, negative when early. Empty when the trip is cancelled.</param>
/// <param name="IsLive">For each stop, whether the delay is a prediction for that stop, and not concluded from another one's.</param>
public sealed record TripDelay(string TripId, DateOnly ServiceDate, int[] Delays, bool[] IsLive)
{
    public bool IsCancelled => Delays.Length == 0;

    public static TripDelay Cancelled(string tripId, DateOnly serviceDate) => new(tripId, serviceDate, [], []);
}

/// <summary>What became of a trip in a live feed. All but the first two leave the timetable as it is.</summary>
public enum TripOutcome
{
    Live,
    Cancelled,

    /// <summary>An extra trip, which the timetable doesn't have.</summary>
    Added,

    /// <summary>Should be in the timetable, but isn't. Many of these mean that the timetable is outdated.</summary>
    Unknown,

    /// <summary>In the timetable, but not on this date.</summary>
    NotRunning,

    /// <summary>The feed names the trip without predicting any of its scheduled stops.</summary>
    NoPrediction,

    /// <summary>The predictions are all too far ahead to be real ones.</summary>
    TooFarAhead,

    /// <summary>The predictions are for a time that has passed, so nobody updates them any more.</summary>
    Outdated,
    TooEarly,
    TooLate,

    /// <summary>The feed has the trip more than once.</summary>
    Duplicate,
}

/// <param name="Outcomes">The number of trips in the feed for each outcome that occurred.</param>
public sealed record MatchedFeed(IReadOnlyList<TripDelay> Trips, IReadOnlyDictionary<TripOutcome, int> Outcomes)
{
    public int TripCount => Outcomes.Values.Sum();

    /// <summary>The share of trips that the timetable knows, or null if the feed has none that it should know.</summary>
    public double? MatchRate
    {
        get
        {
            var expected = TripCount - Outcomes.GetValueOrDefault(TripOutcome.Added);
            var unmatched = Outcomes.GetValueOrDefault(TripOutcome.Unknown) + Outcomes.GetValueOrDefault(TripOutcome.NotRunning);
            return expected == 0 ? null : (double)(expected - unmatched) / expected;
        }
    }
}
