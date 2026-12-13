using Commute.Core.Contracts;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Tests.Transit;

namespace Commute.Tests.Planning;

public sealed class PlanSearchTests
{
    private static readonly TravelMode[] TransitFirst = [TravelMode.Transit, TravelMode.Drive, TravelMode.Walk];
    private static readonly TravelMode[] DriveFirst = [TravelMode.Drive, TravelMode.Transit, TravelMode.Walk];

    /// <summary>The car is 12 minutes faster on each leg (FixedTimes makes a minute 500 m).</summary>
    private static TestDay Errands(DriveWith driveWith = DriveWith.OwnCar) =>
        new TestDay { DriveWith = driveWith, Options = new PlannerOptions() }.Stop(service: 30).Stop(service: 0, isFinal: true)
            .Travel(0, 1, drive: 10, transit: 22).Travel(1, 2, drive: 10, transit: 22);

    [Fact]
    public void The_preferred_mode_wins_and_the_faster_one_becomes_an_alternative()
    {
        var result = Errands().Search(modes: TransitFirst);

        Assert.Equal("transit 09:00-09:22 to 0, transit 09:52-10:14 to 1", TestDay.Describe(result.Best));
        Assert.Equal("drive 09:00-09:10 to 0, drive 09:40-09:50 to 1", TestDay.Describe(result.Faster!));
        Assert.Equal(3.30, result.Best.Cost, 0.001);

        // 10 km at 34 cents, and half an hour of parking; nobody parks at the last stop
        Assert.Equal(3.40 + 2, result.Faster!.Cost, 0.001);
        Assert.Null(result.Cheaper);
    }

    [Fact]
    public void Transit_becomes_the_cheaper_alternative_to_driving()
    {
        var result = Errands().Search(modes: DriveFirst);

        Assert.All(result.Best.Legs, visit => Assert.Equal(TravelMode.Drive, visit.Option!.Mode));
        Assert.Null(result.Faster);
        Assert.All(result.Cheaper!.Legs, visit => Assert.Equal(TravelMode.Transit, visit.Option!.Mode));
    }

    [Fact]
    public void Modes_that_are_not_allowed_appear_nowhere()
    {
        var result = Errands().Search(modes: [TravelMode.Transit, TravelMode.Walk]);

        Assert.Null(result.Faster);
        Assert.DoesNotContain(result.Best.Legs, visit => visit.Option!.Mode == TravelMode.Drive);
    }

    [Fact]
    public void Minimizing_cost_can_change_the_plan()
    {
        // Four hours of parking cost $16
        var day = new TestDay { Options = new PlannerOptions() }.Stop(service: 240).Stop(isFinal: true)
            .Travel(0, 1, drive: 10, transit: 30).Travel(1, 2, drive: 10, transit: 30);

        Assert.Equal(TravelMode.Drive, day.Search(modes: DriveFirst).Best.Legs.First().Option!.Mode);
        Assert.Equal(TravelMode.Transit, day.Search(minimizeCost: true, modes: DriveFirst).Best.Legs.First().Option!.Mode);
    }

    [Fact]
    public void Your_own_car_is_used_for_every_leg_or_not_at_all()
    {
        // Driving would save 50 minutes on the first leg and cost time on the second
        var result = new TestDay().Stop().Stop(isFinal: true)
            .Travel(0, 1, drive: 10, transit: 60).Travel(1, 2, drive: 20, transit: 10).Search(modes: DriveFirst);

        Assert.Equal("drive 09:00-09:10 to 0, drive 09:20-09:40 to 1", TestDay.Describe(result.Best));
    }

    [Fact]
    public void A_ride_service_can_be_mixed_with_transit_and_needs_a_pickup()
    {
        var day = new TestDay { DriveWith = DriveWith.RideService, Options = new PlannerOptions() }.Stop().Stop(isFinal: true)
            .Travel(0, 1, drive: 10, transit: 90).Travel(1, 2, drive: 20, transit: 10);

        var best = day.Search(modes: TransitFirst).Best;

        Assert.Equal("drive 09:05-09:15 to 0, transit 09:25-09:35 to 1", TestDay.Describe(best));

        // $2.55, 5 km at $1.75 and 10 minutes at $0.35, then a fare
        Assert.Equal(14.80 + 3.30, best.Cost, 0.001);
    }

    [Fact]
    public void A_ride_service_has_a_minimum_price() =>
        Assert.Equal(8, new CostModel(new PlannerOptions()).RideService(meters: 1000, minutes: 3));

    [Fact]
    public void Alternatives_never_make_anyone_late()
    {
        // Walking is free, but too slow for the window
        var result = new TestDay { Options = new PlannerOptions() }.Stop(close: "09:15").Travel(0, 1, walk: 20, transit: 10)
            .Search(modes: TransitFirst);

        Assert.Equal(0, result.Best.LateMinutes);
        Assert.Null(result.Cheaper);
    }

    [Fact]
    public void Nobody_is_asked_to_walk_for_more_than_half_an_hour_to_save_a_fare()
    {
        TestDay Day(int walk) => new TestDay { Options = new PlannerOptions() }.Stop().Travel(0, 1, walk: walk, transit: 10);

        Assert.Equal("walk 09:00-09:30 to 0", TestDay.Describe(Day(30).Search(modes: TransitFirst).Cheaper!));
        Assert.Null(Day(31).Search(modes: TransitFirst).Cheaper);
    }

    [Fact]
    public void One_fare_pays_for_every_ride_within_two_hours()
    {
        var costs = new CostModel(new PlannerOptions());

        var (first, fareUntil) = costs.Transit(Rides("T1", "09:00", "T2", "10:59"), fareUntil: null);
        var (second, _) = costs.Transit(Rides("T3", "11:00"), fareUntil);
        var (third, laterFareUntil) = costs.Transit(Rides("T4", "11:01", "T5", "13:01"), fareUntil);
        var (fourth, _) = costs.Transit(Rides("T6", "11:00", "T7", "11:30"), fareUntil);

        Assert.Equal((3.30, 0, 3.30, 3.30), (first, second, third, fourth));
        Assert.Equal("13:01", TestDay.Clock.Format(laterFareUntil!.Value));
    }

    [Fact]
    public async Task Minimizing_transfers_prefers_a_direct_trip_that_is_a_little_slower()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 09:00, B 09:10").AddTrip("T2", "B 09:10, C 09:20").AddTrip("direct", "A 09:00, C 09:30");
        var transit = await new TransitTravelTimeProvider(new RaptorRouter(network.Build()))
            .PrepareAsync([network.Stops["A"], network.Stops["C"]], TestContext.Current.CancellationToken);
        var day = new TestDay().Stop();

        Schedule Best(bool minimizeTransfers) => PlanSearch.Run(
            day.Problem, day.Times with { Transit = transit }, new SearchPreferences(TransitFirst, minimizeTransfers, false), TestDay.Clock, day.Options).Best;

        Assert.Equal(("09:20", 1), (TestDay.Clock.Format(Best(false).Last!.Arrive), Best(false).Last!.Option!.Transfers));
        Assert.Equal(("09:30", 0), (TestDay.Clock.Format(Best(true).Last!.Arrive), Best(true).Last!.Option!.Transfers));
    }

    /// <param name="rides">A name and a time of departure for each ride.</param>
    private static TravelOption Rides(params string[] rides)
    {
        var place = new Place(null, null, 43.65, -79.38);
        Leg[] legs = [.. rides.Chunk(2).Select(ride =>
        {
            var time = TestDay.Clock.ToTime(TestDay.At(ride[1]));
            return new RideLeg(place, place, time, time.AddMinutes(1), new TransitRoute(ride[0], null, null, 3, null, null), null, ride[0], new RidePath(null, 0, 0, 1));
        })];
        return new TravelOption(
            TravelMode.Transit, legs[0].DepartAt, legs[^1].ArriveAt, 0, false, new Journey(legs[0].DepartAt, legs[^1].ArriveAt, legs.Length - 1, legs));
    }
}
