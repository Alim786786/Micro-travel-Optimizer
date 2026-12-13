using Commute.Infrastructure.Realtime;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Commute.Api.Endpoints;

/// <param name="Feed">"surface" or "subway".</param>
/// <param name="Timestamp">When the TTC made the latest snapshot.</param>
/// <param name="InUse">Whether plans use it. False when it is too old, or for another timetable than the loaded one.</param>
/// <param name="Trips">The number of trips per outcome; only "live" and "cancelled" ones change the timetable.</param>
public sealed record LiveFeedResponse(
    string Feed, DateTimeOffset Timestamp, double AgeSeconds, bool InUse, int GtfsFeedId, IReadOnlyDictionary<string, int> Trips);

/// <summary>Shows whether live data arrives. Feeds that never had any are missing from the list.</summary>
public static class RealtimeEndpoints
{
    public static RouteGroupBuilder MapRealtimeEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/realtime/status", GetStatus);
        return group;
    }

    private static Ok<LiveFeedResponse[]> GetStatus(LiveTimetableService live) => TypedResults.Ok(live.GetStatus()
        .Select(status => new LiveFeedResponse(
            ToCamelCase(status.Snapshot.Feed.ToString()),
            status.Snapshot.Timestamp,
            Math.Round(status.Age.TotalSeconds, 1),
            status.IsInUse,
            status.Snapshot.GtfsFeedId,
            status.Snapshot.Outcomes.ToDictionary(outcome => ToCamelCase(outcome.Key.ToString()), outcome => outcome.Value)))
        .ToArray());

    private static string ToCamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
