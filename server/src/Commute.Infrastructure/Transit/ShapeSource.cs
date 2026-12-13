using Commute.Core.Planning;
using Commute.Core.Transit;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using Npgsql;

namespace Commute.Infrastructure.Transit;

/// <summary>Reads shapes from the database when a plan needs them, because few of the million points ever are.</summary>
internal sealed class ShapeSource(NpgsqlDataSource dataSource, IMemoryCache cache, ILogger<ShapeSource> logger) : IShapeSource
{
    private static readonly MemoryCacheEntryOptions KeepForAnHour = new() { SlidingExpiration = TimeSpan.FromHours(1) };

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>> GetShapesAsync(
        int feedId, IReadOnlyCollection<string> shapeIds, CancellationToken cancellationToken)
    {
        var shapes = new Dictionary<string, IReadOnlyList<GeoPoint>>();
        foreach (var id in shapeIds)
        {
            if (cache.TryGetValue(new CacheKey(feedId, id), out IReadOnlyList<GeoPoint>? shape))
            {
                shapes.Add(id, shape!);
            }
        }

        string[] missing = [.. shapeIds.Where(id => !shapes.ContainsKey(id))];
        if (missing.Length == 0)
        {
            return shapes;
        }

        try
        {
            // Finds nothing if an import has just replaced the feed
            await using var command = dataSource.CreateCommand(
                "SELECT shape_id, path FROM gtfs.shapes WHERE feed_id = @feed AND shape_id = ANY(@ids)");
            command.Parameters.AddWithValue("feed", feedId);
            command.Parameters.AddWithValue("ids", missing);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetString(0);
                GeoPoint[] shape = [.. reader.GetFieldValue<LineString>(1).Coordinates.Select(point => new GeoPoint(point.Y, point.X))];
                shapes.Add(id, shape);
                cache.Set<IReadOnlyList<GeoPoint>>(new CacheKey(feedId, id), shape, KeepForAnHour);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A plan without pretty lines is better than none
            logger.LogWarning("Could not read shapes, so rides are drawn from stop to stop: {Error}", exception.Message);
        }

        return shapes;
    }

    private readonly record struct CacheKey(int FeedId, string ShapeId);
}
