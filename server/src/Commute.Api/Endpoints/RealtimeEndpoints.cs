using System.Text.Json.Serialization;
using Commute.Infrastructure.Realtime;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Commute.Api.Endpoints;

/// <param name="Feed">"surface" or "subway" for predictions, or "alerts".</param>
/// <param name="Timestamp">When the TTC made the latest snapshot.</param>
/// <param name="InUse">Whether plans use it. False when it is too old, or for another timetable than the loaded one.</param>
/// <param name="GtfsFeedId">The import that the predictions were matched to.</param>
/// <param name="Trips">The number of trips per outcome; only "live" and "cancelled" ones change the timetable.</param>
/// <param name="Alerts">How many alerts can affect a ride, now or later.</param>
public sealed record LiveFeedResponse(
    string Feed,
    DateTimeOffset Timestamp,
    double AgeSeconds,
    bool InUse,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? GtfsFeedId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, int>? Trips = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Alerts = null);

/// <summary>Shows whether live data arrives. Feeds that never had any are missing from the list.</summary>
public static class RealtimeEndpoints
{
    public static RouteGroupBuilder MapRealtimeEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/realtime/status", GetStatus);
        return group;
    }

    private static Ok<LiveFeedResponse[]> GetStatus(LiveTimetableService live, ServiceAlertService alerts) =>
        TypedResults.Ok<LiveFeedResponse[]>([.. GetPredictions(live), .. GetAlerts(alerts)]);

    private static IEnumerable<LiveFeedResponse> GetAlerts(ServiceAlertService alerts) => alerts.GetStatus() is { } status
        ? [new LiveFeedResponse("alerts", status.Timestamp, Math.Round(status.Age.TotalSeconds, 1), status.IsInUse, Alerts: status.Count)]
        : [];

    private static IEnumerable<LiveFeedResponse> GetPredictions(LiveTimetableService live) => live.GetStatus()
        .Select(status => new LiveFeedResponse(
            ToCamelCase(status.Snapshot.Feed.ToString()),
            status.Snapshot.Timestamp,
            Math.Round(status.Age.TotalSeconds, 1),
            status.IsInUse,
            status.Snapshot.GtfsFeedId,
            status.Snapshot.Outcomes.ToDictionary(outcome => ToCamelCase(outcome.Key.ToString()), outcome => outcome.Value)));

    private static string ToCamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
