using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Streets;

public sealed class OpenRouteServiceOptions
{
    public const string SectionName = "OpenRouteService";

    public string BaseUrl { get; set; } = "";

    /// <summary>From the environment variable ORS_API_KEY. Without one, times are estimated.</summary>
    public string? ApiKey { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(6);

    /// <summary>Streets rarely change, and the free plan allows 500 matrices a day.</summary>
    public TimeSpan KeepFor { get; set; } = TimeSpan.FromDays(1);
}

/// <summary>Real streets from openrouteservice.org when there is a key, straight-line estimates when there isn't or it fails.</summary>
internal sealed class OpenRouteServiceRouter(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    StraightLineStreetRouter fallback,
    IOptions<OpenRouteServiceOptions> options,
    TimeProvider timeProvider,
    ILogger<OpenRouteServiceRouter> logger) : IStreetRouter
{
    public const string HttpClientName = "openrouteservice";

    private readonly Cooldown _cooldown = new(timeProvider, TimeSpan.FromMinutes(1));

    public async Task<StreetTrip[,]> GetMatrixAsync(
        StreetProfile profile, IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ApiKey))
        {
            return await fallback.GetMatrixAsync(profile, points, cancellationToken);
        }

        if (ReadCache(profile, points) is { } cached)
        {
            return cached;
        }

        if (!_cooldown.IsActive)
        {
            try
            {
                var trips = await RequestAsync(profile, points, cancellationToken);
                WriteCache(profile, points, trips);
                return trips;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("OpenRouteService failed, so {Profile} times are estimated: {Error}", profile, exception.Message);
                _cooldown.Start();
            }
        }

        return await fallback.GetMatrixAsync(profile, points, cancellationToken);
    }

    private async Task<StreetTrip[,]> RequestAsync(StreetProfile profile, IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"v2/matrix/{(profile == StreetProfile.Walk ? "foot-walking" : "driving-car")}")
        {
            Content = JsonContent.Create(new MatrixRequest([.. points.Select(point => new[] { point.Lon, point.Lat })], ["duration", "distance"])),
        };
        request.Headers.TryAddWithoutValidation("Authorization", options.Value.ApiKey);

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var matrix = await response.Content.ReadFromJsonAsync<MatrixResponse>(cancellationToken)
            ?? throw new HttpRequestException("The response was empty.");

        var trips = new StreetTrip[points.Count, points.Count];
        for (var from = 0; from < points.Count; from++)
        {
            for (var to = 0; to < points.Count; to++)
            {
                // Both are null when there is no way, for example from an island
                trips[from, to] = new StreetTrip(matrix.Durations[from][to], matrix.Distances[from][to] ?? 0, IsEstimated: false);
            }
        }

        return trips;
    }

    private StreetTrip[,]? ReadCache(StreetProfile profile, IReadOnlyList<GeoPoint> points)
    {
        var trips = new StreetTrip[points.Count, points.Count];
        for (var from = 0; from < points.Count; from++)
        {
            for (var to = 0; to < points.Count; to++)
            {
                if (!cache.TryGetValue(CacheKey.Create(profile, points[from], points[to]), out trips[from, to]))
                {
                    return null;
                }
            }
        }

        return trips;
    }

    private void WriteCache(StreetProfile profile, IReadOnlyList<GeoPoint> points, StreetTrip[,] trips)
    {
        for (var from = 0; from < points.Count; from++)
        {
            for (var to = 0; to < points.Count; to++)
            {
                cache.Set(CacheKey.Create(profile, points[from], points[to]), trips[from, to], options.Value.KeepFor);
            }
        }
    }

    /// <summary>Coordinates are rounded to 4 decimals, about 10 m, so that nearly equal places share an entry.</summary>
    private readonly record struct CacheKey(StreetProfile Profile, double FromLat, double FromLon, double ToLat, double ToLon)
    {
        public static CacheKey Create(StreetProfile profile, GeoPoint from, GeoPoint to) => new(
            profile, Math.Round(from.Lat, 4), Math.Round(from.Lon, 4), Math.Round(to.Lat, 4), Math.Round(to.Lon, 4));
    }

    private sealed record MatrixRequest(
        [property: JsonPropertyName("locations")] double[][] Locations,
        [property: JsonPropertyName("metrics")] string[] Metrics);

    private sealed record MatrixResponse(
        [property: JsonPropertyName("durations")] double?[][] Durations,
        [property: JsonPropertyName("distances")] double?[][] Distances);
}
