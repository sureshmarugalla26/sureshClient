using MCPClient.API.StateManagement.Extractors;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0015: the extraction prompt teaches list values, not free-text ones.</summary>
public sealed class PackageExtractionPromptTests
{
    // ================================================================
    // AC12
    // ================================================================

    [Fact]
    public void ExtractionPrompt_ShouldTeachListValues()
    {
        // Act
        var prompt = PackageParamExtractOpenAI.BuildPackageExtractionInstruction();

        // Assert
        Assert.Contains("HotelThemes = \"On the Beach\"", prompt, StringComparison.Ordinal);
        Assert.Contains("Amenities = \"Pool\"", prompt, StringComparison.Ordinal);
        Assert.Contains("Amenities = \"Pool, Spa\"", prompt, StringComparison.Ordinal);

        // Rev 4: the expected JSON's activity is a list entry too.
        Assert.Contains("\"activities\": \"Water Sports\"", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\"activities\": \"water activities\"", prompt, StringComparison.Ordinal);

        // No free-text example value is taught, in the rules or in the expected JSON. (The example user
        // message still says "swimming pool"; that is what a guest types, not a value.)
        Assert.DoesNotContain("\"beachfront\"", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("= \"swimming pool", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(": \"swimming pool", prompt, StringComparison.Ordinal);
    }

    // Typed with typos: values come back correctly spelled, which the "do not invent" rule allows.
    [Fact]
    public void ExtractionPrompt_ShouldReturnCorrectlySpelledValues_WhenTheGuestMisspells()
    {
        // Act
        var prompt = PackageParamExtractOpenAI.BuildPackageExtractionInstruction();

        // Assert
        Assert.Contains("Correcting a spelling is not inventing.", prompt, StringComparison.Ordinal);
        Assert.Contains("\"pakage to Cancn\" means DestinationName = \"Cancun\"", prompt, StringComparison.Ordinal);
        Assert.Contains("\"frm Atlnta\" means OriginName = \"Atlanta\"", prompt, StringComparison.Ordinal);
        Assert.Contains("\"swiming pool\" means Amenities = \"Pool\"", prompt, StringComparison.Ordinal);
    }
}
