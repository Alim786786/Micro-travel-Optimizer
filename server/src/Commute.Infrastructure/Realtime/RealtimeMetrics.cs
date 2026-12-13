using System.Diagnostics.Metrics;
using Commute.Core.Transit.Live;

namespace Commute.Infrastructure.Realtime;

public enum PollResult
{
    Stored,

    /// <summary>The TTC hasn't made new data since the last poll.</summary>
    Unchanged,

    /// <summary>A valid answer without any trips, which the subway feed gives now and then.</summary>
    Empty,

    /// <summary>There is no timetable to match the trips to.</summary>
    NoTimetable,
    Undecodable,
    Failed,
}

/// <summary>Counts what the worker gets from the live feeds. Exported by OpenTelemetry, if that is configured.</summary>
public sealed class RealtimeMetrics
{
    public const string MeterName = "Commute.Realtime";

    private readonly Counter<long> _polls;
    private readonly Gauge<double> _lag;
    private readonly Gauge<int> _entities;
    private readonly Gauge<double> _matchRate;
    private readonly Gauge<int> _trips;

    public RealtimeMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _polls = meter.CreateCounter<long>("commute.realtime.polls", "{poll}", "Requests to a live feed, by result");
        _lag = meter.CreateGauge<double>("commute.realtime.feed.lag", "s", "How old the feed was when it was read");
        _entities = meter.CreateGauge<int>("commute.realtime.feed.entities", "{entity}", "Entities in the last answer");
        _matchRate = meter.CreateGauge<double>("commute.realtime.match_rate", "1", "Share of the scheduled trips that the timetable has");
        _trips = meter.CreateGauge<int>("commute.realtime.trips", "{trip}", "Trips in the last snapshot, by outcome");
    }

    public void RecordPoll(LiveFeed feed, PollResult result) =>
        _polls.Add(1, new("feed", feed.ToString()), new("result", result.ToString()));

    public void RecordFeed(LiveFeed feed, TimeSpan lag, int entities)
    {
        _lag.Record(lag.TotalSeconds, new KeyValuePair<string, object?>("feed", feed.ToString()));
        _entities.Record(entities, new KeyValuePair<string, object?>("feed", feed.ToString()));
    }

    public void RecordMatch(LiveFeed feed, MatchedFeed match)
    {
        if (match.MatchRate is { } rate)
        {
            _matchRate.Record(rate, new KeyValuePair<string, object?>("feed", feed.ToString()));
        }

        // Also those that didn't occur, because a gauge keeps its last value
        foreach (var outcome in Enum.GetValues<TripOutcome>())
        {
            _trips.Record(match.Outcomes.GetValueOrDefault(outcome), new("feed", feed.ToString()), new("outcome", outcome.ToString()));
        }
    }
}
