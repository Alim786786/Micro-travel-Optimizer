using Commute.Core.Geocoding;
using Commute.Core.Transit;

namespace Commute.Tests.Geocoding;

/// <summary>Knows only the places it is given.</summary>
internal sealed class FakeGeocoder : IGeocoder
{
    private readonly Dictionary<string, List<KnownPlace>> _places = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Searches { get; } = [];

    public bool IsAvailable { get; init; } = true;

    public FakeGeocoder Add(string text, string label, double lat, double lon)
    {
        if (!_places.TryGetValue(text, out var places))
        {
            _places.Add(text, places = []);
        }

        places.Add(new KnownPlace(label, new GeoPoint(lat, lon)));
        return this;
    }

    public Task<GeocodeResult> FindAsync(string text, CancellationToken cancellationToken)
    {
        Searches.Add(text);
        return Task.FromResult(IsAvailable ? new GeocodeResult(true, _places.GetValueOrDefault(text) ?? []) : GeocodeResult.Unavailable);
    }
}
