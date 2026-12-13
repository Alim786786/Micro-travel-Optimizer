namespace Commute.Infrastructure.Gtfs;

/// <summary>Where the TTC publishes its data. See docs/data-sources.md for how these were chosen.</summary>
public sealed class GtfsOptions
{
    public const string SectionName = "Gtfs";

    /// <summary>The feed <c>import-gtfs</c> loads when no URL or path is given.</summary>
    public string FeedUrl { get; set; } = "";

    /// <summary>Static feeds <c>check-realtime</c> compares when none are given, by name.</summary>
    public Dictionary<string, string> StaticFeeds { get; set; } = [];

    /// <summary>GTFS-Realtime protobuf URLs, by name.</summary>
    public Dictionary<string, string> RealtimeFeeds { get; set; } = [];
}
