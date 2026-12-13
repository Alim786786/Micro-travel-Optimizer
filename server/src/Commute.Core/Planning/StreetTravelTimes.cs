using Commute.Core.Contracts;
using Commute.Core.Transit;

namespace Commute.Core.Planning;

public sealed class WalkTravelTimeProvider(IStreetRouter router) : ITravelTimeProvider
{
    /// <summary>Nobody means "walk for half a day" by allowing walking.</summary>
    private const double MaxSeconds = 3 * 3600;

    public async Task<ITravelTimes> PrepareAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken) =>
        new StreetTravelTimes(
            TravelMode.Walk,
            await router.GetMatrixAsync(StreetProfile.Walk, points, cancellationToken),
            (seconds, _) => seconds <= MaxSeconds ? seconds : null);
}

/// <summary>Street routers assume empty roads, so the time of day is added here for all of them.</summary>
public sealed class DriveTravelTimeProvider(IStreetRouter router, DrivingOptions options) : ITravelTimeProvider
{
    public async Task<ITravelTimes> PrepareAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken) =>
        new StreetTravelTimes(
            TravelMode.Drive,
            await router.GetMatrixAsync(StreetProfile.Drive, points, cancellationToken),
            (seconds, departAt) => seconds * options.TrafficFactor(departAt));
}

internal sealed class StreetTravelTimes(
    TravelMode mode, StreetTrip[,] trips, Func<double, DateTimeOffset, double?> adjust) : ITravelTimes
{
    public IReadOnlyList<TravelOption> Find(int from, int to, DateTimeOffset departAt)
    {
        var trip = trips[from, to];
        return trip.Seconds is { } seconds && adjust(seconds, departAt) is { } adjusted
            ? [new TravelOption(mode, departAt, departAt.AddSeconds(adjusted), trip.Meters, trip.IsEstimated)]
            : [];
    }
}
