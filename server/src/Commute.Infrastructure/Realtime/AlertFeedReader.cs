using System.Text.RegularExpressions;
using Commute.Core.Transit.Live;
using Microsoft.Extensions.Options;
using TransitRealtime;
using Effect = TransitRealtime.Alert.Types.Effect;

namespace Commute.Infrastructure.Realtime;

/// <summary>Stores the TTC's service alerts, also those for later, because plans can be for another day.</summary>
internal sealed partial class AlertFeedReader(AlertStore store, IOptions<RealtimeOptions> options) : ILiveFeedReader
{
    public const string FeedName = "Alerts";

    private DateTimeOffset _timestamp;

    public string Name => FeedName;
    public string? Url => options.Value.AlertsUrl;
    public TimeSpan Interval => options.Value.AlertsPollInterval;
    public bool IsReady => true;

    public async Task<PollResult> StoreAsync(FeedMessage message, DateTimeOffset timestamp, CancellationToken cancellationToken)
    {
        if (timestamp <= _timestamp)
        {
            return PollResult.Unchanged;
        }

        // There is always a broken escalator somewhere, so without any alert at all something is wrong with the feed
        if (message.Entity.Count == 0)
        {
            return PollResult.Empty;
        }

        await store.SaveAsync(new AlertSnapshot(timestamp, Read(message, timestamp)), cancellationToken);
        _timestamp = timestamp;
        return PollResult.Stored;
    }

    /// <summary>Leaves out what doesn't disturb a ride, such as escalators and surveys, and what is over.</summary>
    /// <param name="now">When the feed was made.</param>
    public static IReadOnlyList<ServiceAlert> Read(FeedMessage message, DateTimeOffset now) =>
        ServiceAlert.Merge(message.Entity.Select(entity => Read(entity.Alert, now)).OfType<ServiceAlert>());

    private static ServiceAlert? Read(Alert? alert, DateTimeOffset now)
    {
        if (alert is null || GetEffect(alert.Effect) is not { } effect)
        {
            return null;
        }

        var text = GetText(alert.HeaderText) ?? GetText(alert.DescriptionText);
        AlertPlace[] places =
        [
            .. alert.InformedEntity
                .Where(place => place.Trip is null)
                .Select(place => new AlertPlace(place.HasRouteId ? place.RouteId : null, place.HasStopId ? place.StopId : null))
                .Where(place => place != default)
                .Distinct(),
        ];

        AlertPeriod[] periods = [.. GetPeriods(alert).Select(period => new AlertPeriod(ReadTime(period.Start), ReadTime(period.End)))];
        AlertPeriod[] current = [.. periods.Where(period => period.End is null || period.End > now)];
        return text is null || places.Length == 0 || (periods.Length > 0 && current.Length == 0)
            ? null
            : new ServiceAlert(effect, text, GetUrl(alert.Url), current, places);
    }

    /// <remarks>
    /// The standard replaced active_period with impact_period, but the TTC only sends the old one. It is read by name,
    /// because the generated property is marked as obsolete.
    /// </remarks>
    private static IEnumerable<TimeRange> GetPeriods(Alert alert) => alert.ImpactPeriod.Count > 0
        ? alert.ImpactPeriod
        : (IEnumerable<TimeRange>)Alert.Descriptor.FindFieldByName("active_period").Accessor.GetValue(alert);

    private static AlertEffect? GetEffect(Effect effect) => effect switch
    {
        Effect.NoService => AlertEffect.NoService,
        Effect.ReducedService => AlertEffect.ReducedService,
        Effect.SignificantDelays => AlertEffect.SignificantDelays,
        Effect.Detour => AlertEffect.Detour,
        Effect.ModifiedService => AlertEffect.ModifiedService,
        Effect.StopMoved => AlertEffect.StopMoved,

        // Surveys have no effect
        Effect.AccessibilityIssue or Effect.AdditionalService or Effect.NoEffect => null,
        _ => AlertEffect.Other,
    };

    private static string? GetText(TranslatedString? text)
    {
        var translations = text?.Translation;
        var best = translations?.FirstOrDefault(t => t.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? translations?.FirstOrDefault();

        // Some start with a dash, after an empty list of routes
        var cleaned = Whitespace().Replace(best?.Text ?? "", " ").TrimStart(' ', '-', '–', '—').TrimEnd();
        return cleaned.Length > 0 ? cleaned : null;
    }

    /// <summary>It becomes a link on the website, so nothing but a web address will do.</summary>
    private static string? GetUrl(TranslatedString? url) =>
        Uri.TryCreate(GetText(url), UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
            ? address.AbsoluteUri
            : null;

    private static DateTimeOffset? ReadTime(ulong time) =>
        time is > 0 and <= uint.MaxValue ? DateTimeOffset.FromUnixTimeSeconds((long)time) : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
