namespace Commute.Core;

/// <summary>Estimates walking time from straight-line distance.</summary>
public static class Walking
{
    /// <summary>Streets are longer than the straight line between two points.</summary>
    public const double DetourFactor = 1.3;

    public const double SpeedMetersPerSecond = 1.35;

    public static int EstimateSeconds(double straightLineMeters) =>
        (int)Math.Ceiling(straightLineMeters * DetourFactor / SpeedMetersPerSecond);
}
