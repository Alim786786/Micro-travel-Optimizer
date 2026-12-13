using System.Globalization;
using Commute.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Commute.Api.Endpoints;

/// <summary>The error body the frontend already expects from every endpoint.</summary>
public sealed record ErrorResponse(string Error);

/// <param name="DistanceMeters">Straight-line distance from the requested point.</param>
public sealed record NearbyStop(string Id, string? Code, string? Name, double Lat, double Lon, double DistanceMeters);

/// <param name="Type">GTFS route type: 0 = streetcar, 1 = subway, 3 = bus.</param>
/// <param name="Color">"#RRGGBB", or null when the feed has none.</param>
public sealed record RouteSummary(string Id, string? ShortName, string? LongName, int Type, string? Color, string? TextColor);

/// <summary>GeoJSON with one line per distinct path, because a route has several directions and branches.</summary>
public sealed record RouteShapeCollection(IReadOnlyList<RouteShapeFeature> Features)
{
    public string Type => "FeatureCollection";
}

public sealed record RouteShapeFeature(RouteShapeGeometry Geometry, RouteShapeProperties Properties)
{
    public string Type => "Feature";
}

/// <param name="Coordinates">[longitude, latitude] pairs.</param>
public sealed record RouteShapeGeometry(IReadOnlyList<double[]> Coordinates)
{
    public string Type => "LineString";
}

/// <param name="ShapeId">One of the feed's shape IDs for this path.</param>
/// <param name="Headsign">The most common headsign among the trips that follow this path.</param>
/// <param name="TripCount">Trips in the feed that follow this path.</param>
public sealed record RouteShapeProperties(string RouteId, string ShapeId, int? DirectionId, string? Headsign, int TripCount);

/// <summary>Stops and routes from the active GTFS feed.</summary>
public static class TransitEndpoints
{
    private const double DefaultRadiusMeters = 500;
    private const double MaxRadiusMeters = 2000;

    public static RouteGroupBuilder MapTransitEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/stops/near", GetStopsNearAsync);
        group.MapGet("/routes", GetRoutesAsync);
        group.MapGet("/routes/{id}/shape", GetRouteShapeAsync);
        return group;
    }

    // The numbers are bound as text so that a malformed one gets the same error body as one out of range
    private static async Task<Results<Ok<List<NearbyStop>>, BadRequest<ErrorResponse>, JsonHttpResult<ErrorResponse>>> GetStopsNearAsync(
        string? lat,
        string? lon,
        string? radius,
        CommuteDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!TryParse(lat, out var latitude) || latitude is not (>= -90 and <= 90))
        {
            return BadRequest("lat must be a number from -90 to 90.");
        }

        if (!TryParse(lon, out var longitude) || longitude is not (>= -180 and <= 180))
        {
            return BadRequest("lon must be a number from -180 to 180.");
        }

        var radiusMeters = DefaultRadiusMeters;
        if (radius is not null && (!TryParse(radius, out radiusMeters) || radiusMeters is not (> 0 and <= MaxRadiusMeters)))
        {
            return BadRequest($"radius must be a number of metres, above 0 and up to {MaxRadiusMeters}.");
        }

        var stops = await dbContext.Database.SqlQuery<NearbyStop>(
            $"""
            SELECT s.stop_id AS "Id", s.code AS "Code", s.name AS "Name",
                ST_Y(s.location) AS "Lat", ST_X(s.location) AS "Lon",
                ST_Distance(s.location::geography, p.point) AS "DistanceMeters"
            FROM gtfs.stops s
            JOIN gtfs.feeds f ON f.id = s.feed_id AND f.is_active
            CROSS JOIN (SELECT ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)::geography AS point) p
            WHERE s.location_type = 0 AND ST_DWithin(s.location::geography, p.point, {radiusMeters})
            ORDER BY "DistanceMeters", "Id"
            """).ToListAsync(cancellationToken);

        return stops.Count == 0 && !await HasFeedAsync(dbContext, cancellationToken) ? NoFeed() : TypedResults.Ok(stops);
    }

    private static async Task<Results<Ok<List<RouteSummary>>, JsonHttpResult<ErrorResponse>>> GetRoutesAsync(
        CommuteDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var routes = await dbContext.Routes
            .Where(route => dbContext.Feeds.Any(feed => feed.IsActive && feed.Id == route.FeedId))
            // Shorter names first puts 7 before 10
            .OrderBy(route => route.ShortName!.Length)
            .ThenBy(route => route.ShortName)
            .ThenBy(route => route.RouteId)
            .Select(route => new RouteSummary(
                route.RouteId,
                route.ShortName,
                route.LongName,
                route.Type,
                route.Color == null ? null : "#" + route.Color,
                route.TextColor == null ? null : "#" + route.TextColor))
            .ToListAsync(cancellationToken);

        // The importer rejects a feed without routes
        return routes.Count == 0 ? NoFeed() : TypedResults.Ok(routes);
    }

    private static async Task<Results<JsonHttpResult<RouteShapeCollection>, NotFound<ErrorResponse>, JsonHttpResult<ErrorResponse>>> GetRouteShapeAsync(
        string id,
        CommuteDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // Grouped by the path itself: the TTC publishes some paths many times under different shape IDs
        var shapes = await dbContext.Database.SqlQuery<RouteShapeRow>(
            $"""
            SELECT min(t.shape_id) AS "ShapeId", t.direction_id AS "DirectionId",
                mode() WITHIN GROUP (ORDER BY t.headsign) AS "Headsign", count(*)::int AS "TripCount", s.path AS "Path"
            FROM gtfs.trips t
            JOIN gtfs.shapes s ON s.feed_id = t.feed_id AND s.shape_id = t.shape_id
            WHERE t.feed_id = (SELECT id FROM gtfs.feeds WHERE is_active) AND t.route_id = {id}
            GROUP BY s.path, t.direction_id
            ORDER BY "TripCount" DESC, "ShapeId"
            """).ToListAsync(cancellationToken);

        if (shapes.Count == 0)
        {
            if (!await HasFeedAsync(dbContext, cancellationToken))
            {
                return NoFeed();
            }

            // A route can exist without any drawn path; that is an empty collection, not an error
            if (!await dbContext.Routes.AnyAsync(route => route.RouteId == id, cancellationToken))
            {
                return TypedResults.NotFound(new ErrorResponse($"There is no route '{id}'."));
            }
        }

        var features = shapes.Select(shape => new RouteShapeFeature(
            new RouteShapeGeometry([.. shape.Path.Coordinates.Select(c => new[] { c.X, c.Y })]),
            new RouteShapeProperties(id, shape.ShapeId, shape.DirectionId, shape.Headsign, shape.TripCount)));

        return TypedResults.Json(new RouteShapeCollection([.. features]), contentType: "application/geo+json");
    }

    private static Task<bool> HasFeedAsync(CommuteDbContext dbContext, CancellationToken cancellationToken) =>
        dbContext.Feeds.AnyAsync(feed => feed.IsActive, cancellationToken);

    private static bool TryParse(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static BadRequest<ErrorResponse> BadRequest(string error) => TypedResults.BadRequest(new ErrorResponse(error));

    private static JsonHttpResult<ErrorResponse> NoFeed() => TypedResults.Json(
        new ErrorResponse("No transit data has been imported yet. Run the import-gtfs command."),
        statusCode: StatusCodes.Status503ServiceUnavailable);

    private sealed record RouteShapeRow(string ShapeId, int? DirectionId, string? Headsign, int TripCount, LineString Path);
}
