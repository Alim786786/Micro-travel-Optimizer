using Commute.Core.Transit.Live;

namespace Commute.Infrastructure.Realtime;

/// <summary>Live predictions: the worker reads the feeds, and the API uses what the worker stored.</summary>
public sealed class RealtimeOptions
{
    public const string SectionName = "Realtime";

    /// <summary>GTFS-Realtime trip updates. Only the worker needs them. See docs/data-sources.md for how they were chosen.</summary>
    public Dictionary<LiveFeed, string> Feeds { get; set; } = [];

    /// <summary>The TTC makes new data about every 30 s for the surface and every 15 s for the subway.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>How often the API looks for a new snapshot in the database.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Plans use the timetable instead of predictions older than this.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(3);

    public PredictionLimits Limits { get; set; } = new();
}
