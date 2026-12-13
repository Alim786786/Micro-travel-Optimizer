using System.Text.Json.Serialization;
using Commute.Core.Contracts;

namespace Commute.Core.Transit.Live;

/// <summary>What is wrong, the worst first. Also part of the contract.</summary>
[JsonConverter(typeof(ContractEnumConverter<AlertEffect>))]
public enum AlertEffect
{
    [JsonStringEnumMemberName("no_service")] NoService,
    [JsonStringEnumMemberName("reduced_service")] ReducedService,
    [JsonStringEnumMemberName("significant_delays")] SignificantDelays,
    [JsonStringEnumMemberName("detour")] Detour,
    [JsonStringEnumMemberName("modified_service")] ModifiedService,
    [JsonStringEnumMemberName("stop_moved")] StopMoved,
    [JsonStringEnumMemberName("other")] Other,
}

/// <summary>A disruption that the TTC announced.</summary>
/// <param name="Text">In the TTC's own words.</param>
/// <param name="Url">A page with details, or null.</param>
/// <param name="Periods">When it applies. Empty means always.</param>
/// <param name="Places">What it is about. It applies to everything that matches any of them.</param>
public sealed record ServiceAlert(
    AlertEffect Effect, string Text, string? Url, IReadOnlyList<AlertPeriod> Periods, IReadOnlyList<AlertPlace> Places)
{
    /// <summary>The TTC repeats an alert for each night it applies to. This makes one alert with several periods of them.</summary>
    public static IReadOnlyList<ServiceAlert> Merge(IEnumerable<ServiceAlert> alerts) =>
    [
        .. alerts
            .GroupBy(alert => (alert.Effect, alert.Text, alert.Url, Places: Describe(alert.Places)))
            .Select(same => same.First() with
            {
                // One without periods always applies
                Periods = same.Any(alert => alert.Periods.Count == 0) ? [] : [.. same.SelectMany(alert => alert.Periods).Distinct()],
            }),
    ];

    private static string Describe(IEnumerable<AlertPlace> places) =>
        string.Join(' ', places.Select(place => $"{place.RouteId}/{place.StopId}").Order(StringComparer.Ordinal));
}

/// <param name="Start">Null for a period that has always been going on.</param>
/// <param name="End">Null when nobody knows yet.</param>
public readonly record struct AlertPeriod(DateTimeOffset? Start, DateTimeOffset? End)
{
    public bool Overlaps(DateTimeOffset from, DateTimeOffset to) => (Start is null || Start <= to) && (End is null || End > from);
}

/// <summary>A whole route, a stop, or a stop for one route only.</summary>
public readonly record struct AlertPlace(string? RouteId, string? StopId);
