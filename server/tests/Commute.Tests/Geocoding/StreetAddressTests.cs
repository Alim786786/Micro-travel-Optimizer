using Commute.Core.Geocoding;

namespace Commute.Tests.Geocoding;

public sealed class StreetAddressTests
{
    [Theory]
    [InlineData("285 Yonge St", "285", "Yonge Street", true)]
    [InlineData("285 yonge", "285", "Yonge Street", true)]
    [InlineData("285 Yonge St, Toronto", "285", "Yonge Street", true)]
    [InlineData("285 Yonge St", null, "Yonge Street", false)]
    [InlineData("285 Yonge St", "287", "Yonge Street", false)]
    [InlineData("285 Yonge St", "285", "Old Yonge Street", false)]
    [InlineData("285 Yonge St", "283-287", "Yonge Street", true)]
    [InlineData("12a Main St", "10;12A", "Main Street", true)]
    [InlineData("100 King St W", "100", "King Street West", true)]
    [InlineData("100 King St W", "100", "King Street East", false)]
    [InlineData("100 King", "100", "King Street East", true)]
    [InlineData("100 King St", "100", "Kingston Road", false)]
    [InlineData("5 Avenue Rd", "5", "Avenue Road", true)]
    [InlineData("20 St. Clair Ave East", "20", "St Clair Avenue East", true)]
    public void Needs_the_same_number_on_the_same_street(string text, string? houseNumber, string road, bool matches) =>
        Assert.Equal(matches, StreetAddress.TryParse(text)!.Matches(houseNumber, road));

    [Theory]
    [InlineData("7-Eleven")]
    [InlineData("Yonge St")]
    [InlineData("285")]
    public void Other_names_are_not_addresses(string text) => Assert.Null(StreetAddress.TryParse(text));
}
