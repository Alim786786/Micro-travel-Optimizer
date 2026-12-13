using Commute.Core.Transit;

namespace Commute.Core.Planning;

public enum StreetProfile
{
    Walk,
    Drive,
}

/// <param name="Seconds">Null when there is no way. For driving: on empty roads.</param>
public readonly record struct StreetTrip(double? Seconds, double Meters, bool IsEstimated);

/// <summary>Finds times and distances along streets.</summary>
public interface IStreetRouter
{
    /// <returns>The trips from each point (first index) to each point (second index).</returns>
    Task<StreetTrip[,]> GetMatrixAsync(StreetProfile profile, IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken);
}

/// <summary>Guesses from the straight-line distance. Needs no network, so it is what every other router falls back on.</summary>
public sealed class StraightLineStreetRouter(DrivingOptions driving) : IStreetRouter
{
    public Task<StreetTrip[,]> GetMatrixAsync(
        StreetProfile profile, IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken)
    {
        var trips = new StreetTrip[points.Count, points.Count];
        for (var from = 0; from < points.Count; from++)
        {
            for (var to = 0; to < points.Count; to++)
            {
                trips[from, to] = Estimate(profile, points[from], points[to]);
            }
        }

        return Task.FromResult(trips);
    }

    private StreetTrip Estimate(StreetProfile profile, GeoPoint from, GeoPoint to)
    {
        var meters = Walking.DistanceMeters(from.Lat, from.Lon, to.Lat, to.Lon) * Walking.DetourFactor;
        var metersPerSecond = profile == StreetProfile.Walk ? Walking.SpeedMetersPerSecond : driving.FreeFlowKmh / 3.6;
        return new StreetTrip(meters / metersPerSecond, meters, IsEstimated: true);
    }
}
