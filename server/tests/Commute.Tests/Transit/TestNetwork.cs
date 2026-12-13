using System.Globalization;
using System.Text;
using Commute.Core;
using Commute.Core.Transit;

namespace Commute.Tests.Transit;

/// <summary>
/// A small made-up transit network. It keeps its input, so that tests can check the router against that instead of
/// against the timetable built from it.
/// </summary>
internal sealed class TestNetwork
{
    public const string Daily = "daily";

    public static readonly DateOnly FirstDate = new(2026, 10, 1);
    public static readonly DateOnly LastDate = new(2026, 12, 31);
    public static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private readonly Dictionary<string, HashSet<DateOnly>> _services = [];
    private readonly List<Action<TimetableBuilder>> _calendar = [];

    public TestNetwork() => Service(Daily, Enum.GetValues<DayOfWeek>());

    public Dictionary<string, GeoPoint> Stops { get; } = [];
    public List<Trip> Trips { get; } = [];
    public List<(string From, string To, int Seconds)> Footpaths { get; } = [];

    public sealed record Trip(string Id, string Service, List<Call> Calls);

    /// <param name="Arrival">Seconds from the start of the service day; null when the feed leaves it blank.</param>
    public sealed record Call(string Stop, int? Arrival, int? Departure, bool CanBoard = true, bool CanAlight = true);

    /// <summary>The point this many metres north of downtown Toronto.</summary>
    public static GeoPoint North(double meters) => new(43.65 + (meters / 111_194.93), -79.38);

    public TestNetwork Stop(string id, double metersNorth)
    {
        Stops.Add(id, North(metersNorth));
        return this;
    }

    /// <summary>Adds stops 5 km apart, so that nobody can walk between them.</summary>
    public TestNetwork FarApart(params ReadOnlySpan<string> ids)
    {
        foreach (var id in ids)
        {
            Stop(id, Stops.Count * 5000);
        }

        return this;
    }

    public TestNetwork Service(string id, params DayOfWeek[] days)
    {
        _services[id] = [.. AllDates().Where(date => days.Contains(date.DayOfWeek))];
        _calendar.Add(builder => builder.AddService(id, days, FirstDate, LastDate));
        return this;
    }

    public TestNetwork Exception(string service, DateOnly date, bool added)
    {
        var dates = _services.TryGetValue(service, out var existing) ? existing : _services[service] = [];
        _ = added ? dates.Add(date) : dates.Remove(date);
        _calendar.Add(builder => builder.AddServiceException(service, date, added));
        return this;
    }

    public bool Runs(string service, DateOnly date) => _services[service].Contains(date);

    /// <param name="calls">
    /// For example "A 08:00, B 08:10 drop-only, C - , D 08:30 pick-up-only, E 08:40-08:45", where "-" is a blank time.
    /// </param>
    public TestNetwork AddTrip(string id, string calls, string service = Daily)
    {
        Trips.Add(new Trip(id, service, [.. calls.Split(',').Select(ParseCall)]));
        return this;
    }

    /// <summary>A walk in both directions.</summary>
    public TestNetwork Footpath(string a, string b, int minutes)
    {
        Footpaths.Add((a, b, minutes * 60));
        Footpaths.Add((b, a, minutes * 60));
        return this;
    }

    public TimetableBuilder CreateBuilder()
    {
        var builder = new TimetableBuilder(Toronto, FirstDate, LastDate);
        foreach (var (id, point) in Stops)
        {
            builder.AddStop(id, $"{id} Street", point.Lat, point.Lon);
        }

        _calendar.ForEach(add => add(builder));
        foreach (var trip in Trips)
        {
            // A route per trip, so that a ride's route shows whether the right trip was found
            builder.AddRoute(new TransitRoute($"route-{trip.Id}", trip.Id, null, Type: 3, Color: null, TextColor: null));
            builder.AddTrip(trip.Id, $"route-{trip.Id}", trip.Service, $"to {trip.Calls[^1].Stop}");
            foreach (var call in trip.Calls)
            {
                builder.AddStopTime(trip.Id, call.Stop, call.Arrival, call.Departure, call.CanBoard, call.CanAlight);
            }
        }

        Footpaths.ForEach(path => builder.AddFootpath(path.From, path.To, path.Seconds));
        return builder;
    }

    public Timetable Build() => CreateBuilder().Build();

    /// <summary>Searches between two stops and describes each journey; see <see cref="Describe"/>.</summary>
    public string[] Find(string from, string to, string departAt, RaptorOptions? options = null) =>
        Find(Stops[from], Stops[to], departAt, options);

    public string[] Find(GeoPoint from, GeoPoint to, string departAt, RaptorOptions? options = null)
    {
        var timetable = Build();
        Assert.True(timetable.TryFromLocal(DateTime.Parse(departAt, CultureInfo.InvariantCulture), out var time));
        return [.. new RaptorRouter(timetable, options).FindJourneys(from, to, time).Select(Describe)];
    }

    /// <summary>For example "walk 07:55-08:00, T1 A 08:00-B 08:10, walk 08:10-08:15".</summary>
    public static string Describe(Journey journey)
    {
        var text = new StringBuilder();
        foreach (var leg in journey.Legs)
        {
            text.Append(text.Length > 0 ? ", " : "").Append(leg switch
            {
                RideLeg ride => Invariant($"{ride.Route.ShortName} {ride.From.StopId} {ride.DepartAt:HH:mm}-{ride.To.StopId} {ride.ArriveAt:HH:mm}"),
                _ => Invariant($"walk {leg.DepartAt:HH:mm}-{leg.ArriveAt:HH:mm}"),
            });
        }

        return text.ToString();
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<DateOnly> AllDates()
    {
        for (var date = FirstDate; date <= LastDate; date = date.AddDays(1))
        {
            yield return date;
        }
    }

    private static Call ParseCall(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var times = parts[1] == "-" ? [] : parts[1].Split('-').Select(ParseTime).ToArray();
        var rule = parts.ElementAtOrDefault(2);
        Assert.True(rule is null or "drop-only" or "pick-up-only");
        return new Call(parts[0], times.Length > 0 ? times[0] : null, times.Length > 0 ? times[^1] : null, rule != "drop-only", rule != "pick-up-only");
    }

    private static int ParseTime(string text)
    {
        var parts = text.Split(':');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture) * 3600) + (int.Parse(parts[1], CultureInfo.InvariantCulture) * 60);
    }
}
