using Commute.Core.Transit.Live;

namespace Commute.Infrastructure.Realtime;

/// <summary>Live data: the worker reads the feeds, and the API uses what the worker stored.</summary>
public sealed class RealtimeOptions
{
    public const string SectionName = "Realtime";

    /// <summary>GTFS-Realtime trip updates. Only the worker needs them. See docs/data-sources.md for how they were chosen.</summary>
    public Dictionary<LiveFeed, string> Feeds { get; set; } = [];

    /// <summary>GTFS-Realtime vehicle positions, also only for the worker.</summary>
    public string? VehiclesUrl { get; set; }

    /// <summary>GTFS-Realtime service alerts, also only for the worker.</summary>
    public string? AlertsUrl { get; set; }

    /// <summary>Alerts change far less often than predictions.</summary>
    public TimeSpan AlertsPollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Alerts older than this aren't shown. Longer than <see cref="MaxAge"/>, because most closures are planned and
    /// say themselves when they end.
    /// </summary>
    public TimeSpan AlertsMaxAge { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>The TTC makes new data about every 30 s for the surface and every 15 s for the subway.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>How often the API looks for a new snapshot in the database.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Plans use the timetable instead of predictions older than this.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>A vehicle that hasn't been seen for this long is no longer on the road.</summary>
    public TimeSpan VehicleMaxAge { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long to keep the history of delays.</summary>
    public TimeSpan HistoryRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How often the worker looks whether to add to the history or remove something.</summary>
    public TimeSpan MaintenanceInterval { get; set; } = TimeSpan.FromMinutes(1);

    public PredictionLimits Limits { get; set; } = new();
}
