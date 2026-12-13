using System.Globalization;

namespace Commute.Core.Gtfs;

/// <summary>
/// GTFS times count from "noon minus 12 hours" on the service day and go past 24:00 for trips that run after
/// midnight, so they are kept as seconds rather than <see cref="TimeOnly"/>.
/// </summary>
public static class GtfsTime
{
    /// <summary>Parses "H:MM:SS" or "HH:MM:SS", e.g. "25:10:00" is 90600.</summary>
    public static bool TryParseSeconds(ReadOnlySpan<char> value, out int seconds)
    {
        seconds = 0;
        var firstColon = value.IndexOf(':');

        // Exactly ":MM:SS" must follow the hours
        if (firstColon is < 1 or > 3 || value.Length != firstColon + 6 || value[firstColon + 3] != ':')
        {
            return false;
        }

        if (!TryParseDigits(value[..firstColon], out var hours)
            || !TryParseDigits(value.Slice(firstColon + 1, 2), out var minutes)
            || !TryParseDigits(value[(firstColon + 4)..], out var secs)
            || minutes > 59
            || secs > 59)
        {
            return false;
        }

        seconds = (hours * 3600) + (minutes * 60) + secs;
        return true;
    }

    private static bool TryParseDigits(ReadOnlySpan<char> value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
}
