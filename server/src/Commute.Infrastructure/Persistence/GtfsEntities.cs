using NetTopologySuite.Geometries;

namespace Commute.Infrastructure.Persistence;

// One row per record in a GTFS file (https://gtfs.org/documentation/schedule/reference/). Every row belongs to
// a feed import, so a new feed can be loaded next to the one in use and swapped in when it is complete.

/// <summary>One import of a GTFS zip. Only the active feed still has rows in the other tables.</summary>
public sealed class GtfsFeed
{
    public int Id { get; set; }
    public required string Source { get; set; }
    public required string Sha256 { get; set; }
    public string? Version { get; set; }

    /// <summary>First service date in calendar.txt and calendar_dates.txt.</summary>
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
    public bool IsActive { get; set; }
}

public sealed class GtfsAgency
{
    public int FeedId { get; set; }
    public required string AgencyId { get; set; }
    public required string Name { get; set; }
    public string? Url { get; set; }
    public required string Timezone { get; set; }
}

public sealed class GtfsRoute
{
    public int FeedId { get; set; }
    public required string RouteId { get; set; }
    public string? AgencyId { get; set; }
    public string? ShortName { get; set; }
    public string? LongName { get; set; }

    /// <summary>0 = streetcar, 1 = subway, 3 = bus.</summary>
    public int Type { get; set; }
    public string? Color { get; set; }
    public string? TextColor { get; set; }
}

public sealed class GtfsStop
{
    public int FeedId { get; set; }
    public required string StopId { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }

    /// <summary>Null for nodes inside a station that the feed does not place on the map.</summary>
    public Point? Location { get; set; }

    /// <summary>0 = stop or platform (the only kind vehicles serve), 1 = station, 2 = entrance, 3 = node.</summary>
    public int LocationType { get; set; }
    public string? ParentStationId { get; set; }
    public int WheelchairBoarding { get; set; }
}

public sealed class GtfsTrip
{
    public int FeedId { get; set; }
    public required string TripId { get; set; }
    public required string RouteId { get; set; }
    public required string ServiceId { get; set; }
    public string? Headsign { get; set; }
    public int? DirectionId { get; set; }
    public string? BlockId { get; set; }
    public string? ShapeId { get; set; }
    public int WheelchairAccessible { get; set; }
}

public sealed class GtfsStopTime
{
    public int FeedId { get; set; }
    public required string TripId { get; set; }
    public int StopSequence { get; set; }
    public required string StopId { get; set; }

    /// <summary>Seconds from the start of the service day; can exceed 86400. See <see cref="Core.Gtfs.GtfsTime"/>.</summary>
    public int? ArrivalSeconds { get; set; }
    public int? DepartureSeconds { get; set; }

    /// <summary>0 = regular, 1 = not available.</summary>
    public int PickupType { get; set; }
    public int DropOffType { get; set; }
}

public sealed class GtfsCalendar
{
    public int FeedId { get; set; }
    public required string ServiceId { get; set; }
    public bool Monday { get; set; }
    public bool Tuesday { get; set; }
    public bool Wednesday { get; set; }
    public bool Thursday { get; set; }
    public bool Friday { get; set; }
    public bool Saturday { get; set; }
    public bool Sunday { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
}

public sealed class GtfsCalendarDate
{
    public int FeedId { get; set; }
    public required string ServiceId { get; set; }
    public DateOnly Date { get; set; }

    /// <summary>1 = service added on this date, 2 = service removed.</summary>
    public int ExceptionType { get; set; }
}

public sealed class GtfsShape
{
    public int FeedId { get; set; }
    public required string ShapeId { get; set; }
    public required LineString Path { get; set; }
}

/// <summary>A transfer rule published in transfers.txt. Walking links we compute are in <see cref="Footpath"/>.</summary>
public sealed class GtfsTransfer
{
    public int FeedId { get; set; }

    /// <summary>Position in the file; the GTFS key is made of optional columns.</summary>
    public int Id { get; set; }
    public string? FromStopId { get; set; }
    public string? ToStopId { get; set; }
    public string? FromRouteId { get; set; }
    public string? ToRouteId { get; set; }
    public string? FromTripId { get; set; }
    public string? ToTripId { get; set; }
    public int TransferType { get; set; }
    public int? MinTransferSeconds { get; set; }
}

/// <summary>A walk between two nearby stops, computed at import. Stored once per direction.</summary>
public sealed class Footpath
{
    public int FeedId { get; set; }
    public required string FromStopId { get; set; }
    public required string ToStopId { get; set; }

    /// <summary>Straight-line distance.</summary>
    public double DistanceMeters { get; set; }
    public int WalkSeconds { get; set; }
}
