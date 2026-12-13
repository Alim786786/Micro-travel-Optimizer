using Commute.Core.Contracts;
using Commute.Core.Transit;

namespace Commute.Core.Planning;

/// <summary>Knows how long one mode of travel takes.</summary>
public interface ITravelTimeProvider
{
    /// <summary>Does everything slow, such as network requests, for trips between any two of these points.</summary>
    Task<ITravelTimes> PrepareAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken);
}

/// <summary>Travel times between a fixed list of points. Only used by one thread at a time.</summary>
public interface ITravelTimes
{
    /// <summary>The ways to travel between two points, given as indexes. Empty when there are none.</summary>
    IReadOnlyList<TravelOption> Find(int from, int to, DateTimeOffset departAt);
}

/// <summary>One way to get from one point to another.</summary>
/// <param name="LeaveAt">Can be later than asked for: there is no need to wait at the stop for the first ride.</param>
/// <param name="Meters">Along the streets. 0 for transit.</param>
/// <param name="IsEstimated">Guessed from the straight-line distance.</param>
/// <param name="Journey">The walks and rides of a transit trip; null when they aren't known.</param>
public sealed record TravelOption(
    TravelMode Mode, DateTimeOffset LeaveAt, DateTimeOffset ArriveAt, double Meters, bool IsEstimated, Journey? Journey = null)
{
    public int Transfers => Journey?.Transfers ?? 0;
}
