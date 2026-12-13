using Commute.Infrastructure.Gtfs;
using Commute.Infrastructure.Realtime;
using Microsoft.Extensions.Options;
using TransitRealtime;

namespace Commute.Worker.Commands;

/// <summary>
/// <c>check-realtime [url-or-path ...]</c>: downloads one snapshot of each realtime feed and reports how well
/// its IDs match each static feed. Needs no database.
/// </summary>
internal sealed class CheckRealtimeCommand(IHttpClientFactory httpClientFactory, IOptions<GtfsOptions> options)
{
    public const string Name = "check-realtime";

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Any(arg => arg.StartsWith('-')))
        {
            Console.Error.WriteLine($"Usage: {Name} [url-or-path ...]");
            return 2;
        }

        using var httpClient = httpClientFactory.CreateClient();

        // All snapshots first, so that every static feed is compared with the same data
        var snapshots = new List<(string Name, FeedMessage Message)>();
        foreach (var (name, url) in options.Value.RealtimeFeeds)
        {
            var message = FeedMessage.Parser.ParseFrom(await httpClient.GetByteArrayAsync(url, cancellationToken));
            snapshots.Add((name, message));
            var time = DateTimeOffset.FromUnixTimeSeconds((long)message.Header.Timestamp);
            Console.WriteLine($"{name}: {message.Entity.Count} entities at {time:u} from {url}");
        }

        var staticFeeds = args.Length > 0 ? args.Select(arg => (Name: arg, Source: arg)) : options.Value.StaticFeeds.Select(feed => (Name: feed.Key, Source: feed.Value));
        foreach (var (name, source) in staticFeeds)
        {
            using var file = await GtfsFeedFile.OpenAsync(source, httpClient, cancellationToken);
            using var archive = new GtfsArchive(file.Path);
            var check = await RealtimeMatchCheck.LoadAsync(archive, snapshots.Select(snapshot => snapshot.Message), cancellationToken);

            Console.WriteLine();
            Console.WriteLine($"Static feed: {name}, service dates {check.ServiceDates?.Start:yyyy-MM-dd} to {check.ServiceDates?.End:yyyy-MM-dd}");
            Console.WriteLine($"  {"Realtime feed",-22}{"Scheduled trips",-21}{"Added trips",-17}{"Routes",-19}{"Stop ID exists",-23}{"Same stop in trip",-23}");
            foreach (var (realtimeName, message) in snapshots)
            {
                var match = check.Compare(message);
                Console.WriteLine($"  {realtimeName,-22}{match.ScheduledTrips,-21}{match.AddedTrips,-17}{match.Routes,-19}{match.StopIds,-23}{match.StopsInPlace,-23}");
            }
        }

        return 0;
    }
}
