using System.Globalization;
using Commute.Core.Contracts;

namespace Commute.Core.Planning;

/// <summary>A request with its dates and times parsed. Create one with <see cref="TryRead"/>.</summary>
public sealed record PlanInput
{
    public const int MaxStops = 15;
    private const int MaxTextLength = 200;

    public required Constraint Request { get; init; }
    public DateOnly? Date { get; init; }
    public TimeOnly? Start { get; init; }
    public TimeOnly? End { get; init; }

    /// <summary>One for each stop.</summary>
    public required IReadOnlyList<(TimeOnly? Open, TimeOnly? Close)> Windows { get; init; }

    /// <returns>Null, and what is wrong in <paramref name="error"/>, when the request can't be used.</returns>
    public static PlanInput? TryRead(Constraint request, out string? error)
    {
        error = Check(request);
        if (error is not null)
        {
            return null;
        }

        DateOnly? date = null;
        if (!string.IsNullOrWhiteSpace(request.Date))
        {
            if (!DateOnly.TryParseExact(request.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || parsed.Year is < 2000 or > 2100)
            {
                error = "date must look like 2026-12-16.";
                return null;
            }

            date = parsed;
        }

        var windows = new (TimeOnly?, TimeOnly?)[request.Stops.Count];
        for (var i = 0; i < windows.Length; i++)
        {
            if (request.Stops[i].ArriveWindow is { } window)
            {
                var field = $"arrive_window of {request.Stops[i].Name}";
                windows[i] = (ReadTime(window[0], field, ref error), ReadTime(window[1], field, ref error));
            }
        }

        var input = new PlanInput
        {
            Request = request,
            Date = date,
            Start = ReadTime(request.StartAfter, "start_after", ref error),
            End = ReadTime(request.MustEndBy, "must_end_by", ref error),
            Windows = windows,
        };
        return error is null ? input : null;
    }

    private static string? Check(Constraint request)
    {
        if (request.Stops.Count > MaxStops)
        {
            return $"A plan can have up to {MaxStops} stops.";
        }

        // The serializer checks that lists are there, but not what is in them
        if (request.Stops.Any(stop => stop is null))
        {
            return "stops can't contain null.";
        }

        foreach (var stop in request.Stops)
        {
            if (string.IsNullOrWhiteSpace(stop.Name))
            {
                return "Every stop needs a name.";
            }

            if (CheckPlace(stop) is { } error)
            {
                return error;
            }

            if (stop.ArriveWindow is { Count: not 2 })
            {
                return $"arrive_window of {stop.Name} must have two times.";
            }

            if (stop.ServiceMin is not (null or (>= 0 and <= PlanClock.MinutesPerDay)))
            {
                return $"service_min of {stop.Name} must be from 0 to {PlanClock.MinutesPerDay}.";
            }

            if (stop.Priority is not (null or 1 or 2 or 3))
            {
                return $"priority of {stop.Name} must be 1, 2 or 3.";
            }
        }

        return request.Origin is { } origin ? CheckPlace(origin) : null;
    }

    private static string? CheckPlace(StopRef place)
    {
        if (place.Name.Length > MaxTextLength || place.Address?.Length > MaxTextLength)
        {
            return $"Names and addresses can have up to {MaxTextLength} characters.";
        }

        return place is { Lat: null or (>= -90 and <= 90), Lon: null or (>= -180 and <= 180) }
            ? null
            : $"The coordinates of {place.Name} are out of range.";
    }

    private static TimeOnly? ReadTime(string? text, string field, ref string? error)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (TimeOnly.TryParseExact(text, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return time;
        }

        error ??= $"{field} must be a time from 00:00 to 23:59, such as 14:40.";
        return null;
    }
}
