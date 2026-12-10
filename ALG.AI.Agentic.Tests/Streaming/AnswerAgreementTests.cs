using MCPClient.API.Services.Streaming;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>AC4: the streamed text agrees with LlmAnswerParser over a shared corpus.</summary>
public sealed class AnswerAgreementTests
{
    public static TheoryData<string> AgreeingFixtures => new()
    {
        // plain text
        "Grace Bay has calm, shallow water that is great for kids.",
        "Line one.\nLine two.\n\nLine four.",
        // JSON with a string answer
        "{\"answer\":\"The resort has five pools.\",\"disclaimer\":\"Subject to change\"}",
        "{\"disclaimer\":\"Prices vary\",\"answer\":\"Breakfast is included.\",\"extra\":{\"nested\":[1,2,{\"answer\":\"no\"}]}}",
        "{ \"answer\" : \"spaced out\" , \"n\": 3 }",
        // fenced JSON
        "```json\n{\"answer\":\"Fenced lower.\"}\n```",
        "```JSON\n{\"answer\":\"Fenced upper.\",\"disclaimer\":\"d\"}\n```",
        "```javascript\n{\"answer\":\"Any info string.\"}\n```",
        // escapes
        "{\"answer\":\"Quote \\\" slash \\/ back \\\\ tab \\t nl \\n cr \\r ff \\f bs \\b caf\\u00e9 \\ud83d\\ude00\"}",
        // surrounding whitespace, including after the fence line
        "   \n  {\"answer\":\"  keeps inner spaces  \"}  \n ",
        "  ```json   \n\n\t {\"answer\":\"after fence whitespace\"}\n\n```  \n",
        "\n\n  Plain text with surrounding whitespace.   \n\t",
        "```text\nFenced plain text.\n```",
        // unicode written directly
        "{\"answer\":\"Direct 😀 emoji and café\"}",
    };

    [Theory]
    [MemberData(nameof(AgreeingFixtures))]
    public void Concat_ShouldEqualParsedAnswer_WhenFedOneCharAtATime(string fixture)
    {
        // Arrange
        var expected = LlmAnswerParser.Parse(fixture, NullLogger.Instance).Answer;

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(fixture));

        // Assert
        Assert.Equal(expected, streamed);
    }

    [Theory]
    [MemberData(nameof(AgreeingFixtures))]
    public void Concat_ShouldEqualParsedAnswer_WhenFedRandomChunks(string fixture)
    {
        // Arrange
        var expected = LlmAnswerParser.Parse(fixture, NullLogger.Instance).Answer;

        for (var seed = 1; seed <= 25; seed++)
        {
            // Act
            var streamed = StreamerHarness.Concat(StreamerHarness.RandomChunks(fixture, seed));

            // Assert
            Assert.Equal(expected, streamed);
        }
    }

    [Fact]
    public void Concat_ShouldBeEmpty_WhenJsonHasNoStringAnswer()
    {
        // Arrange
        const string fixture = "{\"result\":\"x\",\"answer\":null}";

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(fixture));

        // Assert: no deltas; the publisher's fallback delta carries the parser text.
        Assert.Equal(string.Empty, streamed);
        Assert.Equal(LlmAnswerParser.FallbackAnswer, LlmAnswerParser.Parse(fixture, NullLogger.Instance).Answer);
    }

    [Theory]
    [InlineData("Sure! {\"answer\":\"x\"}", "x")]
    [InlineData("I like {curly} braces", "{curly}")]
    public void Concat_ShouldBeRawStream_WhenProseSurroundsBraces(string fixture, string parsed)
    {
        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(fixture));

        // Assert: documented divergence; done carries the parser's text.
        Assert.Equal(fixture, streamed);
        Assert.Equal(parsed, LlmAnswerParser.Parse(fixture, NullLogger.Instance).Answer);
    }

    [Fact]
    public void Concat_ShouldStreamAnswer_WhenJsonIsInvalid()
    {
        // Arrange: truncated object.
        const string fixture = "{\"answer\":\"partial\"";

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(fixture));

        // Assert: done carries the cleaned raw text.
        Assert.Equal("partial", streamed);
        Assert.Equal(fixture, LlmAnswerParser.Parse(fixture, NullLogger.Instance).Answer);
    }
}
