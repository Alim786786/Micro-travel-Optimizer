using Commute.Core.Contracts;
using Commute.Core.Geocoding;
using Commute.Core.Transit;

namespace Commute.Tests.Geocoding;

public sealed class PlaceLocatorTests
{
    private static readonly TransitPlaces Stations = new([new KnownPlace("Donlands", new GeoPoint(43.681, -79.338))], []);

    [Fact]
    public async Task Looks_in_the_request_then_at_the_ttc_then_asks_the_geocoder()
    {
        var geocoder = new FakeGeocoder().Add("Jarvis Collegiate", "Jarvis Collegiate, 495 Jarvis Street", 43.667, -79.378);

        var (places, notes) = await LocateAsync(
            geocoder, new StopRef { Name = "Donlands", Lat = 43.7, Lon = -79.4 }, new StopRef { Name = "Home near Donlands" }, new StopRef { Name = "Jarvis Collegiate" });

        Assert.Equal(
            [new(new(43.7, -79.4), null), new(new(43.681, -79.338), "Donlands Station"), new(new(43.667, -79.378), "Jarvis Collegiate, 495 Jarvis Street")],
            places);
        Assert.Empty(notes);
        Assert.Equal(["Jarvis Collegiate"], geocoder.Searches);
    }

    [Fact]
    public async Task Prefers_the_address_to_the_name()
    {
        var geocoder = new FakeGeocoder().Add("5 Main St", "5 Main Street", 43.69, -79.3);

        var (places, _) = await LocateAsync(geocoder, new StopRef { Name = "Donlands", Address = "5 Main St" });

        Assert.Equal("5 Main Street", places[0]!.Address);
    }

    [Fact]
    public async Task An_unknown_place_gets_a_note_and_no_location()
    {
        var (places, notes) = await LocateAsync(new FakeGeocoder(), new StopRef { Name = "Narnia" }, new StopRef { Name = "Donlands" });

        Assert.Null(places[0]);
        Assert.NotNull(places[1]);
        Assert.StartsWith("Couldn't locate Narnia", Assert.Single(notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_search_is_not_the_same_as_an_unknown_place()
    {
        var (places, notes) = await LocateAsync(new FakeGeocoder { IsAvailable = false }, new StopRef { Name = "No Frills" });

        Assert.Null(places[0]);
        Assert.StartsWith("Couldn't look up No Frills", Assert.Single(notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Picks_the_shop_of_a_chain_that_is_closest_to_the_other_stops()
    {
        var geocoder = new FakeGeocoder().Add("No Frills", "Etobicoke", 43.65, -79.55).Add("No Frills", "Broadview", 43.675, -79.358).Add("No Frills", "Scarborough", 43.76, -79.2);

        var (places, notes) = await LocateAsync(geocoder, new StopRef { Name = "No Frills" }, new StopRef { Name = "Donlands" });

        Assert.Equal("Broadview", places[0]!.Address);
        Assert.Equal(["Found several places for No Frills. The plan uses Broadview, the closest to your other stops"], notes);
    }

    [Fact]
    public async Task Results_next_to_each_other_are_one_place()
    {
        var geocoder = new FakeGeocoder().Add("School", "Building", 43.65, -79.4).Add("School", "Grounds", 43.6505, -79.4);

        var (places, notes) = await LocateAsync(geocoder, new StopRef { Name = "School" });

        Assert.Equal("Building", places[0]!.Address);
        Assert.Empty(notes);
    }

    private static Task<(LocatedPlace?[] Places, List<string> Notes)> LocateAsync(FakeGeocoder geocoder, params StopRef[] places) =>
        new PlaceLocator(geocoder).LocateAsync(places, Stations, TestContext.Current.CancellationToken);
}
