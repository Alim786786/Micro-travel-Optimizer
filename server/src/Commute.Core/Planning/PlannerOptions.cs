namespace Commute.Core.Planning;

/// <summary>Prices in Canadian dollars, and the assumptions behind estimated times.</summary>
public sealed class PlannerOptions
{
    public const string SectionName = "Planner";

    /// <summary>Adult fare by PRESTO, debit or credit card (https://www.ttc.ca/Fares, December 2026).</summary>
    public double TransitFare { get; set; } = 3.30;

    /// <summary>Rides that start within this time of paying are free.</summary>
    public int TransferMinutes { get; set; } = 120;

    /// <summary>
    /// Fuel and upkeep of your own car: the federal rate for automobile operating expenses in 2026. Insurance and
    /// depreciation aren't in it, because they don't depend on the trip.
    /// </summary>
    public double CarCostPerKm { get; set; } = 0.34;

    /// <summary>An assumption: real prices run from free to more than double this downtown.</summary>
    public double ParkingPerHour { get; set; } = 4;

    /// <summary>
    /// Routes whose predictions are in the subway's live feed; those of all others are in the surface feed. The route
    /// type doesn't tell: lines 5 and 6 are streetcars in GTFS.
    /// </summary>
    public string[] SubwayFeedRoutes { get; set; } = ["1", "2", "4", "5", "6"];

    public RideServiceOptions RideService { get; set; } = new();
    public DrivingOptions Driving { get; set; } = new();
}

/// <summary>An estimate of a standard Uber or Lyft ride, from published Toronto rates. Surge pricing isn't in it.</summary>
public sealed class RideServiceOptions
{
    public double BaseFare { get; set; } = 2.55;
    public double PerKm { get; set; } = 1.75;
    public double PerMinute { get; set; } = 0.35;
    public double MinimumFare { get; set; } = 8;

    /// <summary>From being ready to leave until the car drives off.</summary>
    public int PickupMinutes { get; set; } = 5;
}

public sealed class DrivingOptions
{
    /// <summary>Average city speed on empty roads, including traffic lights.</summary>
    public double FreeFlowKmh { get; set; } = 38;

    /// <summary>How much longer driving takes than on empty roads, on weekdays from 7 to 10 and from 15 to 19.</summary>
    public double RushHourFactor { get; set; } = 1.6;

    /// <summary>The same for the rest of the day, from 6 to 22.</summary>
    public double DaytimeFactor { get; set; } = 1.3;

    public double TrafficFactor(DateTimeOffset localTime) => localTime switch
    {
        { DayOfWeek: not (DayOfWeek.Saturday or DayOfWeek.Sunday), Hour: (>= 7 and < 10) or (>= 15 and < 19) } => RushHourFactor,
        { Hour: >= 6 and < 22 } => DaytimeFactor,
        _ => 1,
    };
}
