using BenchmarkDotNet.Attributes;
using Commute.Core.Transit;

namespace Commute.Benchmarks;

/// <summary>Precise timings and allocations for a few typical trips.</summary>
[MemoryDiagnoser]
public class RouterBenchmarks
{
    private static readonly GeoPoint Union = new(43.6453, -79.3806);
    private static readonly GeoPoint Finch = new(43.7805, -79.4150);
    private static readonly GeoPoint ScarboroughCentre = new(43.7750, -79.2577);
    private static readonly GeoPoint Cloverdale = new(43.6325, -79.5560);

    private RaptorRouter _router = null!;
    private DateTimeOffset _departAt;

    [Params("08:00", "22:30")]
    public string Departure { get; set; } = "";

    [GlobalSetup]
    public async Task LoadAsync()
    {
        _router = await RealTimetable.LoadAsync();
        _departAt = RealTimetable.ToTime(_router, RealTimetable.Departures.Single(d => $"{d:HH:mm}" == Departure));
    }

    [Benchmark]
    public IReadOnlyList<Journey> Direct_subway() => _router.FindJourneys(Union, Finch, _departAt);

    [Benchmark]
    public IReadOnlyList<Journey> Across_the_city() => _router.FindJourneys(ScarboroughCentre, Cloverdale, _departAt);
}
