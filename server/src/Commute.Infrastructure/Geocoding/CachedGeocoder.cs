using System.Text.Json;
using Commute.Core.Geocoding;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Commute.Infrastructure.Geocoding;

/// <summary>
/// Remembers answers in the database, including that a place doesn't exist. Failed searches aren't remembered. It
/// works without a database too, only slower.
/// </summary>
internal sealed class CachedGeocoder(
    NominatimGeocoder geocoder,
    NpgsqlDataSource dataSource,
    IOptions<NominatimOptions> options,
    TimeProvider timeProvider,
    ILogger<CachedGeocoder> logger) : IGeocoder
{
    public async Task<GeocodeResult> FindAsync(string text, CancellationToken cancellationToken)
    {
        var query = string.Join(' ', text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (query.Length == 0)
        {
            return new GeocodeResult(IsAvailable: true, []);
        }

        if (await ReadAsync(query, cancellationToken) is { } places)
        {
            return new GeocodeResult(IsAvailable: true, places);
        }

        var result = await geocoder.FindAsync(query, cancellationToken);
        if (result.IsAvailable)
        {
            await WriteAsync(query, result.Places, cancellationToken);
        }

        return result;
    }

    private async Task<KnownPlace[]?> ReadAsync(string query, CancellationToken cancellationToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            await using var command = dataSource.CreateCommand(
                """
                SELECT places FROM geocoding.lookups
                WHERE query = @query AND looked_up_at > CASE WHEN places = '[]' THEN @not_found_since ELSE @found_since END
                """);
            command.Parameters.AddWithValue("query", query);
            command.Parameters.AddWithValue("not_found_since", now - options.Value.KeepNotFound);
            command.Parameters.AddWithValue("found_since", now - options.Value.KeepFound);
            return await command.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<KnownPlace[]>(json) : null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not read the saved address searches: {Error}", exception.Message);
            return null;
        }
    }

    private async Task WriteAsync(string query, IReadOnlyList<KnownPlace> places, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(
                """
                INSERT INTO geocoding.lookups (query, places, looked_up_at) VALUES (@query, @places, @now)
                ON CONFLICT (query) DO UPDATE SET places = excluded.places, looked_up_at = excluded.looked_up_at
                """);
            command.Parameters.AddWithValue("query", query);
            command.Parameters.AddWithValue("places", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(places));
            command.Parameters.AddWithValue("now", timeProvider.GetUtcNow());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not save an address search: {Error}", exception.Message);
        }
    }
}
