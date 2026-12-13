using Commute.Core.Transit;

namespace Commute.Tests.Transit;

public sealed class TimetableBuilderTests
{
    [Fact]
    public void Trips_with_the_same_stops_form_one_pattern_in_order_of_departure()
    {
        var timetable = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("second", "A 09:00, B 09:10")
            .AddTrip("first", "A 08:00, B 08:10")
            .AddTrip("other-stops", "A 08:00, B 08:10, C 08:20")
            .Build();

        Assert.Equal([["first", "second"], ["other-stops"]], PatternTripIds(timetable));
        Assert.Equal(7, timetable.StopTimeCount);
    }

    [Fact]
    public void Trips_that_board_or_run_on_other_days_are_in_separate_patterns()
    {
        var timetable = new TestNetwork().FarApart("A", "B", "C")
            .Service("weekend", DayOfWeek.Saturday, DayOfWeek.Sunday)
            .AddTrip("normal", "A 08:00, B 08:10, C 08:20")
            .AddTrip("drop-only", "A 09:00, B 09:10 drop-only, C 09:20")
            .AddTrip("weekend", "A 10:00, B 10:10, C 10:20", "weekend")
            .Build();

        Assert.Equal(3, timetable.PatternCount);
    }

    [Fact]
    public void A_pattern_is_split_when_trips_overtake()
    {
        var timetable = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("slow", "A 08:00, B 08:20, C 08:40")
            .AddTrip("express", "A 08:05, B 08:10, C 08:15")
            .AddTrip("next-slow", "A 08:30, B 08:50, C 09:10")
            .AddTrip("next-express", "A 08:35, B 08:40, C 08:45")
            .Build();

        // The fourth overtakes the third, but not the second
        Assert.Equal([["slow", "next-slow"], ["express", "next-express"]], PatternTripIds(timetable));
    }

    [Fact]
    public void Trips_at_the_same_time_stay_together()
    {
        var timetable = new TestNetwork().FarApart("A", "B")
            .AddTrip("one", "A 08:00, B 08:10")
            .AddTrip("copy", "A 08:00, B 08:10")
            .AddTrip("catches-up", "A 08:05, B 08:10")
            .Build();

        Assert.Equal(1, timetable.PatternCount);
    }

    [Fact]
    public void Blank_times_are_spread_evenly()
    {
        var timetable = new TestNetwork().FarApart("A", "B", "C", "D", "E")
            .AddTrip("T", "A 08:00-08:03, B -, C -, D 08:15, E 08:20")
            .Build();

        Assert.Equal([0, 7, 11, 15, 20], timetable.Arrivals.Select(seconds => (seconds - (8 * 3600)) / 60));
        Assert.Equal([3, 7, 11, 15, 20], timetable.Departures.Select(seconds => (seconds - (8 * 3600)) / 60));
    }

    [Fact]
    public void Finds_stops_by_the_number_the_feed_gives_them()
    {
        var builder = new TestNetwork().FarApart("A", "B", "C").AddTrip("usual", "A 08:00, B 08:10, C 08:20").CreateBuilder();
        builder.AddRoute(new TransitRoute("R", "R", null, Type: 3, Color: null, TextColor: null));
        builder.AddTrip("from-2", "R", TestNetwork.Daily, headsign: null);
        builder.AddStopTime("from-2", "A", 0, 0, number: 2);
        builder.AddStopTime("from-2", "nowhere", 60, 60, number: 3);
        builder.AddStopTime("from-2", "C", 120, 120, number: 7);
        var timetable = builder.Build();

        Assert.Equal([-1, 0, 1, 2, -1], Positions("usual", 0, 1, 2, 3, 4));
        Assert.Equal([-1, -1, 0, -1, -1, 1, -1], Positions("from-2", 0, 1, 2, 3, 4, 7, 8));
        Assert.Single(timetable.StopNumbers);

        int[] Positions(string trip, params int[] numbers) =>
            [.. numbers.Select(number => timetable.FindPosition(timetable.TripIndexes[trip], number))];
    }

    [Theory]
    [InlineData("A 08:00")]
    [InlineData("A -, B 08:10")]
    [InlineData("A 08:00, B -")]
    [InlineData("A 08:00, B 07:50")]
    [InlineData("A 08:00-07:55, B 08:10")]
    public void Trips_nobody_can_ride_are_skipped(string calls)
    {
        var builder = new TestNetwork().FarApart("A", "B").AddTrip("bad", calls).AddTrip("good", "A 08:00, B 08:10").CreateBuilder();

        var timetable = builder.Build();

        Assert.Equal(1, builder.SkippedTrips);
        Assert.Equal([["good"]], PatternTripIds(timetable));
    }

    [Fact]
    public void A_stop_without_a_position_is_passed()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T", "A 08:00, NOWHERE 08:05, B 08:10").Footpath("A", "NOWHERE", 1);

        Assert.Equal(["T A 08:00-B 08:10"], network.Find("A", "B", "2026-12-09T08:00"));
    }

    [Fact]
    public void Stop_times_of_a_trip_must_be_together()
    {
        var builder = new TestNetwork().FarApart("A", "B").AddTrip("T", "A 08:00, B 08:10").AddTrip("U", "A 08:00, B 08:10").CreateBuilder();

        Assert.Throws<InvalidOperationException>(() => builder.AddStopTime("T", "A", 0, 0));
    }

    [Fact]
    public void An_empty_timetable_works() =>
        Assert.Empty(new TestNetwork().FarApart("A", "B").Find("A", "B", "2026-12-09T08:00"));

    private static string[][] PatternTripIds(Timetable timetable) =>
        [.. timetable.Patterns.Select(pattern => timetable.PatternTrips.AsSpan(pattern.FirstTrip, pattern.TripCount).ToArray()
            .Select(trip => timetable.Trips[trip].Id).ToArray())];
}
