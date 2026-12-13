namespace Commute.Core.Transit.Live;

/// <summary>
/// Turns the predictions of a live feed into delays. The TTC only publishes times, so the service date and the delay
/// follow from comparing them with the timetable.
/// </summary>
public sealed class PredictionMatcher
{
    private readonly Timetable _timetable;
    private readonly PredictionLimits _limits;
    private readonly DateTimeOffset _now;

    private PredictionMatcher(Timetable timetable, PredictionLimits limits, DateTimeOffset now) =>
        (_timetable, _limits, _now) = (timetable, limits, now);

    /// <param name="now">When the feed was made.</param>
    public static MatchedFeed Match(
        Timetable timetable, IEnumerable<PredictedTrip> predictions, DateTimeOffset now, PredictionLimits? limits = null)
    {
        var matcher = new PredictionMatcher(timetable, limits ?? new PredictionLimits(), now);
        var delays = new Dictionary<(string, DateOnly), TripDelay>();
        var outcomes = new SortedDictionary<TripOutcome, int>();
        foreach (var prediction in predictions)
        {
            var (outcome, delay) = matcher.Match(prediction);
            if (delay is not null && !delays.TryAdd((delay.TripId, delay.ServiceDate), delay))
            {
                outcome = TripOutcome.Duplicate;
            }

            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }

        return new MatchedFeed([.. delays.Values], outcomes);
    }

    private (TripOutcome Outcome, TripDelay? Delay) Match(PredictedTrip prediction)
    {
        var isKnown = _timetable.TripIndexes.TryGetValue(prediction.TripId, out var trip);
        if (prediction.Status == PredictedTripStatus.Added || (!isKnown && prediction.Status == PredictedTripStatus.Cancelled))
        {
            // An extra trip that was cancelled again isn't in the timetable either
            return (TripOutcome.Added, null);
        }

        if (!isKnown)
        {
            return (TripOutcome.Unknown, null);
        }

        var dates = GetServiceDates(trip, prediction.ServiceDate);
        if (dates.Count == 0)
        {
            return (TripOutcome.NotRunning, null);
        }

        return prediction.Status == PredictedTripStatus.Cancelled
            ? (TripOutcome.Cancelled, TripDelay.Cancelled(prediction.TripId, dates.MinBy(date => DistanceFromNow(trip, date))))
            : MatchTimes(prediction, trip, dates);
    }

    private (TripOutcome Outcome, TripDelay? Delay) MatchTimes(PredictedTrip prediction, int trip, List<DateOnly> dates)
    {
        var (predicted, firstMentioned, hasFarAhead) = PlacePredictions(prediction, trip);
        var first = Array.FindIndex(predicted, time => time is not null);
        if (first < 0)
        {
            return (hasFarAhead ? TripOutcome.TooFarAhead : TripOutcome.NoPrediction, null);
        }

        var last = Array.FindLastIndex(predicted, time => time is not null);
        if (predicted[first] < _now - _limits.MaxOverdue || predicted[last] < _now - _limits.MaxEnded)
        {
            return (TripOutcome.Outdated, null);
        }

        // The same trip runs every day at the same time, so on the right date it is closest to the timetable
        var schedule = GetSchedule(trip);
        var date = dates.MinBy(d => Math.Abs(ToSeconds(predicted[first]!.Value, d) - schedule[first]));
        int?[] times = [.. predicted.Select(time => time is { } value ? ToSeconds(value, date) : (int?)null)];
        var delay = times[first] - schedule[first];
        if (delay < -_limits.MaxEarly.TotalSeconds || delay > _limits.MaxLate.TotalSeconds)
        {
            return (delay < 0 ? TripOutcome.TooEarly : TripOutcome.TooLate, null);
        }

        var delays = FillIn(schedule, times, first, firstMentioned, ToSeconds(_now, date));
        KeepInOrder(trip, delays);
        return (TripOutcome.Live, new TripDelay(prediction.TripId, date, delays, [.. times.Select(time => time is not null)]));
    }

    /// <summary>Puts each prediction at its stop of the trip, and leaves out those for other stops or too far ahead.</summary>
    /// <returns>FirstMentioned is the first stop that the feed names, with or without a prediction.</returns>
    private (DateTimeOffset?[] Times, int FirstMentioned, bool HasFarAhead) PlacePredictions(PredictedTrip prediction, int trip)
    {
        var pattern = _timetable.Patterns[_timetable.TripPatterns[trip]];
        var times = new DateTimeOffset?[pattern.StopCount];
        var (firstMentioned, hasFarAhead) = (pattern.StopCount, false);
        foreach (var stop in prediction.Stops)
        {
            var position = _timetable.FindPosition(trip, stop.Number);
            if (position < 0)
            {
                continue;
            }

            firstMentioned = Math.Min(firstMentioned, position);
            var isDetour = stop.StopId is not null && stop.StopId != _timetable.Stops[_timetable.PatternStops[pattern.FirstStop + position]].Id;
            if (isDetour || (stop.Departure ?? stop.Arrival) is not { } time)
            {
                continue;
            }

            if (time > _now + _limits.MaxAhead)
            {
                hasFarAhead = true;
                continue;
            }

            // Delays shift a whole stop, so a stop with an arrival alone keeps the time it waits there
            times[position] = stop.Departure ?? time + GetWait(trip, position);
        }

        return (times, firstMentioned, hasFarAhead);
    }

    /// <summary>Concludes the delays of the stops without a prediction from those with one.</summary>
    /// <param name="schedule">When the trip should leave each stop, in seconds from the start of the service date.</param>
    /// <param name="times">When it will, or null.</param>
    private static int[] FillIn(int[] schedule, int?[] times, int first, int firstMentioned, int now)
    {
        var delays = new int[schedule.Length];
        var firstTime = times[first]!.Value;
        var firstDelay = firstTime - schedule[first];

        // A trip that hasn't started yet can begin at a later stop in the feed too, because of a detour
        var hasStarted = Math.Min(schedule[0], schedule[0] + firstDelay) <= now;
        for (var i = 0; i < first; i++)
        {
            // Nobody can board any more where the vehicle has passed, so those stops are moved to before now
            var latest = hasStarted && i < firstMentioned ? Math.Min(firstTime, now - 1) : firstTime;
            delays[i] = Math.Min(firstDelay, latest - schedule[i]);
        }

        var delay = firstDelay;
        var last = Array.FindLastIndex(times, time => time is not null);
        for (var i = first; i < schedule.Length; i++)
        {
            if (times[i] is { } time)
            {
                delays[i] = delay = time - schedule[i];
            }
            else if (i < last)
            {
                // As late as at the stop before, but not later than the next prediction
                var next = times[Array.FindIndex(times, i, value => value is not null)]!.Value;
                delays[i] = Math.Min(delay, next - schedule[i]);
            }
            else
            {
                // A late vehicle stays late, but an early one usually waits until it is on time
                delays[i] = Math.Max(0, delay);
            }
        }

        return delays;
    }

    /// <summary>The router needs times that never go backwards along a trip.</summary>
    private void KeepInOrder(int trip, int[] delays)
    {
        var firstStopTime = _timetable.TripFirstStopTime[trip];
        for (var i = 1; i < delays.Length; i++)
        {
            var previousDeparture = _timetable.Departures[firstStopTime + i - 1] + delays[i - 1];
            delays[i] = Math.Max(delays[i], previousDeparture - _timetable.Arrivals[firstStopTime + i]);
        }
    }

    /// <summary>Yesterday, today and tomorrow, as far as the trip runs then. Yesterday's can go on past midnight.</summary>
    private List<DateOnly> GetServiceDates(int trip, DateOnly? given)
    {
        var service = _timetable.ServiceDates[_timetable.Patterns[_timetable.TripPatterns[trip]].Service];
        var today = _timetable.ToLocalDate(_now);
        DateOnly[] candidates = given is { } date ? [date] : [today.AddDays(-1), today, today.AddDays(1)];
        return [.. candidates.Where(service.Contains)];
    }

    /// <summary>How long ago the trip ended on this date, or how long until it starts.</summary>
    private int DistanceFromNow(int trip, DateOnly date)
    {
        var schedule = GetSchedule(trip);
        var seconds = ToSeconds(_now, date);
        return Math.Max(0, Math.Max(schedule[0] - seconds, seconds - schedule[^1]));
    }

    private int[] GetSchedule(int trip) => _timetable.Departures
        .AsSpan(_timetable.TripFirstStopTime[trip], _timetable.Patterns[_timetable.TripPatterns[trip]].StopCount).ToArray();

    private TimeSpan GetWait(int trip, int position)
    {
        var stopTime = _timetable.TripFirstStopTime[trip] + position;
        return TimeSpan.FromSeconds(_timetable.Departures[stopTime] - _timetable.Arrivals[stopTime]);
    }

    private int ToSeconds(DateTimeOffset time, DateOnly date) =>
        (int)Math.Clamp((time - _timetable.DayStart(date)).TotalSeconds, int.MinValue / 4, int.MaxValue / 4);
}
