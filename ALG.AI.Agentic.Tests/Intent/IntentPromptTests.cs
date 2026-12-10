using MCPClient.API.Intent;

namespace ALG.AI.Agentic.Tests.Intent;

/// <summary>Spec 0010 AC10: the classifier prompt defines OutOfScope and ranks it above General.</summary>
public sealed class IntentPromptTests
{
    private static string Prompt => IntentInstructions.SystemPrompt.ReplaceLineEndings("\n");

    [Fact]
    public void SystemPrompt_ShouldDefineOutOfScopeAboveGeneral()
    {
        // Arrange
        var prompt = Prompt;

        // Act
        var listed = prompt.IndexOf("\nOutOfScope\nGeneral\n", StringComparison.Ordinal);
        var definition = prompt.IndexOf("7. OutOfScope", StringComparison.Ordinal);
        var generalDefinition = prompt.IndexOf("8. General", StringComparison.Ordinal);
        var priorityOutOfScope = prompt.LastIndexOf("7. OutOfScope", StringComparison.Ordinal);
        var priorityGeneral = prompt.LastIndexOf("8. General", StringComparison.Ordinal);

        // Assert: listed, defined with its rules, and ranked immediately above General in both lists.
        Assert.True(listed >= 0, "OutOfScope and General are in the intent list.");
        Assert.True(definition >= 0 && generalDefinition > definition);
        Assert.True(priorityOutOfScope > generalDefinition && priorityGeneral > priorityOutOfScope);
        Assert.Contains("Mixed requests: an in-scope request wins", prompt);
        Assert.Contains("Pending question:", prompt);
        Assert.Contains("Small talk is never OutOfScope", prompt);
        Assert.Contains("Side question vs answer", prompt);
        Assert.DoesNotContain("7. General", prompt);
    }

    [Fact]
    public void SystemPrompt_ShouldKeepTheWeatherExampleAsGeneral()
    {
        Assert.Contains("\"What is the weather today?\"\n\nResult:\n\nGeneral", Prompt);
    }

    // Spec 0013 AC10: the topic field and the SERVICE TOPICS section with its boundaries.
    [Fact]
    public void SystemPrompt_ShouldDefineServiceTopicsWithBoundaries()
    {
        // Arrange
        var prompt = Prompt;

        // Assert
        foreach (var expected in new[]
                 {
                     "\"topic\": null", "SERVICE TOPICS",
                     "CustomerSupport", "Cruises", "CanadaPackages", "GroupBooking", "TravelInsurance", "GroundTransportation", "Dominica",
                     "Dominican Republic", "transportation for this hotel", "Book this hotel", "in-scope wins", "more than 9 travellers"
                 })
        {
            Assert.Contains(expected, prompt);
        }

        var section = prompt.IndexOf("SERVICE TOPICS", StringComparison.Ordinal);
        Assert.True(section > prompt.IndexOf("8. General", StringComparison.Ordinal), "SERVICE TOPICS follows the 8. General definition.");
        Assert.True(section < prompt.IndexOf("CLASSIFICATION PRIORITY", StringComparison.Ordinal), "SERVICE TOPICS precedes CLASSIFICATION PRIORITY.");
    }

    // Spec 0013 AC24: the routing-only intent is never offered to the model.
    [Fact]
    public void SystemPrompt_ShouldNotOfferServiceRedirect_WhenRead()
    {
        Assert.DoesNotContain("ServiceRedirect", Prompt);
    }

    [Fact]
    public void SystemPrompt_ShouldShowThePendingQuestionExamples()
    {
        // Assert
        Assert.Contains("Pending Follow-up Question: How many nights?", Prompt);
        Assert.Contains("\"Who is modi\"\n\nResult:\n\nOutOfScope", Prompt);
    }

    // Typed with typos: classified by the words the guest meant, never refused for the spelling.
    [Fact]
    public void SystemPrompt_ShouldReadTyposAsTheMeantWords_BeforeTheDefinitions()
    {
        // Arrange
        var prompt = Prompt;

        // Act
        var spelling = prompt.IndexOf("SPELLING MISTAKES", StringComparison.Ordinal);
        var definitions = prompt.IndexOf("INTENT DEFINITIONS", StringComparison.Ordinal);

        // Assert
        Assert.True(spelling >= 0 && spelling < definitions, "SPELLING MISTAKES precedes INTENT DEFINITIONS.");
        Assert.Contains("\"pakage to cancn in decmber\" → \"package to Cancun in December\" → Package", prompt);
        Assert.Contains("Never classify a message as OutOfScope or General only because\nit is misspelled.", prompt);
    }
}
