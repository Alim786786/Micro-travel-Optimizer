using System.Globalization;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Realtime;
using TransitRealtime;

namespace Commute.Tests.Transit;

/// <summary>
/// Part of what gtfsrt.ttc.ca really answered on Sunday 2026-12-13 at 14:09, with the same trips from the timetable
/// of that day. The expected results in Fixtures/live were made by a separate program with its own decoder.
/// </summary>
public sealed class RecordedFeedTests
{
    private static readonly DateOnly Sunday = new(2026, 12, 13);

    [Theory]
    [InlineData("surface")]
    [InlineData("subway")]
    public void Matches_what_the_TTC_sent(string feed)
    {
        var (message, time) = ReadFeed(feed);
        var expected = File.ReadLines(PathTo("expected.csv")).Select(line => line.Split(',')).Where(row => row[0] == feed).ToList();
        var timetable = LoadTimetable();

        var match = PredictionMatcher.Match(timetable, TripUpdateReader.Read(message), time);

        Assert.Equal(
            expected.CountBy(row => row[2]).Select(count => $"{count.Key} {count.Value}").Order(),
            match.Outcomes.Select(outcome => $"{outcome.Key} {outcome.Value}").Order());
        Assert.Equal(
            expected.Where(row => row[2] == "Live").Select(row => $"{row[1]}: {row[3]}"),
            match.Trips.Select(trip => $"{trip.TripId}: {string.Join(' ', trip.Delays.Index().Where(d => trip.IsLive[d.Index]).Select(d => $"{d.Index}:{d.Item}"))}"));
        Assert.All(match.Trips, trip => Assert.Equal(Sunday, trip.ServiceDate));
        Assert.All(match.Trips, trip => AssertInOrder(timetable, trip));
    }

    [Fact]
    public void Recognizes_the_bad_subway_trips()
    {
        var (message, time) = ReadFeed("subway");

        var match = PredictionMatcher.Match(LoadTimetable(), TripUpdateReader.Read(message), time);

        // Line 6 with predictions from 12 days earlier, and trains hours from their timetable
        Assert.True(match.Outcomes[TripOutcome.Outdated] > 0 && match.Outcomes[TripOutcome.TooEarly] > 0 && match.Outcomes[TripOutcome.TooLate] > 0);
        Assert.Equal(1.0, match.MatchRate);
    }

    private static void AssertInOrder(Timetable timetable, TripDelay trip)
    {
        var start = timetable.TripFirstStopTime[timetable.TripIndexes[trip.TripId]];
        var times = trip.Delays.Select((delay, position) => timetable.Departures[start + position] + delay).ToList();
        Assert.Equal(times.Order(), times);
    }

    private static (FeedMessage Message, DateTimeOffset Time) ReadFeed(string feed)
    {
        var message = FeedMessage.Parser.ParseFrom(File.ReadAllBytes(PathTo($"{feed}.pb")));
        return (message, DateTimeOffset.FromUnixTimeSeconds((long)message.Header.Timestamp));
    }

    private static string PathTo(string file) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "live", file);

    private static Timetable LoadTimetable()
    {
        var builder = new TimetableBuilder(TestNetwork.Toronto, Sunday, Sunday);
        builder.AddService("sunday", [DayOfWeek.Sunday], Sunday, Sunday);
        var rows = File.ReadLines(PathTo("timetable.csv")).Skip(1).Select(line => line.Split(',')).ToList();
        var calls = rows.ToDictionary(row => row[0], row => row[3].Split(' ').Select(call => call.Split('@')).ToList());
        foreach (var stop in calls.Values.SelectMany(trip => trip).Select(call => call[0]).Distinct())
        {
            builder.AddStop(stop, stop, 43.65, -79.38);
        }

        foreach (var route in rows.Select(row => row[1]).Distinct())
        {
            builder.AddRoute(new TransitRoute(route, route, null, Type: 3, Color: null, TextColor: null));
        }

        foreach (var row in rows)
        {
            builder.AddTrip(row[0], row[1], "sunday", headsign: null);
            var number = int.Parse(row[2], CultureInfo.InvariantCulture);
            foreach (var call in calls[row[0]])
            {
                var time = int.Parse(call[1], CultureInfo.InvariantCulture);
                builder.AddStopTime(row[0], call[0], time, time, number: number++);
            }
        }

        return builder.Build();
    }
}
