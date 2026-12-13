using Commute.Core.Contracts;
using Commute.Core.Transit;

namespace Commute.Core.Planning;

/// <summary>What a leg costs, in dollars.</summary>
internal sealed class CostModel(PlannerOptions options)
{
    private readonly TimeSpan _transferTime = TimeSpan.FromMinutes(options.TransferMinutes);

    /// <param name="fareUntil">Until when the last fare that was paid is valid; null before the first one.</param>
    public (double Cost, DateTimeOffset? FareUntil) Transit(TravelOption option, DateTimeOffset? fareUntil)
    {
        if (option.Journey is null)
        {
            return Ride(option.LeaveAt, 0, fareUntil);
        }

        var cost = 0.0;
        foreach (var ride in option.Journey.Legs.OfType<RideLeg>())
        {
            (cost, fareUntil) = Ride(ride.DepartAt, cost, fareUntil);
        }

        return (cost, fareUntil);
    }

    public double OwnCar(double meters, int parkedMinutes) =>
        (meters / 1000 * options.CarCostPerKm) + (parkedMinutes / 60.0 * options.ParkingPerHour);

    public double RideService(double meters, int minutes)
    {
        var ride = options.RideService;
        return Math.Max(ride.MinimumFare, ride.BaseFare + (meters / 1000 * ride.PerKm) + (minutes * ride.PerMinute));
    }

    private (double Cost, DateTimeOffset? FareUntil) Ride(DateTimeOffset boardAt, double cost, DateTimeOffset? fareUntil) =>
        boardAt <= fareUntil ? (cost, fareUntil) : (cost + options.TransitFare, boardAt + _transferTime);
}
