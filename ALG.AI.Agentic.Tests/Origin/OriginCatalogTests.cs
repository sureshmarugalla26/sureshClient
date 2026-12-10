using ALG.AI.Agentic.Core;
using MCPClient.API.Services.Origin;

namespace ALG.AI.Agentic.Tests.Origin;

/// <summary>Spec 0014 section 4.3: what a guest's words name in the airport list - one origin, never a choice.</summary>
public sealed class OriginCatalogTests
{
    private static readonly OriginCatalog Catalog = TestOrigins.Catalog();

    [Theory]
    // Codes, any case.
    [InlineData("MLI", "MLI")]
    [InlineData("bos", "BOS")]
    // Whole names and name parts.
    [InlineData("Atlanta", "ATL")]
    [InlineData("San Jose, CA", "SJC")]
    [InlineData("San Jose (SJC)", "SJC")]
    [InlineData("Norfolk/Virginia Beach/Chesapeake (ORF)", "ORF")]
    [InlineData("Moline", "MLI")]
    [InlineData("Rochester", "ROC")]
    [InlineData("Dallas", "DFW")]
    [InlineData("Fort Worth", "DFW")]
    [InlineData("Detroit", "DTW")]
    [InlineData("Kansas City", "MCI")]
    [InlineData("Norfolk", "ORF")]
    [InlineData("Virginia Beach", "ORF")]
    [InlineData("Raleigh", "RDU")]
    [InlineData("Midland", "MAF")]
    [InlineData("Pittsburgh", "PIT")]
    [InlineData("O'Hare", "ORD")]
    [InlineData("O’Hare", "ORD")]
    [InlineData("Dulles", "IAD")]
    [InlineData("Midway", "MDW")]
    [InlineData("LaGuardia", "LGA")]
    [InlineData("La Guardia airport", "LGA")]
    // St. / Saint, punctuation and spacing.
    [InlineData("St Louis", "STL")]
    [InlineData("Saint Louis", "STL")]
    [InlineData("st. louis.", "STL")]
    [InlineData("salt lake city", "SLC")]
    public void Resolve_ShouldMatchCodeOrNamePart(string text, string expected)
    {
        Assert.Equal(expected, Catalog.Resolve(text)?.Code);
    }

    [Theory]
    // AC7: a city with several airports is the one listed first - never a question.
    [InlineData("New York", "JFK")]
    [InlineData("NYC", "JFK")]
    [InlineData("new york city", "JFK")]
    [InlineData("Chicago", "MDW")]
    [InlineData("Houston", "HOU")]
    [InlineData("Washington", "DCA")]
    [InlineData("Washington DC", "DCA")]
    public void Resolve_ShouldPickFirstListed_WhenCityHasSeveralAirports(string text, string expected)
    {
        Assert.Equal(expected, Catalog.Resolve(text)?.Code);
    }

    [Fact]
    public void Resolve_ShouldFollowConfiguredOrder_WhenListReordered()
    {
        // Arrange: LGA listed first.
        var catalog = new OriginCatalog(new OriginSettings { Airports = "LGA=New York - La Guardia;JFK=New York - JFK" });

        // Act / Assert
        Assert.Equal("LGA", catalog.Resolve("New York")?.Code);
    }

    [Theory]
    // AC6: not offered.
    [InlineData("Albany")]
    [InlineData("Toronto")]
    [InlineData("XYZ")]
    [InlineData("")]
    [InlineData("airport")]
    public void Resolve_ShouldReturnNull_WhenNotListed(string text)
    {
        Assert.Null(Catalog.Resolve(text));
    }

    [Fact]
    public void Resolve_ShouldReturnNull_WhenDisabled()
    {
        Assert.Null(TestOrigins.Catalog(enabled: false).Resolve("Atlanta"));
    }

    // ---------------------------------------------------------------- every airport a guest's words could mean

    [Theory]
    [InlineData("Hawaii", "HNL,ITO,KOA,LIH,OGG")]
    [InlineData("hawai", "HNL,ITO,KOA,LIH,OGG")]          // a typo still finds them
    [InlineData("Island of Hawaii", "ITO,KOA")]
    [InlineData("New York", "JFK,LGA")]
    [InlineData("Chicago", "MDW,ORD")]
    [InlineData("Houston", "HOU,IAH")]
    [InlineData("Washington DC", "DCA,IAD")]
    public void Candidates_ShouldReturnEveryAirport_WhenTheNameFitsSeveral(string text, string expected)
    {
        Assert.Equal(expected, string.Join(",", Catalog.Candidates(text).Select(m => m.Code).Order()));
    }

    [Theory]
    [InlineData("Honolulu", "HNL")]
    [InlineData("Maui", "OGG")]
    [InlineData("Kauai", "LIH")]
    [InlineData("Kona", "KOA")]
    [InlineData("HNL", "HNL")]
    [InlineData("atl", "ATL")]
    [InlineData("Hawaii-Maui (OGG)", "OGG")]                 // the option a guest picks
    [InlineData("Atlnta", "ATL")]                             // typos: one airport is close
    [InlineData("Bostn", "BOS")]
    [InlineData("Denvr", "DEN")]
    [InlineData("Philadelpia", "PHL")]
    [InlineData("Minneapols", "MSP")]
    [InlineData("Honolul", "HNL")]
    public void Candidates_ShouldReturnOneAirport_WhenTheNameFitsOne(string text, string expected)
    {
        Assert.Equal(expected, Assert.Single(Catalog.Candidates(text)).Code);
    }

    [Theory]
    [InlineData("Albany")]
    [InlineData("Toronto")]
    [InlineData("XYZ")]
    [InlineData("ATX")]        // a code is never guessed
    [InlineData("Rome")]
    [InlineData("")]
    public void Candidates_ShouldBeEmpty_WhenNothingIsClose(string text)
    {
        Assert.Empty(Catalog.Candidates(text));
    }

    [Theory]
    [InlineData("MLI", "Moline (MLI)")]
    [InlineData("JFK", "New York - JFK (JFK)")]
    [InlineData("XYZ", "XYZ")]
    public void Display_ShouldNameListedCode_AndShowOtherCodesAlone(string code, string expected)
    {
        Assert.Equal(expected, Catalog.Display(code));
    }
}
