using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TransitRealtime;

namespace Commute.Infrastructure.Realtime;

/// <summary>One of the TTC's live feeds, and what becomes of its data. Only one loop uses a reader, so it can have state.</summary>
internal interface ILiveFeedReader
{
    /// <summary>For logs and metrics, and the name of its HTTP client.</summary>
    string Name { get; }

    /// <summary>Null or empty when the feed isn't wanted.</summary>
    string? Url { get; }

    TimeSpan Interval { get; }

    /// <summary>False while there is no timetable, for a feed that needs one.</summary>
    bool IsReady { get; }

    /// <param name="timestamp">When the TTC made the message.</param>
    Task<PollResult> StoreAsync(FeedMessage message, DateTimeOffset timestamp, CancellationToken cancellationToken);
}

/// <summary>
/// Reads the TTC's live feeds again and again. Each feed has its own loop, so that trouble with one doesn't hold up
/// the others.
/// </summary>
internal sealed class LiveFeedPoller(
    IEnumerable<ILiveFeedReader> readers,
    IHttpClientFactory httpClientFactory,
    RealtimeMetrics metrics,
    TimeProvider timeProvider,
    ILogger<LiveFeedPoller> logger) : BackgroundService
{
    public static string GetClientName(string feed) => $"ttc-live-{feed}";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(readers.Where(reader => !string.IsNullOrEmpty(reader.Url)).Select(reader => PollAsync(reader, stoppingToken)));

    private async Task PollAsync(ILiveFeedReader reader, CancellationToken cancellationToken)
    {
        var state = new FeedState();
        using var timer = new PeriodicTimer(reader.Interval, timeProvider);
        do
        {
            PollResult result;
            Exception? error = null;
            try
            {
                result = await PollOnceAsync(reader, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                error = exception;
                result = exception is InvalidProtocolBufferException or InvalidDataException ? PollResult.Undecodable : PollResult.Failed;
            }

            metrics.RecordPoll(reader.Name, result);
            LogChange(reader, state, result, error);
        }
        while (await timer.WaitForNextTickAsync(cancellationToken));
    }

    private async Task<PollResult> PollOnceAsync(ILiveFeedReader reader, CancellationToken cancellationToken)
    {
        if (!reader.IsReady)
        {
            return PollResult.NoTimetable;
        }

        using var httpClient = httpClientFactory.CreateClient(GetClientName(reader.Name));
        var message = FeedMessage.Parser.ParseFrom(await httpClient.GetByteArrayAsync(reader.Url, cancellationToken));
        if (message.Header is null)
        {
            // Other data can look like a valid message without any known fields
            throw new InvalidDataException("The answer has no feed header.");
        }

        var timestamp = DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(message.Header.Timestamp, uint.MaxValue));
        metrics.RecordFeed(reader.Name, timeProvider.GetUtcNow() - timestamp, message.Entity.Count);
        return await reader.StoreAsync(message, timestamp, cancellationToken);
    }

    /// <summary>Logs when a feed stops or starts working, and not the same thing three times a minute.</summary>
    private void LogChange(ILiveFeedReader reader, FeedState state, PollResult result, Exception? error)
    {
        var works = result is PollResult.Stored or PollResult.Unchanged or PollResult.Empty;
        if (works && state.Works != true)
        {
            logger.LogInformation("Reading the live feed {Feed} every {Interval}", reader.Name, reader.Interval);
        }
        else if (result == PollResult.NoTimetable && state.LastResult != PollResult.NoTimetable)
        {
            logger.LogInformation("Waiting for a timetable before reading the live feed {Feed}", reader.Name);
        }
        else if (error is not null && (state.Works != false || state.LastResult == PollResult.NoTimetable))
        {
            logger.LogWarning(
                "Could not read or store the live feed {Feed}, and will keep trying every {Interval}: {Error}",
                reader.Name, reader.Interval, error.Message);
        }

        (state.Works, state.LastResult) = (works, result);
    }

    private sealed class FeedState
    {
        public bool? Works { get; set; }
        public PollResult? LastResult { get; set; }
    }
}
