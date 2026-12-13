using System.Globalization;

namespace Commute.Api.Endpoints;

/// <summary>
/// Reads numbers from the query string. They are bound as text so that a malformed one gets the same error body as
/// one out of range.
/// </summary>
internal static class Coordinates
{
    /// <returns>What is wrong with the input, or null.</returns>
    public static string? Read(
        string latitudeName, string? latitudeText, string longitudeName, string? longitudeText, out double latitude, out double longitude)
    {
        longitude = 0;
        if (!TryParse(latitudeText, out latitude) || latitude is not (>= -90 and <= 90))
        {
            return $"{latitudeName} must be a number from -90 to 90.";
        }

        return TryParse(longitudeText, out longitude) && longitude is >= -180 and <= 180
            ? null
            : $"{longitudeName} must be a number from -180 to 180.";
    }

    public static bool TryParse(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
