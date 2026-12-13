using System.Globalization;
using System.Text.RegularExpressions;

namespace Commute.Core.Geocoding;

/// <summary>
/// A house number and a street. Geocoders that don't know the number return the street instead, which can be 50 km
/// long, or the same number on a street with a similar name. Neither is where the user wants to go.
/// </summary>
public sealed partial class StreetAddress
{
    private static readonly Dictionary<string, string> Directions = new()
    {
        ["e"] = "east", ["w"] = "west", ["n"] = "north", ["s"] = "south",
        ["east"] = "east", ["west"] = "west", ["north"] = "north", ["south"] = "south",
    };

    private readonly string _number;
    private readonly string _street;

    private StreetAddress(string number, string street) => (_number, _street) = (number, street);

    /// <returns>Null when the text doesn't start with a house number, as in "7-Eleven".</returns>
    public static StreetAddress? TryParse(string text) =>
        NumberAndStreet().Match(text) is { Success: true } match
            ? new StreetAddress(match.Groups[1].Value.ToLowerInvariant(), PlaceName.Normalize(match.Groups[2].Value.Split(',')[0]))
            : null;

    /// <param name="houseNumber">Can be a list or a range, such as "12;14" or "283-287".</param>
    public bool Matches(string? houseNumber, string? road) =>
        !string.IsNullOrEmpty(houseNumber) && !string.IsNullOrEmpty(road) && MatchesNumber(houseNumber) && MatchesStreet(road);

    private bool MatchesNumber(string houseNumber) => houseNumber.Split([';', ',']).Any(part =>
        part.Trim().Equals(_number, StringComparison.OrdinalIgnoreCase)
        || (part.Split('-') is [var first, var last]
            && int.TryParse(first, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var from)
            && int.TryParse(last, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var to)
            && int.TryParse(_number, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= from && number <= to));

    private bool MatchesStreet(string road)
    {
        // "yonge" is at the start of "yonge st", but "old yonge" isn't
        var name = PlaceName.StreetName(road);
        if (!$"{_street} ".StartsWith($"{name} ", StringComparison.Ordinal))
        {
            return false;
        }

        // Without "east" or "west", both are possible
        var roadDirection = Directions.GetValueOrDefault(PlaceName.Normalize(road).Split(' ')[^1]);
        var direction = _street[name.Length..].Split(' ').Select(word => Directions.GetValueOrDefault(word)).FirstOrDefault(word => word is not null);
        return direction is null || roadDirection is null || direction == roadDirection;
    }

    [GeneratedRegex(@"^\s*(\d+[a-z]?)\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberAndStreet();
}
