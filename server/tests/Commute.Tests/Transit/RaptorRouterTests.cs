using System.Globalization;
using Commute.Core.Transit;

namespace Commute.Tests.Transit;

/// <summary>Networks small enough to see the right answer. 2026-12-09 is a Wednesday.</summary>
public sealed class RaptorRouterTests
{
    private const string EightOClock = "2026-12-09T08:00";

    [Fact]
    public void Takes_the_next_direct_trip()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("early", "A 07:55, B 08:05, C 08:15")
            .AddTrip("next", "A 08:10, B 08:20, C 08:30")
            .AddTrip("later", "A 08:20, B 08:30, C 08:40");

        Assert.Equal(["next A 08:10-C 08:30"], network.Find("A", "C", EightOClock));
        Assert.Equal(["next A 08:10-C 08:30"], network.Find("A", "C", "2026-12-09T08:10"));
        Assert.Equal(["later A 08:20-C 08:40"], network.Find("A", "C", "2026-12-09T08:11"));
        Assert.Empty(network.Find("C", "A", EightOClock));
    }

    [Fact]
    public void A_journey_says_where_and_how_to_travel()
    {
        var timetable = new TestNetwork().Stop("A", 0).Stop("B", 5000).AddTrip("T", "A 08:10, B 08:30").Build();
        var eightOClock = new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.FromHours(-5));

        var journey = Assert.Single(new RaptorRouter(timetable).FindJourneys(TestNetwork.North(-135), TestNetwork.North(5270), eightOClock));

        // 135 m is 175.5 m along streets and takes 130 s; the walk ends when the trip leaves, not at 08:02
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 8, 7, 50, TimeSpan.FromHours(-5)), journey.DepartAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 8, 34, 20, TimeSpan.FromHours(-5)), journey.ArriveAt);
        Assert.Equal(TimeSpan.FromHours(-5), journey.ArriveAt.Offset);
        Assert.Equal(0, journey.Transfers);

        Assert.Equal(3, journey.Legs.Count);
        var access = Assert.IsType<WalkLeg>(journey.Legs[0]);
        var ride = Assert.IsType<RideLeg>(journey.Legs[1]);
        var egress = Assert.IsType<WalkLeg>(journey.Legs[2]);

        Assert.Equal((null, "A"), (access.From.StopId, access.To.StopId));
        Assert.Equal(TestNetwork.North(-135), new GeoPoint(access.From.Lat, access.From.Lon));
        Assert.Equal(175.5, access.DistanceMeters, tolerance: 0.1);
        Assert.Equal(ride.DepartAt, access.ArriveAt);

        Assert.Equal(("A", "A Street", "B", "B Street"), (ride.From.StopId, ride.From.Name, ride.To.StopId, ride.To.Name));
        Assert.Equal(("T", "to B", "T"), (ride.Route.ShortName, ride.Headsign, ride.TripId));
        Assert.Equal(("B", null), (egress.From.StopId, egress.To.StopId));
    }

    [Fact]
    public void Transfers_once()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("missed", "B 08:09, C 08:19")
            .AddTrip("T2", "B 08:10, C 08:20");

        Assert.Equal(["T1 A 08:00-B 08:10, T2 B 08:10-C 08:20"], network.Find("A", "C", EightOClock));
    }

    [Fact]
    public void Returns_a_faster_transfer_and_the_slower_direct_trip()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("local", "A 08:00, B 08:30, C 09:00")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("T2", "B 08:15, C 08:25");

        Assert.Equal(["T1 A 08:00-B 08:10, T2 B 08:15-C 08:25", "local A 08:00-C 09:00"], network.Find("A", "C", EightOClock));
    }

    [Fact]
    public void Leaves_out_a_transfer_that_is_not_faster()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("direct", "A 08:00, C 08:25")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("T2", "B 08:15, C 08:25");

        Assert.Equal(["direct A 08:00-C 08:25"], network.Find("A", "C", EightOClock));
    }

    [Fact]
    public void Walks_between_two_rides()
    {
        var network = new TestNetwork().FarApart("A", "B", "C", "D")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("missed", "C 08:14, D 08:20")
            .AddTrip("T2", "C 08:15, D 08:21")
            .Footpath("B", "C", minutes: 5);

        Assert.Equal(["T1 A 08:00-B 08:10, walk 08:10-08:15, T2 C 08:15-D 08:21"], network.Find("A", "D", EightOClock));
    }

    [Fact]
    public void Does_not_chain_footpaths()
    {
        var network = new TestNetwork().FarApart("A", "B", "C", "D", "E")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("T2", "D 08:30, E 08:40")
            .Footpath("B", "C", minutes: 5)
            .Footpath("C", "D", minutes: 5);

        Assert.Empty(network.Find("A", "E", EightOClock));
    }

    [Fact]
    public void A_walk_to_a_stop_does_not_hide_a_later_ride_to_it()
    {
        // C is reached first by walking from B (08:12), but then you can't walk on to D. Riding there (08:14) can.
        var network = new TestNetwork().FarApart("A", "B", "C", "D", "E")
            .AddTrip("T1", "A 08:00, B 08:10, C 08:14")
            .AddTrip("T2", "D 08:20, E 08:30")
            .Footpath("B", "C", minutes: 2)
            .Footpath("C", "D", minutes: 5);

        Assert.Equal(["T1 A 08:00-C 08:14, walk 08:14-08:19, T2 D 08:20-E 08:30"], network.Find("A", "E", EightOClock));
    }

    [Fact]
    public void Nor_does_walking_to_it_from_the_start()
    {
        // B is within walking distance of A, but the destination is only near C, a footpath further
        var network = new TestNetwork().Stop("A", 0).Stop("B", 700).Stop("C", 5000).Stop("D", 20_000)
            .AddTrip("T1", "A 08:00, B 08:15")
            .AddTrip("T2", "C 08:20, D 08:30")
            .Footpath("B", "C", minutes: 5);

        Assert.Equal(["T1 A 08:00-B 08:15, walk 08:15-08:20, T2 C 08:20-D 08:30"], network.Find("A", "D", EightOClock));
    }

    [Fact]
    public void Overtaking_trips_are_both_considered()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("slow", "A 08:00, B 08:20, C 08:40")
            .AddTrip("express", "A 08:05, B 08:10, C 08:15");

        Assert.Equal(["express A 08:05-C 08:15"], network.Find("A", "C", EightOClock));
        Assert.Equal(["slow B 08:20-C 08:40"], network.Find("B", "C", "2026-12-09T08:11"));
    }

    [Fact]
    public void Changes_to_an_earlier_trip_of_the_same_pattern_further_on()
    {
        // The local from A can only catch T2, but the express gets to B in time for T1
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 07:55, B 08:10, C 08:20")
            .AddTrip("T2", "A 08:05, B 08:20, C 08:30")
            .AddTrip("express", "A 08:01, B 08:09");

        Assert.Equal(["express A 08:01-B 08:09, T1 B 08:10-C 08:20", "T2 A 08:05-C 08:30"], network.Find("A", "C", EightOClock));
    }

    [Fact]
    public void Respects_pick_up_and_drop_off_rules()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("no-boarding", "A 08:00 drop-only, B 08:10, C 08:20")
            .AddTrip("no-alighting", "A 08:05, B 08:15, C 08:25 pick-up-only")
            .AddTrip("regular", "A 08:10, B 08:20, C 08:30");

        Assert.Equal(["regular A 08:10-C 08:30"], network.Find("A", "C", EightOClock));
        Assert.Equal(["no-alighting A 08:05-B 08:15"], network.Find("A", "B", EightOClock));
    }

    [Fact]
    public void Handles_a_trip_that_passes_a_stop_twice()
    {
        var network = new TestNetwork().FarApart("A", "B", "C", "D")
            .AddTrip("loop", "A 08:00, B 08:10, C 08:20, B 08:30, D 08:40")
            .AddTrip("T2", "C 08:21, A 08:30");

        Assert.Equal(["loop B 08:10-D 08:40"], network.Find("B", "D", EightOClock));
        Assert.Equal(["loop B 08:30-D 08:40"], network.Find("B", "D", "2026-12-09T08:15"));
        Assert.Equal(["loop A 08:00-B 08:10"], network.Find("A", "B", EightOClock));
        Assert.Equal(["loop B 08:10-C 08:20, T2 C 08:21-A 08:30"], network.Find("B", "A", EightOClock));
    }

    [Fact]
    public void Follows_a_trip_past_midnight()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("T1", "A 23:50, B 24:10")
            .AddTrip("T2", "B 24:15, C 24:30");

        Assert.Equal(["T1 A 23:50-B 00:10, T2 B 00:15-C 00:30"], network.Find("A", "C", "2026-12-09T23:45"));
    }

    [Fact]
    public void After_midnight_still_sees_the_trips_of_the_previous_service_day()
    {
        var network = new TestNetwork().FarApart("A", "B")
            .Service("tuesday", DayOfWeek.Tuesday)
            .AddTrip("night", "A 25:30, B 25:50", "tuesday");

        Assert.Equal(["night A 01:30-B 01:50"], network.Find("A", "B", "2026-12-09T01:00"));

        // Nothing runs at 01:30 on Tuesday itself: that would be Monday's service
        Assert.Empty(network.Find("A", "B", "2026-12-08T01:00"));
    }

    [Fact]
    public void Before_midnight_already_sees_the_trips_of_the_next_service_day()
    {
        var network = new TestNetwork().FarApart("A", "B")
            .Service("thursday", DayOfWeek.Thursday)
            .AddTrip("first", "A 00:05, B 00:20", "thursday");

        Assert.Equal(["first A 00:05-B 00:20"], network.Find("A", "B", "2026-12-09T23:50"));
        Assert.Empty(network.Find("A", "B", "2026-12-08T23:50"));
    }

    [Fact]
    public void Respects_calendar_exceptions()
    {
        var network = new TestNetwork().FarApart("A", "B")
            .Service("weekday", DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday)
            .Exception("weekday", new DateOnly(2026, 12, 25), added: false)
            .Exception("holiday", new DateOnly(2026, 12, 25), added: true)
            .AddTrip("regular", "A 08:10, B 08:20", "weekday")
            .AddTrip("special", "A 08:15, B 08:25", "holiday");

        Assert.Equal(["regular A 08:10-B 08:20"], network.Find("A", "B", "2026-12-24T08:00"));
        Assert.Equal(["special A 08:15-B 08:25"], network.Find("A", "B", "2026-12-25T08:00"));
        Assert.Empty(network.Find("A", "B", "2026-12-26T08:00"));
    }

    [Fact]
    public void Service_times_are_right_when_the_clocks_change()
    {
        // On 1 November 2026 it is 01:30 twice. GTFS counts from noon minus 12 hours, which is the first 01:00.
        var network = new TestNetwork().FarApart("A", "B")
            .AddTrip("night", "A 01:30, B 03:30")
            .AddTrip("morning", "A 08:00, B 08:30");

        Assert.Equal(["morning A 08:00-B 08:30"], network.Find("A", "B", "2026-11-01T07:00"));

        var timetable = network.Build();
        Assert.True(timetable.TryFromLocal(new DateTime(2026, 11, 1, 0, 30, 0), out var halfPastMidnight));
        var night = Assert.Single(new RaptorRouter(timetable).FindJourneys(network.Stops["A"], network.Stops["B"], halfPastMidnight));
        Assert.Equal("2026-11-01T01:30:00-05:00", night.DepartAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        Assert.Equal("2026-11-01T03:30:00-05:00", night.ArriveAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Walking_wins_over_waiting()
    {
        var network = new TestNetwork().Stop("A", 0).Stop("B", 1350)
            .AddTrip("slow", "A 08:20, B 08:25")
            .AddTrip("fast", "A 09:00, B 09:05");

        // 1350 m takes 1300 s
        Assert.Equal(["walk 08:00-08:21"], network.Find("A", "B", EightOClock));
        Assert.Equal(["fast A 09:00-B 09:05"], network.Find("A", "B", "2026-12-09T08:50"));
    }

    [Fact]
    public void Walking_is_an_alternative_to_a_faster_journey_with_transfers()
    {
        var network = new TestNetwork().FarApart("X").Stop("A", 20_000).Stop("B", 21_350)
            .AddTrip("T1", "A 08:00, X 08:05")
            .AddTrip("T2", "X 08:05, B 08:10");

        Assert.Equal(["T1 A 08:00-X 08:05, T2 X 08:05-B 08:10", "walk 08:00-08:21"], network.Find("A", "B", EightOClock));
    }

    [Fact]
    public void Walking_far_is_not_offered()
    {
        var network = new TestNetwork();

        Assert.Single(network.Find(TestNetwork.North(0), TestNetwork.North(1999), EightOClock));
        Assert.Empty(network.Find(TestNetwork.North(0), TestNetwork.North(2001), EightOClock));
        Assert.Equal(["walk 08:00-08:00"], network.Find(TestNetwork.North(0), TestNetwork.North(0), EightOClock));
    }

    [Fact]
    public void Stops_further_than_800_metres_are_out_of_reach()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T", "A 08:20, B 08:30");

        Assert.Single(network.Find(TestNetwork.North(-799), network.Stops["B"], EightOClock));
        Assert.Empty(network.Find(TestNetwork.North(-801), network.Stops["B"], EightOClock));
        Assert.Empty(network.Find(network.Stops["A"], TestNetwork.North(5801), EightOClock));
    }

    [Fact]
    public void Uses_at_most_five_rides()
    {
        var network = new TestNetwork().FarApart("A", "B", "C", "D", "E", "F", "G")
            .AddTrip("T1", "A 08:00, B 08:10")
            .AddTrip("T2", "B 08:10, C 08:20")
            .AddTrip("T3", "C 08:20, D 08:30")
            .AddTrip("T4", "D 08:30, E 08:40")
            .AddTrip("T5", "E 08:40, F 08:50")
            .AddTrip("T6", "F 08:50, G 09:00");

        Assert.Single(network.Find("A", "F", EightOClock));
        Assert.Empty(network.Find("A", "G", EightOClock));
        Assert.Single(network.Find("A", "G", EightOClock, new RaptorOptions { MaxRides = 6 }));
    }

    [Fact]
    public void Gives_up_after_twelve_hours()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T", "A 19:00, B 20:00");

        Assert.Single(network.Find("A", "B", EightOClock));
        Assert.Empty(network.Find("A", "B", "2026-12-09T07:59"));
    }

    [Theory]
    [InlineData("2026-09-30T23:59", false)]
    [InlineData("2026-10-01T00:00", true)]
    [InlineData("2026-12-31T23:59", true)]
    [InlineData("2027-01-01T01:30", true)]
    [InlineData("2027-01-01T01:31", false)]
    public void The_timetable_covers_the_night_after_its_last_date(string local, bool expected)
    {
        var timetable = new TestNetwork().FarApart("A", "B").AddTrip("T", "A 25:00, B 25:30").Build();

        Assert.True(timetable.TryFromLocal(DateTime.Parse(local, CultureInfo.InvariantCulture), out var time));
        Assert.Equal(expected, timetable.Covers(time));
    }

    [Fact]
    public void Local_times_that_are_skipped_or_repeated_are_recognised()
    {
        var timetable = new TestNetwork().Build();

        Assert.False(timetable.TryFromLocal(new DateTime(2026, 3, 8, 2, 30, 0), out _));
        Assert.True(timetable.TryFromLocal(new DateTime(2026, 11, 1, 1, 30, 0), out var repeated));
        Assert.Equal(TimeSpan.FromHours(-4), repeated.Offset);
    }

    [Fact]
    public async Task One_router_can_serve_many_threads()
    {
        var network = new TestNetwork().FarApart("A", "B", "C");
        for (var i = 0; i < 100; i++)
        {
            network.AddTrip($"T{i}", $"A {8 + (i / 60):00}:{i % 60:00}, B {9 + (i / 60):00}:{i % 60:00}");
            network.AddTrip($"U{i}", $"B {9 + (i / 60):00}:{i % 60:00}, C {10 + (i / 60):00}:{i % 60:00}");
        }

        var timetable = network.Build();
        var router = new RaptorRouter(timetable);
        Assert.True(timetable.TryFromLocal(new DateTime(2026, 12, 9, 8, 0, 0), out var start));

        await Parallel.ForAsync(0, 2000, TestContext.Current.CancellationToken, (i, _) =>
        {
            var journey = Assert.Single(router.FindJourneys(network.Stops["A"], network.Stops["C"], start.AddMinutes(i % 100)));
            Assert.Equal(start.AddMinutes((i % 100) + 120), journey.ArriveAt);
            return ValueTask.CompletedTask;
        });
    }
}
