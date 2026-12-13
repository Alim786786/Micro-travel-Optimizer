using System.Text.Json.Serialization;
using Commute.Core.Transit.Live;

namespace Commute.Core.Contracts;

// The JSON the frontend sends and receives for /api/plan. web/lib/schema.ts is its other copy, and both are tested
// against contracts/fixtures. The casing is mixed, so every property is named explicitly.

[JsonConverter(typeof(ContractEnumConverter<TravelMode>))]
public enum TravelMode
{
    [JsonStringEnumMemberName("transit")] Transit,
    [JsonStringEnumMemberName("drive")] Drive,
    [JsonStringEnumMemberName("walk")] Walk,
}

[JsonConverter(typeof(ContractEnumConverter<DriveWith>))]
public enum DriveWith
{
    /// <summary>The car is parked at every stop and has to come along for the whole plan.</summary>
    [JsonStringEnumMemberName("own_car")] OwnCar,

    /// <summary>Uber, Lyft or a taxi, which any single leg can use.</summary>
    [JsonStringEnumMemberName("ride_service")] RideService,
}

[JsonConverter(typeof(ContractEnumConverter<StepTiming>))]
public enum StepTiming
{
    /// <summary>The departure is a current prediction by the TTC, and no alert says that the ride doesn't run.</summary>
    [JsonStringEnumMemberName("live")] Live,
    [JsonStringEnumMemberName("scheduled")] Scheduled,
}

public sealed record PlanRequest
{
    [JsonPropertyName("constraints")] public required Constraint Constraints { get; init; }
}

public record StopRef
{
    [JsonPropertyName("name")] public required string Name { get; init; }
    [JsonPropertyName("lat")] public double? Lat { get; init; }
    [JsonPropertyName("lon")] public double? Lon { get; init; }
    [JsonPropertyName("address")] public string? Address { get; init; }
}

public sealed record Stop : StopRef
{
    [JsonPropertyName("by")] public TravelMode? By { get; init; }

    /// <summary>Two "HH:MM" times. A blank one means there is no limit on that side.</summary>
    [JsonPropertyName("arrive_window")] public IReadOnlyList<string?>? ArriveWindow { get; init; }
    [JsonPropertyName("service_min")] public double? ServiceMin { get; init; }

    /// <summary>1 to 3; 1 is the most important.</summary>
    [JsonPropertyName("priority")] public double? Priority { get; init; }
    [JsonPropertyName("is_final")] public bool? IsFinal { get; init; }
}

public sealed record Preferences
{
    /// <summary>The modes to use, the preferred one first.</summary>
    [JsonPropertyName("modePriority")] public IReadOnlyList<TravelMode>? ModePriority { get; init; }
    [JsonPropertyName("minimizeTransfers")] public bool? MinimizeTransfers { get; init; }
    [JsonPropertyName("minimizeCost")] public bool? MinimizeCost { get; init; }
    [JsonPropertyName("avoidHighways")] public bool? AvoidHighways { get; init; }
    [JsonPropertyName("driveWith")] public DriveWith? DriveWith { get; init; }
}

public sealed record Constraint
{
    [JsonPropertyName("origin")] public StopRef? Origin { get; init; }

    /// <summary>"YYYY-MM-DD"; today in Toronto when missing.</summary>
    [JsonPropertyName("date")] public string? Date { get; init; }
    [JsonPropertyName("start_after")] public string? StartAfter { get; init; }
    [JsonPropertyName("must_end_by")] public string? MustEndBy { get; init; }
    [JsonPropertyName("stops")] public required IReadOnlyList<Stop> Stops { get; init; }
    [JsonPropertyName("preferences")] public Preferences? Preferences { get; init; }
}

/// <param name="Type">GTFS route type: 0 = streetcar, 1 = subway, 3 = bus.</param>
/// <param name="Color">"#RRGGBB".</param>
public sealed record StepRoute(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("short_name")] string? ShortName,
    [property: JsonPropertyName("long_name")] string? LongName,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("color")] string? Color,
    [property: JsonPropertyName("text_color")] string? TextColor);

/// <summary>One walk or ride of a transit leg.</summary>
public sealed record Step
{
    [JsonPropertyName("mode")] public required TravelMode Mode { get; init; }
    [JsonPropertyName("from")] public required StopRef From { get; init; }
    [JsonPropertyName("to")] public required StopRef To { get; init; }
    [JsonPropertyName("depart_time")] public required string DepartTime { get; init; }
    [JsonPropertyName("arrive_time")] public required string ArriveTime { get; init; }

    /// <summary>Only for rides, like <see cref="Headsign"/>.</summary>
    [JsonPropertyName("route")] public StepRoute? Route { get; init; }
    [JsonPropertyName("headsign")] public string? Headsign { get; init; }

    /// <summary>What <see cref="DepartTime"/> is based on. Only for rides.</summary>
    [JsonPropertyName("timing")] public StepTiming? Timing { get; init; }

    /// <summary>
    /// How late the departure is compared to the timetable, negative when early. A scheduled ride only has it when the
    /// trip is already known to be late. It is included in the times.
    /// </summary>
    [JsonPropertyName("delay_min")] public int? DelayMinutes { get; init; }

    /// <summary>The TTC's alerts for this ride, the worst first. Missing when there are none.</summary>
    [JsonPropertyName("alerts")] public IReadOnlyList<StepAlert>? Alerts { get; init; }

    /// <summary>[longitude, latitude] pairs, as in GeoJSON. Only for rides in the main plan.</summary>
    [JsonPropertyName("geometry")] public IReadOnlyList<double[]>? Geometry { get; init; }
}

/// <param name="Text">In the TTC's own words.</param>
/// <param name="Url">A page with details.</param>
public sealed record StepAlert(
    [property: JsonPropertyName("effect")] AlertEffect Effect,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("url")] string? Url = null)
{
    public static StepAlert From(ServiceAlert alert) => new(alert.Effect, alert.Text, alert.Url);
}

public sealed record PlanLeg
{
    [JsonPropertyName("from")] public required StopRef From { get; init; }
    [JsonPropertyName("to")] public required StopRef To { get; init; }
    [JsonPropertyName("mode")] public required TravelMode Mode { get; init; }

    /// <summary>When to leave: for transit, as late as the first ride allows.</summary>
    [JsonPropertyName("depart_time")] public required string DepartTime { get; init; }
    [JsonPropertyName("arrive_time")] public required string ArriveTime { get; init; }
    [JsonPropertyName("minutes")] public required int Minutes { get; init; }
    [JsonPropertyName("notes")] public string? Notes { get; init; }

    /// <summary>Canadian dollars.</summary>
    [JsonPropertyName("cost")] public double? Cost { get; init; }

    /// <summary>Only for transit: rides after the first one.</summary>
    [JsonPropertyName("transfers")] public int? Transfers { get; init; }

    /// <summary>Whether the time is a guess from the distance, rather than from a timetable or a street network.</summary>
    [JsonPropertyName("estimated")] public bool? Estimated { get; init; }
    [JsonPropertyName("steps")] public IReadOnlyList<Step>? Steps { get; init; }
}

public sealed record Plan
{
    [JsonPropertyName("legs")] public required IReadOnlyList<PlanLeg> Legs { get; init; }

    /// <summary>Minutes of travel: the sum over the legs, without the time at or between stops.</summary>
    [JsonPropertyName("total_minutes")] public required int TotalMinutes { get; init; }
    [JsonPropertyName("feasibility_notes")] public IReadOnlyList<string>? FeasibilityNotes { get; init; }
    [JsonPropertyName("date")] public string? Date { get; init; }
    [JsonPropertyName("total_cost")] public double? TotalCost { get; init; }
}

/// <summary>An alternative is missing when nothing better than the plan was found.</summary>
public sealed record Alternatives
{
    [JsonPropertyName("faster")] public Plan? Faster { get; init; }
    [JsonPropertyName("cheaper")] public Plan? Cheaper { get; init; }
}

public sealed record PlanWithAlternatives
{
    [JsonPropertyName("plan")] public required Plan Plan { get; init; }
    [JsonPropertyName("alternatives")] public required Alternatives Alternatives { get; init; }
    [JsonPropertyName("feasibility_notes")] public IReadOnlyList<string>? FeasibilityNotes { get; init; }
}
