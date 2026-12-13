using Commute.Core.Contracts;
using Commute.Core.Geocoding;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Tests.Geocoding;
using Commute.Tests.Transit;

namespace Commute.Tests.Planning;

public sealed class TripPlannerTests
{
    private const string Wednesday = "2026-12-16";

    private static readonly FakeGeocoder Toronto = new FakeGeocoder()
        .Add("Yonge and Dundas", "Yonge St at Dundas St", 43.6562, -79.3806)
        .Add("Jarvis Collegiate", "Jarvis Collegiate Institute", 43.6660, -79.3769)
        .Add("No Frills", "No Frills, 720 Broadview Avenue", 43.6752, -79.3584)
        .Add("Donlands", "Donlands Station", 43.6810, -79.3378);

    /// <summary>The README example, as the frontend's parser writes it.</summary>
    private static Constraint Errands(string mustEndBy) => new()
    {
        Origin = new StopRef { Name = "Yonge and Dundas" },
        Date = Wednesday,
        StartAfter = "14:40",
        MustEndBy = mustEndBy,
        Stops =
        [
            new Stop { Name = "Home near Donlands", ServiceMin = 0, Priority = 1, IsFinal = true },
            new Stop { Name = "Jarvis Collegiate", ServiceMin = 20, Priority = 2, ArriveWindow = ["15:15", "15:25"] },
            new Stop { Name = "No Frills", ServiceMin = 20, Priority = 2 },
        ],
        Preferences = new Preferences { ModePriority = [TravelMode.Transit, TravelMode.Drive, TravelMode.Walk] },
    };

    [Fact]
    public async Task Plans_the_readme_example_without_keys_or_a_timetable()
    {
        var result = await PlanAsync(Errands("18:00"));

        var legs = result.Plan.Legs;
        Assert.Equal("Yonge and Dundas", legs[0].From.Name);
        Assert.Equal("Home near Donlands", legs[2].To.Name);
        Assert.Equal(["Home near Donlands", "Jarvis Collegiate", "No Frills"], legs.Select(leg => leg.To.Name).Order());
        Assert.All(legs, leg => Assert.True(leg is { Estimated: true, From: { Lat: not null, Lon: not null }, To: { Lat: not null, Lon: not null } }));
        Assert.InRange(legs.Single(leg => leg.To.Name == "Jarvis Collegiate").ArriveTime, "14:40", "15:25");
        Assert.InRange(legs[2].ArriveTime, legs[2].DepartTime, "18:00");
        Assert.All(legs.Zip(legs.Skip(1)), pair => Assert.True(string.CompareOrdinal(pair.Second.DepartTime, pair.First.ArriveTime) >= 0));
        Assert.Equal(legs.Sum(leg => leg.Minutes), result.Plan.TotalMinutes);
        Assert.Equal(Wednesday, result.Plan.Date);
        Assert.Equal(["No TTC timetable is loaded, so transit times are estimated from the distance"], result.FeasibilityNotes!);

        Assert.All(result.Alternatives.Faster!.Legs, leg => Assert.Equal(TravelMode.Drive, leg.Mode));
        Assert.True(result.Alternatives.Faster.TotalMinutes < result.Plan.TotalMinutes);
        Assert.Null(result.Alternatives.Faster.FeasibilityNotes);
    }

    [Fact]
    public async Task Says_so_when_the_deadline_is_impossible()
    {
        var result = await PlanAsync(Errands("15:00"));

        Assert.StartsWith("Cannot meet end time of 15:00 - current plan ends at 1", result.FeasibilityNotes![0], StringComparison.Ordinal);
        Assert.Equal(3, result.Plan.Legs.Count);
    }

    [Fact]
    public async Task Leaves_out_a_place_it_cannot_find()
    {
        var request = Errands("18:00");
        request = request with { Stops = [.. request.Stops, new Stop { Name = "Narnia" }] };

        var result = await PlanAsync(request);

        Assert.Equal(3, result.Plan.Legs.Count);
        Assert.Contains("Couldn't locate Narnia in Toronto. Try the nearest intersection or station", result.FeasibilityNotes!);
    }

    [Fact]
    public async Task Answers_with_notes_when_nothing_can_be_found()
    {
        var result = await PlanAsync(new Constraint { Stops = [new Stop { Name = "Narnia" }] });

        Assert.Empty(result.Plan.Legs);
        Assert.Equal("There are no stops to plan", result.FeasibilityNotes![^1]);
    }

    [Fact]
    public async Task Stops_with_the_same_name_are_different_stops()
    {
        var result = await PlanAsync(new Constraint
        {
            Origin = At("Start", 0),
            StartAfter = "09:00",
            Stops = [StopAt("Shop", 1), StopAt("Shop", 2), StopAt("Other shop", 2)],
        });

        Assert.Equal(3, result.Plan.Legs.Count);
        Assert.Equal(2, result.Plan.Legs.Count(leg => leg.To.Name == "Shop"));
    }

    [Fact]
    public async Task Without_an_origin_the_day_starts_at_the_earliest_window()
    {
        var result = await PlanAsync(new Constraint
        {
            Date = Wednesday,
            Stops = [StopAt("Lunch", 1), StopAt("Dentist", 0) with { ArriveWindow = ["10:30", "10:40"], ServiceMin = 30 }],
        });

        var leg = Assert.Single(result.Plan.Legs);
        Assert.Equal(("Dentist", "Lunch", "11:00"), (leg.From.Name, leg.To.Name, leg.DepartTime));
        Assert.Contains("The plan starts at Dentist, because it has no other starting point", result.FeasibilityNotes!);
    }

    [Theory]
    [InlineData(null, "2026-12-13", "10:31")] // Today: now, rounded up
    [InlineData("2026-12-13", "2026-12-13", "10:31")]
    [InlineData(Wednesday, Wednesday, "09:00")]
    public async Task Without_a_start_time_the_day_starts_now_or_at_nine(string? date, string plannedDate, string departTime)
    {
        var result = await PlanAsync(new Constraint { Date = date, Origin = At("Start", 0), Stops = [StopAt("Shop", 0.5)] });

        Assert.Equal((plannedDate, departTime), (result.Plan.Date, Assert.Single(result.Plan.Legs).DepartTime));
        Assert.Equal(date == Wednesday, result.FeasibilityNotes?.Contains("There is no start time, so the plan starts at 09:00") ?? false);
    }

    [Fact]
    public async Task Plans_past_midnight()
    {
        var result = await PlanAsync(new Constraint
        {
            Date = Wednesday,
            StartAfter = "23:30",
            MustEndBy = "01:00",
            Origin = At("Bar", 0),
            Stops = [StopAt("Club", 1) with { ArriveWindow = ["23:50", "00:20"], ServiceMin = 15 }, StopAt("Home", 2) with { IsFinal = true, ServiceMin = 0 }],
            Preferences = new Preferences { ModePriority = [TravelMode.Walk] },
        });

        // 1 km * 1.3 at 1.35 m/s is 16.05 minutes
        Assert.Equal(["23:30-23:47", "00:05-00:22"], result.Plan.Legs.Select(leg => $"{leg.DepartTime}-{leg.ArriveTime}"));
        Assert.Null(result.FeasibilityNotes);
    }

    [Fact]
    public async Task A_window_that_has_passed_is_missed_and_not_moved_to_tomorrow()
    {
        var result = await PlanAsync(new Constraint
        {
            Date = Wednesday,
            StartAfter = "10:00",
            Origin = At("Start", 0),
            Stops = [StopAt("Breakfast", 1) with { ArriveWindow = ["08:00", "09:00"] }],
            Preferences = new Preferences { ModePriority = [TravelMode.Walk] },
        });

        Assert.Equal(["Arrives at Breakfast at 10:17, after its window closes at 09:00"], result.FeasibilityNotes!);
    }

    [Fact]
    public async Task Describes_the_rides_of_a_transit_leg()
    {
        var network = new TestNetwork().FarApart("A", "B", "C")
            .AddTrip("501", "A 09:05, B 09:15").AddTrip("502", "B 09:16, C 09:30").AddTrip("later", "A 09:40, B 10:00, C 10:20");
        var shapes = new FakeShapes();

        var result = await PlanAsync(
            new Constraint
            {
                Date = Wednesday,
                StartAfter = "09:00",
                Origin = new StopRef { Name = "Here", Lat = network.Stops["A"].Lat, Lon = network.Stops["A"].Lon },
                Stops = [new Stop { Name = "There", Lat = network.Stops["C"].Lat, Lon = network.Stops["C"].Lon }],
            },
            network,
            shapes);

        var leg = Assert.Single(result.Plan.Legs);
        Assert.Equal((TravelMode.Transit, "09:05", "09:30", 25, 3.30, 1, false), (leg.Mode, leg.DepartTime, leg.ArriveTime, leg.Minutes, leg.Cost, leg.Transfers, leg.Estimated));
        Assert.Equal("TTC 501, then 502 • Scheduled times, not live • Tight change to 502 at B Street", leg.Notes);
        Assert.Equal(["501 A Street 09:05-B Street 09:15", "502 B Street 09:16-C Street 09:30"], leg.Steps!.Select(step =>
            $"{step.Route!.ShortName} {step.From.Name} {step.DepartTime}-{step.To.Name} {step.ArriveTime}"));
        Assert.Equal("to B", leg.Steps![0].Headsign);

        // The feed has no shape for these trips, so they are drawn from stop to stop
        Assert.Equal([[-79.38, 43.65], [-79.38, 43.69497]], leg.Steps[0].Geometry!);
        Assert.Null(result.FeasibilityNotes);
        Assert.All(result.Alternatives.Faster?.Legs ?? [], other => Assert.Null(other.Steps));
    }

    [Theory]
    [InlineData("501 live 3, 502 live 0", "Live times", "live 3, live 0")]
    [InlineData("501 live 2", "Live times for 501 • Scheduled times for 502", "live 2, scheduled ")]
    [InlineData("501 live -2, 502 guess 4", "Live times for 501 • 502 is running about 4 min late", "live -2, scheduled 4")]
    [InlineData("", "Scheduled times, not live", "scheduled , scheduled ")]
    public async Task Says_which_rides_have_live_times(string delays, string expectedNotes, string expectedSteps)
    {
        // It is 10:30, so both could have live times
        TripDelay[] trips = [.. delays.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(text =>
        {
            var parts = text.Split(' ');
            var seconds = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) * 60;
            return new TripDelay(parts[0], new DateOnly(2026, 12, 13), [seconds, seconds], [parts[1] == "live", false]);
        })];

        var result = await PlanAsync(TwoRides(), TwoRidesNetwork, live: (trips, [LiveFeed.Surface, LiveFeed.Subway]));

        var leg = Assert.Single(result.Plan.Legs);
        Assert.Equal($"TTC 501, then 502 • {expectedNotes}", leg.Notes);
        Assert.Equal(expectedSteps, string.Join(", ", leg.Steps!.Select(step => $"{step.Timing!.Value.ToString().ToLowerInvariant()} {step.DelayMinutes}")));
        Assert.Null(result.FeasibilityNotes);
    }

    [Theory]
    [InlineData("10:30", "", "Live TTC data isn't available right now, so this plan uses scheduled times")]
    [InlineData("10:30", "Surface", "Live data for the subway isn't available right now, so this plan uses scheduled times for it")]
    [InlineData("10:30", "Subway", "Live data for buses and streetcars isn't available right now, so this plan uses scheduled times for them")]
    [InlineData("10:30", "Surface Subway", null)]
    [InlineData("11:30", "", null)] // The TTC doesn't predict that far ahead anyway
    public async Task Says_so_when_live_data_is_missing(string start, string feeds, string? note)
    {
        LiveFeed[] available = [.. feeds.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<LiveFeed>)];

        var result = await PlanAsync(
            TwoRides() with { StartAfter = start }, TwoRidesNetwork, live: available.Length > 0 ? ([], available) : null);

        Assert.Equal(note is null ? null : [note], result.FeasibilityNotes);
    }

    [Fact]
    public async Task Warns_about_rides_that_the_TTC_has_alerts_for()
    {
        ServiceAlert[] alerts =
        [
            new(AlertEffect.Detour, "501 detours", "https://example.com/501", [], [new AlertPlace("route-501", null)]),
            new(AlertEffect.NoService, "No service on 502", null, [], [new AlertPlace("route-502", null)]),
            new(AlertEffect.ModifiedService, "502 is different", null, [], [new AlertPlace("route-502", null)]),
            new(AlertEffect.NoService, "Another line", null, [], [new AlertPlace("route-503", null)]),
        ];

        // There are predictions for both, but the TTC predicts trains for closed lines too
        var date = new DateOnly(2026, 12, 13);
        TripDelay[] trips = [new("501", date, [60, 60], [true, true]), new("502", date, [120, 120], [true, true])];
        var result = await PlanAsync(TwoRides(), TwoRidesNetwork, live: (trips, [LiveFeed.Surface, LiveFeed.Subway]), alerts: alerts);

        Assert.Equal(["Part of this plan may not run. The TTC says: \"No service on 502\""], result.FeasibilityNotes);
        var leg = Assert.Single(result.Plan.Legs);
        Assert.Equal("TTC 501, then 502 • 502 may not run • Live times for 501", leg.Notes);
        Assert.Equal([(StepTiming.Live, 1), (StepTiming.Scheduled, null)], leg.Steps!.Select(step => (step.Timing!.Value, step.DelayMinutes)));
        Assert.Equal([new StepAlert(AlertEffect.Detour, "501 detours", "https://example.com/501")], leg.Steps![0].Alerts!);
        Assert.Equal(["No service on 502", "502 is different"], leg.Steps[1].Alerts!.Select(alert => alert.Text));
    }

    [Theory]
    [InlineData("2026-12-13", true)]
    [InlineData("2026-12-15", false)]
    public async Task Says_so_when_alerts_are_missing(string date, bool expected)
    {
        var result = await PlanAsync(
            TwoRides() with { Date = date }, TwoRidesNetwork, live: ([], [LiveFeed.Surface, LiveFeed.Subway]), hasAlerts: false);

        Assert.Equal(expected ? [AlertTests.NoAlerts] : null, result.FeasibilityNotes);
        Assert.All(result.Plan.Legs[0].Steps!, step => Assert.Null(step.Alerts));
    }

    // 502 is a subway line in these tests
    private static TestNetwork TwoRidesNetwork => new TestNetwork().FarApart("A", "B", "C")
        .AddTrip("501", "A 10:40, B 10:50").AddTrip("502", "B 10:55, C 11:05")
        .AddTrip("501-later", "A 11:40, B 11:50").AddTrip("502-later", "B 11:55, C 12:05");

    private static Constraint TwoRides() => new()
    {
        StartAfter = "10:30",
        Origin = At("Here", 0),
        Stops = [StopAt("There", 10)],
        Preferences = new Preferences { ModePriority = [TravelMode.Transit] },
    };

    [Fact]
    public async Task Transit_outside_the_dates_of_the_timetable_is_an_estimate()
    {
        var network = new TestNetwork().FarApart("A", "B").AddTrip("T1", "A 09:00, B 09:10");

        var result = await PlanAsync(
            new Constraint
            {
                Date = "2027-02-01",
                StartAfter = "09:00",
                Origin = At("Here", 0),
                Stops = [StopAt("There", 5) with { By = TravelMode.Transit }],
            },
            network);

        Assert.True(Assert.Single(result.Plan.Legs) is { Mode: TravelMode.Transit, Estimated: true, Steps: null, Cost: 3.30 });
        Assert.Equal(
            ["The TTC timetable covers 2026-10-01 to 2026-12-31, so transit times are estimated from the distance"], result.FeasibilityNotes!);
    }

    [Fact]
    public async Task Says_what_is_special_about_driving()
    {
        var request = new Constraint
        {
            Date = Wednesday,
            StartAfter = "12:00",
            Origin = At("Here", 0),
            Stops = [StopAt("There", 5) with { By = TravelMode.Drive }, StopAt("Next door", 5.1) with { By = TravelMode.Walk }],
            Preferences = new Preferences { AvoidHighways = true },
        };

        var ownCar = await PlanAsync(request);
        var ride = await PlanAsync(request with { Preferences = request.Preferences with { DriveWith = DriveWith.RideService } });

        Assert.StartsWith("Driving • Typical traffic, not live", ownCar.Plan.Legs[0].Notes, StringComparison.Ordinal);
        Assert.Equal(
            ["Only part of this plan is by car, so check that your car is where you need it", "Driving times may include highways, because avoiding them isn't supported yet"],
            ownCar.FeasibilityNotes!);
        Assert.Contains("Our own price estimate, not a quote", ride.Plan.Legs[0].Notes, StringComparison.Ordinal);
        Assert.Equal("12:05", ride.Plan.Legs[0].DepartTime);
        Assert.Single(ride.FeasibilityNotes!);
    }

    [Theory]
    [InlineData("stops can't contain null.", null)]
    [InlineData("Every stop needs a name.", """{ "name": " " }""")]
    [InlineData("The coordinates of A are out of range.", """{ "name": "A", "lat": 91, "lon": 0 }""")]
    [InlineData("arrive_window of A must have two times.", """{ "name": "A", "arrive_window": ["09:00"] }""")]
    [InlineData("arrive_window of A must be a time from 00:00 to 23:59, such as 14:40.", """{ "name": "A", "arrive_window": ["2:40 PM", ""] }""")]
    [InlineData("arrive_window of A must be a time from 00:00 to 23:59, such as 14:40.", """{ "name": "A", "arrive_window": ["", "24:10"] }""")]
    [InlineData("service_min of A must be from 0 to 1440.", """{ "name": "A", "service_min": -5 }""")]
    [InlineData("priority of A must be 1, 2 or 3.", """{ "name": "A", "priority": 4 }""")]
    public void Rejects_stops_it_cannot_use(string error, string? stop)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<Constraint>($$"""{ "stops": [{{stop ?? "null"}}] }""", ContractJson.Options)!;

        Assert.Null(PlanInput.TryRead(request, out var actual));
        Assert.Equal(error, actual);
    }

    [Fact]
    public void Rejects_bad_dates_times_and_too_many_stops()
    {
        Assert.Equal("date must look like 2026-12-16.", ErrorFor(new Constraint { Stops = [], Date = "16/12/2026" }));
        Assert.Equal("start_after must be a time from 00:00 to 23:59, such as 14:40.", ErrorFor(new Constraint { Stops = [], StartAfter = "noon" }));
        Assert.Equal("must_end_by must be a time from 00:00 to 23:59, such as 14:40.", ErrorFor(new Constraint { Stops = [], MustEndBy = "25:00" }));
        Assert.Equal("A plan can have up to 15 stops.", ErrorFor(new Constraint { Stops = [.. Enumerable.Repeat(StopAt("A", 0), 16)] }));
        Assert.Null(ErrorFor(new Constraint { Stops = [StopAt("A", 0) with { ArriveWindow = ["9:05", ""] }], Date = "", StartAfter = "", MustEndBy = "" }));
    }

    private static string? ErrorFor(Constraint request)
    {
        PlanInput.TryRead(request, out var error);
        return error;
    }

    private static StopRef At(string name, double kilometersNorth)
    {
        var point = TestNetwork.North(kilometersNorth * 1000);
        return new StopRef { Name = name, Lat = point.Lat, Lon = point.Lon };
    }

    private static Stop StopAt(string name, double kilometersNorth)
    {
        var point = TestNetwork.North(kilometersNorth * 1000);
        return new Stop { Name = name, Lat = point.Lat, Lon = point.Lon };
    }

    private static Task<PlanWithAlternatives> PlanAsync(
        Constraint request,
        TestNetwork? network = null,
        IShapeSource? shapes = null,
        (TripDelay[] Trips, LiveFeed[] Feeds)? live = null,
        ServiceAlert[]? alerts = null,
        bool hasAlerts = true)
    {
        var options = new PlannerOptions { SubwayFeedRoutes = ["route-502", "route-502-later"] };
        var planner = new TripPlanner(
            new PlaceLocator(Toronto), new StraightLineStreetRouter(options.Driving), shapes ?? new FakeShapes(), options, new SundayMorning());
        var feed = network is null ? null : new LoadedTimetable(1, new RaptorRouter(network.Build()), new TransitPlaces([], []));
        if (live is var (trips, feeds))
        {
            feed = feed! with { Live = LiveTimetable.Create(feed.Router, trips, feeds.ToHashSet(), new DateOnly(2026, 12, 13)) };
        }

        if (feed is not null && hasAlerts)
        {
            feed = feed with { Alerts = new AlertIndex(feed.Router.Timetable, alerts ?? []) };
        }

        return planner.PlanAsync(PlanInput.TryRead(request, out _)!, feed, TestContext.Current.CancellationToken);
    }

    /// <summary>It is always 10:30:20 on 13 December 2026 in Toronto.</summary>
    private sealed class SundayMorning : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 15, 30, 20, TimeSpan.Zero);
    }

    private sealed class FakeShapes : IShapeSource
    {
        public Task<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>> GetShapesAsync(
            int feedId, IReadOnlyCollection<string> shapeIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>>(new Dictionary<string, IReadOnlyList<GeoPoint>>());
    }
}
