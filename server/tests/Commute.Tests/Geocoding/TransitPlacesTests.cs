using Commute.Core.Geocoding;
using Commute.Core.Transit;

namespace Commute.Tests.Geocoding;

public sealed class TransitPlacesTests
{
    // Names exactly as in the TTC feed, at made-up places
    private static readonly TransitPlaces Places = new(
        [Place("Donlands", 1), Place("St Clair West", 2), Place("Bloor-Yonge", 3), Place("Jane and Finch", 4), Place("Queen's Park", 5), Place("Yorkdale", 6)],
        [
            Place("Donlands Station - Eastbound Platform", 1),
            Place("Yonge St at Eglinton Ave East (Eglinton Station)", 20),
            Place("Yonge St at Eglinton Ave East North Side - Eglinton Station", 20.002),
            Place("Eglinton Ave West at Yonge St", 20.001),
            Place("Jane St at Finch Ave West", 30),
            Place("Avenue Rd at Dupont St", 40),
            Place("The West Mall at Sherway Dr - Trillium Health Centre (South", 50),
            Place("Bingham Loop at Kingston Rd", 60),
            Place("Crescent Town Bridge", 70),
            Place("Staines Rd at Quietbrook Cres (North)", 80),
            Place("Staines Rd at Quietbrook Cres (South) West Side", 81),
            Place("285 Yonge St", 90),
            Place("Opposite 44 Valley Woods Rd", 91),
        ]);

    [Theory]
    [InlineData("Donlands", "Donlands Station", 1)]
    [InlineData("donlands station", "Donlands Station", 1)]
    [InlineData("Home near Donlands", "Donlands Station", 1)]
    [InlineData("near Donlands subway station, Toronto, ON", "Donlands Station", 1)]
    [InlineData("St. Clair West Stn", "St Clair West Station", 2)]
    [InlineData("bloor yonge", "Bloor-Yonge Station", 3)]
    [InlineData("Jane and Finch", "Jane and Finch Station", 4)]
    [InlineData("Queens Park", "Queen's Park Station", 5)]
    [InlineData("Yonge and Eglinton", "Yonge St at Eglinton Ave East", 20.001)]
    [InlineData("Eglinton Ave E & Yonge Street", "Yonge St at Eglinton Ave East", 20.001)]
    [InlineData("Finch @ Jane", "Jane St at Finch Ave West", 30)]
    [InlineData("Dupont/Avenue Road", "Avenue Rd at Dupont St", 40)]
    [InlineData("the west mall at sherway", "The West Mall at Sherway Dr", 50)]
    [InlineData("Crescent Town Bridge", "Crescent Town Bridge", 70)]
    public void Finds_whole_names(string text, string label, double kilometersNorth)
    {
        var place = Assert.Single(Places.Find(text));

        Assert.Equal(label, place.Label);
        Assert.Equal(Place("", kilometersNorth).Location.Lat, place.Location.Lat, 1e-9);
    }

    [Theory]
    [InlineData("285 Yonge St")]
    [InlineData("Yonge St")]
    [InlineData("Yonge")]
    [InlineData("Jarvis Collegiate")]
    [InlineData("No Frills")]
    [InlineData("Donlands Cafe")]
    [InlineData("Opposite 44 Valley Woods Rd")]
    [InlineData("home")]
    [InlineData("near ")]
    [InlineData("")]
    public void Does_not_guess_from_part_of_a_name(string text) => Assert.Empty(Places.Find(text));

    [Fact]
    public void Streets_that_meet_twice_are_two_places() => Assert.Equal(2, Places.Find("Staines and Quietbrook").Count);

    private static KnownPlace Place(string name, double kilometersNorth) => new(name, new GeoPoint(43.6 + (kilometersNorth / 111.2), -79.4));
}
