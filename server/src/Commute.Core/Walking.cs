using Commute.Core.Transit;

namespace Commute.Core;

/// <summary>Estimates walking time from straight-line distance.</summary>
public static class Walking
{
    /// <summary>Streets are longer than the straight line between two points.</summary>
    public const double DetourFactor = 1.3;

    public const double SpeedMetersPerSecond = 1.35;

    private const double EarthRadiusMeters = 6_371_000;

    public static int EstimateSeconds(double straightLineMeters) =>
        (int)Math.Ceiling(straightLineMeters * DetourFactor / SpeedMetersPerSecond);

    public static double DistanceMeters(GeoPoint from, GeoPoint to) => DistanceMeters(from.Lat, from.Lon, to.Lat, to.Lon);

    /// <summary>Straight-line (haversine) distance between two points given in degrees.</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        var sinLat = Math.Sin(double.DegreesToRadians(lat2 - lat1) / 2);
        var sinLon = Math.Sin(double.DegreesToRadians(lon2 - lon1) / 2);
        var a = (sinLat * sinLat)
            + (Math.Cos(double.DegreesToRadians(lat1)) * Math.Cos(double.DegreesToRadians(lat2)) * sinLon * sinLon);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
