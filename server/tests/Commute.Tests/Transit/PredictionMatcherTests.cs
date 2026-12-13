using System.Globalization;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Tests.Transit;

/// <summary>Made-up predictions, for a trip on Wednesday 2026-12-09 unless a test says otherwise.</summary>
public sealed class PredictionMatcherTests
{
    private static readonly TestNetwork Network = new TestNetwork().FarApart("A", "B", "C", "D", "E")
        .AddTrip("T", "A 08:00, B 08:10, C 08:20, D 08:30, E 08:40");

    [Theory]

    // Each prediction is a stop number and time. What follows is the delay in minutes, with a * when it is live
    [InlineData("07:50", "1 08:00, 2 08:10, 3 08:20", "0* 0* 0* 0 0")]
    [InlineData("07:50", "1 08:03, 2 08:12", "3* 2* 2 2 2")]
    [InlineData("07:50", "1 07:58, 2 08:07", "-2* -3* 0 0 0")] // After the last prediction an early bus waits
    [InlineData("08:12", "3 08:25", "5 2 5* 5 5")] // It has left A and B, so those are before 08:12
    [InlineData("08:08", "3 08:15, 4 08:26", "-5 -5 -5* -4* 0")] // It went by B early
    [InlineData("08:12", "3 08:25, 5 08:50", "5 2 5* 5 10*")]
    [InlineData("08:12", "3 08:25, 5 08:41", "5 2 5* 5 1*")]
    [InlineData("08:12", "3 08:30, 5 08:37", "10 2 10* 7 -3*")] // D can't be later than E
    [InlineData("08:12", "3 08:33, 4 08:34, 5 08:41", "12 2 13* 4* 1*")]
    [InlineData("08:09", "2 -, 3 08:25", "5 5 5* 5 5")] // B is still to come, but without a prediction
    [InlineData("08:12", "3 08:25 X, 4 08:31", "1 1 1 1* 1")] // C is on a detour
    [InlineData("08:12", "3 08:25, 3 08:26", "6 2 6* 6 6")]
    [InlineData("08:12", "3 08:25, 9 08:26", "5 2 5* 5 5")]
    [InlineData("08:12", "2 08:08, 3 08:17", "-2 -2* -3* 0 0")] // Due at B for 4 minutes, but not there yet
    public void Concludes_a_delay_for_every_stop(string now, string stops, string expected)
    {
        var match = Match(now, Predict(stops));

        var trip = Assert.Single(match.Trips);
        Assert.Equal(("T", new DateOnly(2026, 12, 9)), (trip.TripId, trip.ServiceDate));
        Assert.Equal(expected, string.Join(' ', trip.Delays.Zip(trip.IsLive, (delay, isLive) =>
            string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(delay / 60.0):0}{(isLive ? "*" : "")}"))));
        Assert.Equal([KeyValuePair.Create(TripOutcome.Live, 1)], match.Outcomes);
    }

    [Theory]
    [InlineData("07:30", "1 07:49", TripOutcome.TooEarly)]
    [InlineData("07:30", "1 07:50", TripOutcome.Live)]
    [InlineData("09:00", "3 09:21", TripOutcome.TooLate)]
    [InlineData("09:00", "3 09:20", TripOutcome.Live)]
    [InlineData("08:12", "3 08:11, 5 08:29", TripOutcome.Live)] // Only the first prediction counts
    [InlineData("08:12", "2 08:06, 3 08:20", TripOutcome.Outdated)]
    [InlineData("08:12", "2 08:09, 3 08:10", TripOutcome.Outdated)] // All of it has passed
    [InlineData("08:12", "2 08:09, 3 08:11", TripOutcome.Live)] // It can be standing at C
    [InlineData("06:30", "1 08:00, 2 08:10", TripOutcome.TooFarAhead)]
    [InlineData("08:12", "3 -, 4 -", TripOutcome.NoPrediction)]
    [InlineData("08:12", "3 08:20 X", TripOutcome.NoPrediction)]
    [InlineData("08:12", "", TripOutcome.NoPrediction)]
    public void Keeps_the_timetable_when_a_prediction_makes_no_sense(string now, string stops, TripOutcome expected)
    {
        var match = Match(now, Predict(stops));

        Assert.Equal([KeyValuePair.Create(expected, 1)], match.Outcomes);
        Assert.Equal(expected == TripOutcome.Live ? 1 : 0, match.Trips.Count);
    }

    [Fact]
    public void Counts_trips_it_has_no_use_for()
    {
        var network = new TestNetwork().FarApart("A", "B").Service("saturday", DayOfWeek.Saturday)
            .AddTrip("T", "A 08:00, B 08:10").AddTrip("weekend", "A 08:00, B 08:10", "saturday");
        PredictedTrip trip = new("T", PredictedTripStatus.Scheduled, null, [new PredictedStop(1, "A", At("08:02"), null)]);

        var match = PredictionMatcher.Match(
            network.Build(),
            [
                trip, trip,
                trip with { TripId = "weekend" },
                trip with { TripId = "?" },
                trip with { TripId = "-1", Status = PredictedTripStatus.Added },
                trip with { TripId = "-2", Status = PredictedTripStatus.Cancelled },
            ],
            At("07:55"));

        Assert.Single(match.Trips);
        Assert.Equal(
            "Live 1, Added 2, Unknown 1, NotRunning 1, Duplicate 1",
            string.Join(", ", match.Outcomes.Select(outcome => $"{outcome.Key} {outcome.Value}")));
        Assert.Equal(0.5, match.MatchRate);
    }

    [Fact]
    public void Finds_the_service_date_of_a_trip_after_midnight()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("night", "A 25:00, B 25:10").AddTrip("late", "A 23:50, B 24:20");
        var timetable = network.Build();

        // 00:55 and 23:55 on Wednesday: the trip of Tuesday's service, and tomorrow's isn't running yet
        Assert.Equal(new DateOnly(2026, 12, 8), DateOf("night", "00:55", "01:05"));
        Assert.Equal(new DateOnly(2026, 12, 9), DateOf("late", "23:40", "23:55"));
        Assert.Equal(new DateOnly(2026, 12, 8), DateOf("late", "00:01", "00:22", stop: 2, stopId: "B"));

        DateOnly DateOf(string trip, string now, string time, int stop = 1, string stopId = "A") => Assert.Single(PredictionMatcher.Match(
            timetable, [new(trip, PredictedTripStatus.Scheduled, null, [new PredictedStop(stop, stopId, At(time), null)])], At(now)).Trips).ServiceDate;
    }

    [Theory]
    [InlineData("01:59:00-04:00", "02:05:00-04:00", 5)] // Before the clocks go back, and after
    [InlineData("01:55:00-05:00", "02:05:00-05:00", 5)]
    public void Knows_about_the_night_the_clocks_change(string now, string time, int minutesLate)
    {
        // GTFS counts from noon minus 12 hours, which is 01:00 summer time on this day
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T", now.EndsWith("-04:00", StringComparison.Ordinal) ? "A 01:00, B 03:00" : "A 02:00, B 03:00");

        var match = PredictionMatcher.Match(
            network.Build(),
            [new("T", PredictedTripStatus.Scheduled, null, [new PredictedStop(1, "A", On(time), null)])],
            On(now));

        Assert.Equal((new DateOnly(2026, 11, 1), minutesLate * 60), (match.Trips[0].ServiceDate, match.Trips[0].Delays[0]));

        static DateTimeOffset On(string text) => DateTimeOffset.Parse($"2026-11-01T{text}", CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData("07:30", null, "2026-12-09")]
    [InlineData("08:50", null, "2026-12-09")]
    [InlineData("23:30", null, "2026-12-10")]
    [InlineData("23:30", "2026-12-09", "2026-12-09")]
    public void Cancels_the_run_that_is_closest_or_on_the_given_date(string now, string? given, string expected)
    {
        var date = given is null ? (DateOnly?)null : DateOnly.Parse(given, CultureInfo.InvariantCulture);

        var match = Match(now, new PredictedTrip("T", PredictedTripStatus.Cancelled, date, []));

        Assert.Equal(TripDelay.Cancelled("T", DateOnly.Parse(expected, CultureInfo.InvariantCulture)), match.Trips[0], (a, b) =>
            (a.TripId, a.ServiceDate, a.IsCancelled) == (b.TripId, b.ServiceDate, b.IsCancelled));
    }

    [Fact]
    public void Tells_a_loop_route_apart_by_stop_number()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("loop", "A 08:00, B 08:10, A 08:20, B 08:30");

        var match = PredictionMatcher.Match(
            network.Build(), [new("loop", PredictedTripStatus.Scheduled, null, [new PredictedStop(3, "A", At("08:26"), null)])], At("08:15"));

        Assert.Equal([false, false, true, false], match.Trips[0].IsLive);
        Assert.Equal([360, 360], match.Trips[0].Delays[2..]);
    }

    private static MatchedFeed Match(string now, PredictedTrip prediction) => PredictionMatcher.Match(Network.Build(), [prediction], At(now));

    /// <param name="stops">For example "2 08:05, 3 08:10 X, 4 -": X for another stop than planned and - for no prediction.</param>
    private static PredictedTrip Predict(string stops) => new("T", PredictedTripStatus.Scheduled, null,
    [
        .. stops.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(stop =>
        {
            var parts = stop.Split(' ');
            var number = int.Parse(parts[0], CultureInfo.InvariantCulture);
            var id = parts.Length > 2 ? parts[2] : ((char)('A' + number - 1)).ToString();
            return new PredictedStop(number, id, parts[1] == "-" ? null : At(parts[1]), null);
        }),
    ]);

    private static DateTimeOffset At(string time) =>
        new(DateTime.Parse($"2026-12-09T{time}", CultureInfo.InvariantCulture), TimeSpan.FromHours(-5));
}
