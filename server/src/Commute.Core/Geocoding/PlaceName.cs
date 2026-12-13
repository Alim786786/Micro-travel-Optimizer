using System.Text.RegularExpressions;

namespace Commute.Core.Geocoding;

/// <summary>Makes different spellings of the same name equal.</summary>
internal static partial class PlaceName
{
    /// <summary>Takes out what surrounds the name: "Home near Donlands, Toronto" is "Donlands".</summary>
    public static string Clean(string text) => CitySuffix().Replace(NearPrefix().Replace(text.Trim(), ""), "").Trim();

    /// <summary>Lower case words with single spaces: "St. Clair-West" is "st clair west", and "A &amp; B" is "a and b".</summary>
    public static string Normalize(string text)
    {
        var lower = Apostrophes().Replace(text.ToLowerInvariant(), "").Replace("&", " and ", StringComparison.Ordinal);
        return Separators().Replace(lower, " ").Trim();
    }

    /// <summary>The name of a street without its type and direction: "Eglinton Ave East" is "eglinton".</summary>
    public static string StreetName(string text)
    {
        var words = Normalize(text).Split(' ').ToList();

        // Never the only word: there is a street called Avenue Road
        if (words.Count > 1 && words[^1] is "east" or "west" or "north" or "south" or "e" or "w" or "n" or "s")
        {
            words.RemoveAt(words.Count - 1);
        }

        if (words.Count > 1 && StreetType().IsMatch(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }

    [GeneratedRegex(@"^(home\s+)?(near|at|by|around)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex NearPrefix();

    [GeneratedRegex(@"(\s*,\s*(toronto|on|ont|ontario|canada))+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CitySuffix();

    [GeneratedRegex("['’.]")]
    private static partial Regex Apostrophes();

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
    private static partial Regex Separators();

    [GeneratedRegex("^(st|street|ave|av|avenue|rd|road|dr|drive|blvd|boulevard|cres|crescent|crt|ct|court|pkwy|parkway|way|lane|ln|trail|pl|place|sq|square|ter|terrace|gate|circle|cir)$")]
    private static partial Regex StreetType();
}
