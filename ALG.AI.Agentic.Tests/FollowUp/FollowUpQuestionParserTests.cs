using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Pins the follow-up parsing moved out of the AgentOrchestrator early-return path, now shared with
/// the package follow-up copy in ConversationStateManager.
/// </summary>
public sealed class FollowUpQuestionParserTests
{
    [Fact]
    public void Parse_ShouldSplitJsonWithArrayOptions()
    {
        // Arrange
        const string raw =
            "{\"question\":\"How long would you like to stay?\",\"options\":[\"3-Night Getaway\",\"4-Night Getaway\",\" \",\"7-Night Escape\"]}";

        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal("How long would you like to stay?", question);
        Assert.Equal(
            new[] { "3-Night Getaway", "4-Night Getaway", "7-Night Escape" },
            options.Select(x => x.Question));
    }

    [Fact]
    public void Parse_ShouldSplitJsonWithCommaSeparatedStringOptions()
    {
        // Arrange
        const string raw =
            "  {\"question\":\"Where would you like to escape to?\",\"options\":\"Discover Antigua, Explore Aruba,\"}  ";

        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal("Where would you like to escape to?", question);
        Assert.Equal(
            new[] { "Discover Antigua", "Explore Aruba" },
            options.Select(x => x.Question));
    }

    [Fact]
    public void Parse_ShouldSplitOptionsTextForm()
    {
        // Arrange
        const string raw = "When would you like to travel? Options: June, July , August";

        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal("When would you like to travel?", question);
        Assert.Equal(
            new[] { "June", "July", "August" },
            options.Select(x => x.Question));
    }

    [Fact]
    public void Parse_ShouldReturnPlainTextUnchanged()
    {
        // Arrange
        const string raw = "Where are you flying from?";

        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal(raw, question);
        Assert.Empty(options);
    }

    [Fact]
    public void Parse_ShouldReturnMalformedJsonUnchanged()
    {
        // Arrange
        const string raw = "{\"question\":\"How long would you like to stay?\",\"options\":[\"3-Night";

        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal(raw, question);
        Assert.Empty(options);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_ShouldReturnEmptyForBlankInput(string? raw)
    {
        // Act
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal(string.Empty, question);
        Assert.Empty(options);
    }

    // Spec 0005 AC17: call C's "field" key.
    private const string FieldJson =
        "{\"question\":\"How long would you like to stay?\",\"options\":[\"3 Nights\",\"7 Nights\"],\"field\":\" nights \"}";
    private const string NoFieldJson =
        "{\"question\":\"How long would you like to stay?\",\"options\":[\"3 Nights\",\"7 Nights\"]}";
    private const string NumberFieldJson =
        "{\"question\":\"How long would you like to stay?\",\"options\":[\"3 Nights\",\"7 Nights\"],\"field\":3}";
    private const string TextForm = "How long would you like to stay? Options: 3 Nights, 7 Nights";
    private const string MalformedJson = "{\"question\":\"How long would you like to stay?\",\"field\":\"nights";

    [Fact]
    public void ParseField_ShouldReturnTrimmedField_WhenJsonHasField()
    {
        // Act
        var field = FollowUpQuestionParser.ParseField(FieldJson);

        // Assert
        Assert.Equal("nights", field);
    }

    [Theory]
    [InlineData(NoFieldJson)]
    [InlineData(NumberFieldJson)]
    [InlineData(TextForm)]
    [InlineData(MalformedJson)]
    [InlineData("[\"field\"]")]
    public void ParseField_ShouldReturnNull_WhenNoStringField(string raw)
    {
        // Act
        var field = FollowUpQuestionParser.ParseField(raw);

        // Assert
        Assert.Null(field);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseField_ShouldReturnNull_ForBlankInput(string? raw)
    {
        // Act
        var field = FollowUpQuestionParser.ParseField(raw);

        // Assert
        Assert.Null(field);
    }

    [Theory]
    [InlineData(FieldJson, "How long would you like to stay?", new[] { "3 Nights", "7 Nights" })]
    [InlineData(NoFieldJson, "How long would you like to stay?", new[] { "3 Nights", "7 Nights" })]
    [InlineData(NumberFieldJson, "How long would you like to stay?", new[] { "3 Nights", "7 Nights" })]
    [InlineData(TextForm, "How long would you like to stay?", new[] { "3 Nights", "7 Nights" })]
    [InlineData(MalformedJson, MalformedJson, new string[0])]
    public void Parse_ShouldBeUnchanged_ForFieldInputs(string raw, string expectedQuestion, string[] expectedOptions)
    {
        // Act: Parse ignores "field" and behaves exactly as before for every ParseField input.
        var (question, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal(expectedQuestion, question);
        Assert.Equal(expectedOptions, options.Select(x => x.Question));
    }

    // ---- Spec 0009 AC12: options with a subtitle ----

    [Fact]
    public void Write_ShouldProjectOptionsAsLowercaseObjects_OmittingANullSublabel()
    {
        // Arrange
        var options = new List<FollowupOptions>
        {
            new() { Question = "Aruba", Sublabel = "Easy-going, sunny and safe to explore alone" },
            new() { Question = "Help me choose" }
        };

        // Act
        var raw = FollowUpQuestionParser.Write("Where are you thinking?", options, FollowUpFields.Destination);

        // Assert
        using var json = System.Text.Json.JsonDocument.Parse(raw);
        var written = json.RootElement.GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(
            new[] { "question", "sublabel" },
            written[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "question" }, written[1].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Aruba", written[0].GetProperty("question").GetString());
        Assert.Equal("destination", FollowUpQuestionParser.ParseField(raw));
    }

    [Fact]
    public void Parse_ShouldRoundTripOptions_WithAndWithoutASublabel()
    {
        // Arrange
        var options = new List<FollowupOptions>
        {
            new() { Question = "Aruba", Sublabel = "Easy-going, sunny and safe to explore alone" },
            new() { Question = "Cancun", Sublabel = "Lively beaches and lots to do on your own" },
            new() { Question = "Help me choose" },
            new() { Question = "See all 14 destinations" }
        };

        // Act
        var (question, parsed) = FollowUpQuestionParser.Parse(
            FollowUpQuestionParser.Write("A solo escape, great idea! Where are you thinking?", options, FollowUpFields.Destination));

        // Assert
        Assert.Equal("A solo escape, great idea! Where are you thinking?", question);
        Assert.Equal(options.Select(o => (o.Question, o.Sublabel)), parsed.Select(o => (o.Question, o.Sublabel)));
    }

    [Fact]
    public void Parse_ShouldReadStringAndObjectItemsTogether_AndSkipOthers()
    {
        // Arrange
        const string raw =
            "{\"question\":\"Where to?\",\"options\":[\"Cancun\",{\"question\":\"Aruba\",\"sublabel\":\"Sunny\"},{\"question\":\"Antigua\"},{\"sublabel\":\"no question\"},42,{\"question\":\" \"}]}";

        // Act
        var (_, options) = FollowUpQuestionParser.Parse(raw);

        // Assert
        Assert.Equal(new[] { "Cancun", "Aruba", "Antigua" }, options.Select(o => o.Question));
        Assert.Equal(new string?[] { null, "Sunny", null }, options.Select(o => o.Sublabel));
    }
}
