using Commute.Core.Transit;

namespace Commute.Core.Geocoding;

/// <param name="Label">What was found there, such as "Donlands Station", so that people can check it.</param>
public sealed record KnownPlace(string Label, GeoPoint Location);

/// <param name="IsAvailable">False when the search itself failed, so that nothing is known about the place.</param>
/// <param name="Places">The best match first.</param>
public sealed record GeocodeResult(bool IsAvailable, IReadOnlyList<KnownPlace> Places)
{
    public static GeocodeResult Unavailable { get; } = new(false, []);
}

/// <summary>Finds addresses and places in Toronto by name.</summary>
public interface IGeocoder
{
    /// <summary>Doesn't throw when the search fails; see <see cref="GeocodeResult.IsAvailable"/>.</summary>
    Task<GeocodeResult> FindAsync(string text, CancellationToken cancellationToken);
}
