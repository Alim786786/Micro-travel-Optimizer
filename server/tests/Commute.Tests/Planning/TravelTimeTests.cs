using System.Globalization;
using Commute.Core.Contracts;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Tests.Transit;

namespace Commute.Tests.Planning;

public sealed class TravelTimeTests
{
    private static readonly GeoPoint Downtown = new(43.6532, -79.3832);
    private static readonly GeoPoint Donlands = new(43.6789, -79.3456);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Straight_line_estimates_put_driving_before_transit_before_walking()
    {
        var (walk, drive) = await StreetTimesAsync(Downtown, Donlands);
        var transit = await new TransitTravelTimeProvider(router: null).PrepareAsync([Downtown, Donlands], CancellationToken);

        foreach (var (from, to) in new[] { (0, 1), (1, 0) })
        {
            var minutes = new[] { drive, transit, walk }.Select(times => Minutes(Assert.Single(times.Find(from, to, Noon)))).ToArray();
            Assert.Equal(minutes.Order(), minutes);
            Assert.True(minutes[0] > 5);
        }

        Assert.True(Assert.Single(transit.Find(0, 1, Noon)).IsEstimated);
    }

    [Fact]
    public async Task Staying_at_the_same_place_takes_no_time()
    {
        var (walk, drive) = await StreetTimesAsync(Downtown, Downtown);

        Assert.Equal((0, 0), (Minutes(Assert.Single(walk.Find(0, 1, Noon))), Minutes(Assert.Single(drive.Find(0, 1, Noon)))));
    }

    [Fact]
    public async Task Nobody_walks_for_more_than_three_hours()
    {
        var (walk, _) = await StreetTimesAsync(Downtown, new GeoPoint(43.8, -79.3832));

        Assert.Empty(walk.Find(0, 1, Noon));
    }

    [Theory]
    [InlineData("2026-12-16T03:00", 1)] // Wednesday
    [InlineData("2026-12-16T07:00", 1.6)]
    [InlineData("2026-12-16T10:00", 1.3)]
    [InlineData("2026-12-16T18:59", 1.6)]
    [InlineData("2026-12-16T22:00", 1)]
    [InlineData("2026-12-19T08:00", 1.3)] // Saturday
    public void Traffic_depends_on_the_time_of_day(string time, double factor) =>
        Assert.Equal(factor, new DrivingOptions().TrafficFactor(new DateTimeOffset(DateTime.Parse(time, CultureInfo.InvariantCulture), TimeSpan.FromHours(-5))));

    [Fact]
    public async Task Transit_leaves_as_late_as_the_first_ride_allows()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T1", "A 09:10, B 09:30").AddTrip("T2", "A 09:40, B 10:00");
        var times = await TransitTimesAsync(network, network.Stops["A"], network.Stops["B"]);

        Assert.Equal("Transit 09:10-09:30", Describe(times.Find(0, 1, At("09:00"))));
        Assert.Equal("Transit 09:10-09:30", Describe(times.Find(0, 1, At("09:10"))));
        Assert.Equal("Transit 09:40-10:00", Describe(times.Find(0, 1, At("09:11"))));
    }

    [Fact]
    public async Task Transit_searches_again_only_when_the_answer_can_differ()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 09:10, B 09:20").AddTrip("T2", "B 09:25, C 09:40").AddTrip("direct", "A 09:15, C 10:00")
            .AddTrip("T3", "A 09:30, B 09:40").AddTrip("T4", "B 09:45, C 10:05");
        GeoPoint[] points = [network.Stops["A"], network.Stops["C"]];
        var remembered = (TransitTravelTimes)await TransitTimesAsync(network, points);

        for (var time = At("09:00"); time <= At("09:35"); time = time.AddMinutes(1))
        {
            var fresh = await TransitTimesAsync(network, points);
            Assert.Equal(Describe(fresh.Find(0, 1, time)), Describe(remembered.Find(0, 1, time)));
        }

        // From 09:00, 09:11, 09:16, and every minute from 09:31, when nothing is left to find
        Assert.Equal(8, remembered.SearchCount);
    }

    [Fact]
    public async Task Transit_leaves_out_journeys_that_save_a_transfer_but_take_much_longer()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 09:00, B 09:10").AddTrip("T2", "B 09:10, C 09:20").AddTrip("direct", "A 09:05, C 09:51");
        var times = await TransitTimesAsync(network, network.Stops["A"], network.Stops["C"]);

        Assert.Equal("Transit 09:00-09:20", Describe(times.Find(0, 1, At("09:00"))));
    }

    [Fact]
    public async Task Transit_is_estimated_outside_the_dates_of_the_feed()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T1", "A 09:10, B 09:30");
        var times = await TransitTimesAsync(network, network.Stops["A"], network.Stops["B"]);

        // 5 km * 1.3 at 20 km/h, and 5 minutes of waiting
        var option = Assert.Single(times.Find(0, 1, At("09:00").AddMonths(1)));
        Assert.True(option.IsEstimated);
        Assert.Equal(24.5, (option.ArriveAt - option.LeaveAt).TotalMinutes, 0.01);
    }

    private static DateTimeOffset Noon => At("12:00");

    private static DateTimeOffset At(string time) => TestDay.Clock.ToTime(TestDay.At(time));

    private static int Minutes(TravelOption option) => (int)Math.Ceiling((option.ArriveAt - option.LeaveAt).TotalMinutes);

    private static string Describe(IReadOnlyList<TravelOption> options) => string.Join(", ", options.Select(option =>
        FormattableString.Invariant($"{option.Mode} {option.LeaveAt:HH:mm}-{option.ArriveAt:HH:mm}")));

    private static async Task<(ITravelTimes Walk, ITravelTimes Drive)> StreetTimesAsync(params GeoPoint[] points)
    {
        var options = new DrivingOptions();
        var router = new StraightLineStreetRouter(options);
        return (
            await new WalkTravelTimeProvider(router).PrepareAsync(points, CancellationToken),
            await new DriveTravelTimeProvider(router, options).PrepareAsync(points, CancellationToken));
    }

    private static Task<ITravelTimes> TransitTimesAsync(TestNetwork network, params GeoPoint[] points) =>
        new TransitTravelTimeProvider(new RaptorRouter(network.Build())).PrepareAsync(points, CancellationToken);
}
