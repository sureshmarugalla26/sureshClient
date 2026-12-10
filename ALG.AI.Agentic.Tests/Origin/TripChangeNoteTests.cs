using MCPClient.API.Services.Origin;

namespace ALG.AI.Agentic.Tests.Origin;

public class TripChangeNoteTests
{
    private static readonly OriginCatalog Catalog = new(TestOrigins.Settings());

    [Fact]
    public void Build_ShouldNameNewOrigin_WhenOriginChanged()
    {
        Assert.Equal("Your origin is now Moline (MLI).", TripChangeNote.Build("JFK", "MLI", "Aruba", "Aruba", Catalog));
    }

    [Fact]
    public void Build_ShouldNameNewDestination_WhenDestinationChanged()
    {
        Assert.Equal("Your destination is now Aruba.", TripChangeNote.Build("JFK", "JFK", "Antigua", "Aruba", Catalog));
    }

    [Fact]
    public void Build_ShouldNameBoth_WhenBothChanged()
    {
        Assert.Equal(
            "Your origin is now Moline (MLI) and your destination is now Aruba.",
            TripChangeNote.Build("JFK", "MLI", "Antigua", "Aruba", Catalog));
    }

    [Fact]
    public void Build_ShouldReturnNull_WhenSameDestinationCodeNamedDifferently()
    {
        Assert.Null(TripChangeNote.Build("JFK", "JFK", "Antigua", "Antigua and Barbuda", Catalog, "ANU", "ANU"));
    }

    [Fact]
    public void Build_ShouldNameNewDestination_WhenDestinationCodeChanged()
    {
        Assert.Equal("Your destination is now Aruba.", TripChangeNote.Build("JFK", "JFK", "Antigua", "Aruba", Catalog, "ANU", "AUA"));
    }

    [Theory]
    [InlineData("JFK", "JFK", "Aruba", "aruba")]
    [InlineData(null, "MLI", null, "Aruba")]
    [InlineData("JFK", null, "Aruba", null)]
    public void Build_ShouldReturnNull_WhenNothingChanged(string? previousOrigin, string? origin, string? previousDestination, string? destination)
    {
        Assert.Null(TripChangeNote.Build(previousOrigin, origin, previousDestination, destination, Catalog));
    }
}
