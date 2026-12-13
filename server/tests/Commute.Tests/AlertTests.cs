using System.Net;
using System.Net.Http.Json;
using System.Text;
using Commute.Api.Endpoints;
using Commute.Core.Contracts;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Realtime;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TransitRealtime;

namespace Commute.Tests;

/// <summary>From a made-up alert through the worker and the database to a plan, with the feed in Fixtures/tiny-gtfs.</summary>
[Trait("Category", "Integration")]
public sealed class AlertTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    public const string NoAlerts = "TTC service alerts aren't available right now, so check ttc.ca for closures";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_alert_is_on_the_plan_until_it_ends()
    {
        var clock = new TestClock("07:50");
        var database = await postgis.CreateDatabaseAsync();
        await using var factory = new CommuteApiFactory(database, clock: clock);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken);
        Assert.Contains(NoAlerts, (await PlanAsync(client)).Notes);

        // Line 9 from A to FAR, for an hour. Alerts need no predictions
        var message = new FeedMessage
        {
            Header = new FeedHeader { GtfsRealtimeVersion = "2.0", Timestamp = (ulong)clock.GetUtcNow().ToUnixTimeSeconds() },
            Entity =
            {
                new FeedEntity
                {
                    Id = "1",
                    Alert = new Alert
                    {
                        Effect = Alert.Types.Effect.NoService,
                        HeaderText = new TranslatedString { Translation = { new TranslatedString.Types.Translation { Text = "Closed", Language = "en" } } },
                        ImpactPeriod = { new TimeRange { End = (ulong)TestClock.At("08:30").ToUnixTimeSeconds() } },
                        InformedEntity = { new EntitySelector { RouteId = "9", StopId = "A" }, new EntitySelector { RouteId = "9", StopId = "FAR" } },
                    },
                },
            },
        };
        using var worker = LiveWorker.Start(database, clock, new FakeInternet(request => request.RequestUri!.Host == "alerts.test"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(message.ToByteArray()) }
            : throw new HttpRequestException("Down")));
        await WaitForAsync(client, status => status is [{ Feed: "alerts", InUse: true, Alerts: 1, Trips: null }]);
        await worker.StopAsync(CancellationToken);

        var (notes, alerts) = await PlanAsync(client);
        Assert.Equal("Part of this plan may not run. The TTC says: \"Closed\"", notes[0]);
        Assert.DoesNotContain(NoAlerts, notes);
        Assert.Equal([new StepAlert(AlertEffect.NoService, "Closed")], alerts!);
        Assert.Equal(["Closed"], await GetJourneyAlertsAsync(client, "07:50"));

        // The next trip is at 09:00, when it is over
        Assert.Equal([], await GetJourneyAlertsAsync(client, "08:40"));

        // A new timetable gets them too, and without the worker they are dropped after half an hour
        await factory.ImportAndWaitAsync(CancellationToken, ("agency.txt", TinyFeed.Read("agency.txt") + "\n"));
        await WaitForAsync(client, status => status is [{ InUse: true }]);
        Assert.Equal(["Closed"], await GetJourneyAlertsAsync(client, "07:50"));
        clock.Advance(TimeSpan.FromMinutes(31));
        await WaitForAsync(client, status => status is [{ InUse: false }]);
        Assert.Equal([], await GetJourneyAlertsAsync(client, "07:50"));
    }

    [Fact]
    public async Task Stored_alerts_stay_the_same()
    {
        await using var factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync());
        using var client = factory.CreateClient();
        var store = factory.Services.GetRequiredService<AlertStore>();
        Assert.Null(await store.ReadAsync(null, CancellationToken));

        var first = new AlertSnapshot(TestClock.At("08:00").ToUniversalTime(),
        [
            new ServiceAlert(
                AlertEffect.Detour, "Some “text”", "https://example.com/", [new AlertPeriod(TestClock.At("07:00"), null)],
                [new AlertPlace("9", null), new AlertPlace(null, "A")]),
        ]);
        await store.SaveAsync(first, CancellationToken);

        Assert.Equivalent(first, await store.ReadAsync(null, CancellationToken), strict: true);
        Assert.Null(await store.ReadAsync(first.Timestamp, CancellationToken));
        await store.SaveAsync(new AlertSnapshot(first.Timestamp.AddMinutes(1), []), CancellationToken);
        Assert.Empty((await store.ReadAsync(first.Timestamp, CancellationToken))!.Alerts);
    }

    private static async Task<(IReadOnlyList<string> Notes, IReadOnlyList<StepAlert>? Alerts)> PlanAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/plan", new StringContent("""
            { "constraints": { "origin": { "name": "Home", "lat": 43.65, "lon": -79.38 }, "start_after": "07:50",
              "stops": [{ "name": "Far", "lat": 43.7, "lon": -79.38 }], "preferences": { "modePriority": ["transit"] } } }
            """, Encoding.UTF8, "application/json"), CancellationToken);
        var result = (await response.Content.ReadFromJsonAsync<PlanWithAlternatives>(ContractJson.Options, CancellationToken))!;
        return (result.FeasibilityNotes ?? [], Assert.Single(Assert.Single(result.Plan.Legs).Steps!, step => step.Route is not null).Alerts);
    }

    private static async Task<IEnumerable<string>> GetJourneyAlertsAsync(HttpClient client, string time)
    {
        var journeys = await client.GetFromJsonAsync<JourneyResponse[]>(
            $"/api/transit/route?fromLat=43.65&fromLon=-79.38&toLat=43.7&toLon=-79.38&departAt=2026-12-09T{time}", CancellationToken);
        return Assert.Single(journeys![0].Legs.OfType<TransitLegResponse>()).Alerts.Select(alert => alert.Text);
    }

    private static Task WaitForAsync(HttpClient client, Func<LiveFeedResponse[], bool> condition) => LiveWorker.WaitUntilAsync(
        async () => condition((await client.GetFromJsonAsync<LiveFeedResponse[]>("/api/realtime/status", CancellationToken))!));
}
