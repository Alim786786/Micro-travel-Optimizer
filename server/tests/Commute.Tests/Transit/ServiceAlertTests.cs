using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Realtime;
using TransitRealtime;

namespace Commute.Tests.Transit;

public sealed class ServiceAlertTests
{
    // Line 2 with a platform in each direction, where "W" is Warden and "K" is Kennedy, and a bus on the same stops
    private static readonly Timetable Network = Build();

    [Theory]
    [InlineData("V-east", "K-east", "2/W-east 2/W-west 2/K-east 2/K-west", true)]
    [InlineData("W-east", "K-east", "2/W-east 2/W-west 2/K-east 2/K-west", true)]
    [InlineData("K-west", "V-west", "2/W-east 2/W-west 2/K-east 2/K-west", true)]
    [InlineData("V-east", "W-east", "2/W-east 2/W-west 2/K-east 2/K-west", false)] // Trains still go to Warden
    [InlineData("W-west", "V-west", "2/W-east 2/W-west 2/K-east 2/K-west", false)]
    [InlineData("V-east", "K-east", "2/W-east 2/W-west", false)] // The station is closed, but trains pass through it
    [InlineData("V-east", "W-east", "2/W-east 2/W-west", true)]
    [InlineData("W-east", "K-east", "2/W-east 2/W-west", true)]
    [InlineData("V-east", "W-east", "2", true)]
    [InlineData("V-east", "W-east", "1", false)]
    [InlineData("V-east", "W-east", "/W-east", true)]
    [InlineData("V-east", "K-east", "/W-east", false)]
    [InlineData("V-east", "K-east", "9/V-east 9/K-east", false)]
    [InlineData("V-east", "K-east", "2/unknown 9", false)]
    [InlineData("K-west", "V-west", "2/W-east 2/W-west 2/K-east", true)] // The TTC left out a platform
    [InlineData("W-west", "V-west", "/W-east", false)]
    public void Finds_the_rides_that_an_alert_is_about(string from, string to, string places, bool expected)
    {
        var alerts = new AlertIndex(Network, [MakeAlert(places: places)]);

        Assert.Equal(expected, alerts.Find(Ride(from, to)).Count > 0);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("09:00-11:00", true)]
    [InlineData("10:15-11:00", true)] // Begins during the ride
    [InlineData("09:00-10:05", true)]
    [InlineData("09:00-10:00", false)]
    [InlineData("10:21-11:00", false)]
    [InlineData("-11:00", true)]
    [InlineData("09:00-", true)]
    [InlineData("10:21-", false)]
    [InlineData("05:00-06:00 10:00-11:00", true)]
    public void Only_counts_while_it_applies(string periods, bool expected)
    {
        // This ride takes from 10:00 to 10:20
        var alerts = new AlertIndex(Network, [MakeAlert(periods: periods)]);

        Assert.Equal(expected, alerts.Find(Ride("V-east", "K-east")).Count > 0);
    }

    [Fact]
    public void Lists_the_worst_first_and_says_everything_once()
    {
        var alerts = new AlertIndex(Network,
        [
            MakeAlert("Detour", AlertEffect.Detour), MakeAlert("Detour", AlertEffect.ModifiedService), MakeAlert("Closed"), MakeAlert("Slow", AlertEffect.ReducedService),
        ]);

        Assert.Equal(["Closed", "Slow", "Detour"], alerts.Find(Ride("V-east", "K-east")).Select(alert => alert.Text));
    }

    [Fact]
    public void Merges_an_alert_that_is_repeated_for_each_night()
    {
        var merged = ServiceAlert.Merge(
        [
            MakeAlert("Nightly", places: "2/a 2/b", periods: "01:00-02:00"), MakeAlert("Nightly", places: "2/b 2/a", periods: "03:00-04:00"),
            MakeAlert("Nightly", places: "1", periods: "01:00-02:00"), MakeAlert("Always", periods: "01:00-02:00"), MakeAlert("Always", periods: ""),
        ]);

        Assert.Equal([("Nightly", 2), ("Nightly", 1), ("Always", 0)], merged.Select(alert => (alert.Text, alert.Periods.Count)));
    }

    /// <summary>What gtfsrt.ttc.ca really answered on Sunday 2026-12-13 at 15:49, compared with its text version.</summary>
    [Fact]
    public void Reads_the_alerts_that_the_TTC_sent()
    {
        var message = FeedMessage.Parser.ParseFrom(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "live", "alerts.pb")));
        Assert.Equal(32, message.Entity.Count);

        var alerts = AlertFeedReader.Read(message, DateTimeOffset.FromUnixTimeSeconds((long)message.Header.Timestamp));

        // Without 12 elevators and escalators and 2 surveys. Line 1 has an announcement, and four nights merged into one
        Assert.Equal(15, alerts.Count);
        var closure = Assert.Single(alerts, alert => alert.Effect == AlertEffect.NoService);
        Assert.Equal(
            "Line 2 Bloor-Danforth: There is no subway service between Warden and Kennedy stations due to planned track work. Shuttle buses are running.",
            closure.Text);
        Assert.Equal(new AlertPeriod(At("2026-12-12T05:00"), At("2026-12-13T21:00")), Assert.Single(closure.Periods));
        Assert.Equal(["2/13732", "2/13731", "2/14947", "2/16081"], closure.Places.Select(place => $"{place.RouteId}/{place.StopId}"));
        Assert.Equal([1, 4], alerts.Where(alert => alert.Effect == AlertEffect.ReducedService).Select(alert => alert.Periods.Count).Order());

        var detour = Assert.Single(alerts, alert => alert.Places.Contains(new AlertPlace("505", null)));
        Assert.Equal((AlertEffect.ModifiedService, "Temporary route change due to streetcar infrastructure work"), (detour.Effect, detour.Text));
        Assert.StartsWith("https://www.ttc.ca/service-advisories/", detour.Url, StringComparison.Ordinal);
        Assert.Contains(alerts, alert => alert.Text == "88 South Leaside – Route change, due to Ontario Line construction");
    }

    [Fact]
    public void Leaves_out_what_is_over_or_unusable()
    {
        var now = At("2026-12-13T12:00");
        var message = new FeedMessage
        {
            Entity =
            {
                Entity("over", end: now),
                Entity("no places", places: []),
                Entity("", url: "https://example.com"),
                Entity("bad link", url: "javascript:alert(1)"),
                Entity("later", start: now.AddDays(3)),
                Entity("French", language: "fr"),
                new FeedEntity { Id = "a vehicle", Vehicle = new VehiclePosition() },
            },
        };

        var alerts = AlertFeedReader.Read(message, now);

        Assert.Equal([("bad link", null), ("later", null), ("French", null)], alerts.Select(alert => (alert.Text, alert.Url)));
    }

    private static DateTimeOffset At(string time) =>
        new(DateTime.Parse(time, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(-5));

    private static FeedEntity Entity(
        string text, string[]? places = null, string? url = null, DateTimeOffset? start = null, DateTimeOffset? end = null, string language = "en") => new()
    {
        Id = text,
        Alert = new Alert
        {
            Effect = Alert.Types.Effect.NoService,
            HeaderText = Translate(text, language),
            Url = url is null ? null : Translate(url, language),
            ImpactPeriod = { new TimeRange { Start = (ulong)(start?.ToUnixTimeSeconds() ?? 0), End = (ulong)(end?.ToUnixTimeSeconds() ?? 0) } },
            InformedEntity = { (places ?? ["2"]).Select(route => new EntitySelector { RouteId = route }) },
        },
    };

    private static TranslatedString Translate(string text, string language) =>
        new() { Translation = { new TranslatedString.Types.Translation { Text = text, Language = language } } };

    /// <param name="places">For example "2 9/V-east /K-east" for a route, a stop of a route and a stop.</param>
    /// <param name="periods">For example "10:00-11:00 12:00-" on the day of the ride.</param>
    private static ServiceAlert MakeAlert(
        string text = "Text", AlertEffect effect = AlertEffect.NoService, string places = "2", string periods = "") => new(
        effect,
        text,
        Url: null,
        [.. periods.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(period => period.Split('-')).Select(p => new AlertPeriod(ReadTime(p[0]), ReadTime(p[1])))],
        [.. places.Split(' ').Select(place => place.Split('/')).Select(p => new AlertPlace(p[0].Length > 0 ? p[0] : null, p.ElementAtOrDefault(1)))]);

    private static DateTimeOffset? ReadTime(string time) => time.Length > 0 ? At($"2026-12-09T{time}") : null;

    private static Timetable Build()
    {
        var date = new DateOnly(2026, 12, 9);
        var builder = new TimetableBuilder(TestNetwork.Toronto, date, date);
        builder.AddService("daily", Enum.GetValues<DayOfWeek>(), date, date);
        builder.AddRoute(new TransitRoute("2", "2", null, Type: 1, Color: null, TextColor: null));
        builder.AddRoute(new TransitRoute("9", "9", null, Type: 3, Color: null, TextColor: null));
        foreach (var (name, index) in new[] { "V", "W", "K" }.Select((name, index) => (name, index)))
        {
            builder.AddStop($"{name}-east", name, TestNetwork.North(index * 5000).Lat, TestNetwork.North(0).Lon, stationId: name);
            builder.AddStop($"{name}-west", name, TestNetwork.North(index * 5000).Lat, TestNetwork.North(0).Lon, stationId: name);
        }

        AddTrip("east", "2", 36000, "V-east", "W-east", "K-east");
        AddTrip("west", "2", 36000, "K-west", "W-west", "V-west");
        AddTrip("short", "2", 43200, "V-east", "W-east"); // Ends at Warden
        AddTrip("bus", "9", 64800, "V-east", "W-east", "K-east");
        return builder.Build();

        void AddTrip(string id, string route, int start, params string[] stops)
        {
            builder.AddTrip(id, route, "daily", headsign: null);
            foreach (var (stop, index) in stops.Select((stop, index) => (stop, index)))
            {
                builder.AddStopTime(id, stop, start + (index * 600), start + (index * 600));
            }
        }
    }

    private static RideLeg Ride(string from, string to)
    {
        var stops = Network.Stops.ToDictionary(stop => stop.Id);
        var journeys = new RaptorRouter(Network).FindJourneys(
            new GeoPoint(stops[from].Lat, stops[from].Lon), new GeoPoint(stops[to].Lat, stops[to].Lon), At("2026-12-09T09:55"));
        var ride = Assert.IsType<RideLeg>(Assert.Single(journeys[0].Legs, leg => leg is RideLeg));
        Assert.Equal((from, to), (ride.From.StopId, ride.To.StopId));
        return ride;
    }
}
