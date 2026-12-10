using MCPClient.API.Services.Streaming;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>AC5: streamer details.</summary>
public sealed class JsonAnswerStreamerTests
{
    [Fact]
    public void Push_ShouldDecodeEscapes_WhenSplitInsideEscapes()
    {
        // Arrange: one split inside \" and one between \u00 and e9.
        var chunks = new[]
        {
            "{\"answer\":\"Five \\",
            "\"great\\\" pools\\nand a caf\\u00",
            "e9\",\"disclaimer\":\"Subject to change\"}"
        };

        // Act
        var pieces = StreamerHarness.Run(chunks);

        // Assert
        Assert.Equal("Five \"great\" pools\nand a café", string.Concat(pieces));
        Assert.Equal("Five ", pieces[0]);
        Assert.DoesNotContain(pieces, p => p.Contains('\\') || p.Contains("disclaimer"));
    }

    [Fact]
    public void Push_ShouldEmitSurrogatePairOnlyWhenWhole_WhenEscapePairIsSplit()
    {
        // Arrange: 😀 = 😀, split between and inside the two escapes.
        var chunks = new[] { "{\"answer\":\"Hi \\uD8", "3D", "\\uDE", "00!\"}" };

        // Act
        var pieces = StreamerHarness.Run(chunks);

        // Assert
        Assert.Equal("Hi 😀!", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
        Assert.Contains("😀!", pieces);
    }

    [Theory]
    [InlineData("{\"answer\":null}")]
    [InlineData("{\"answer\":5}")]
    [InlineData("{\"answer\":{\"text\":\"x\"}}")]
    public void Push_ShouldEmitNothing_WhenAnswerIsNotAString(string input)
    {
        // Act
        var pieces = StreamerHarness.Run(StreamerHarness.SingleChars(input));

        // Assert
        Assert.Empty(pieces);
    }

    [Fact]
    public void Push_ShouldEmitFirstAnswer_WhenAnswerKeyIsDuplicated()
    {
        // Arrange
        const string input = "{\"answer\":\"first\",\"answer\":\"second\"}";

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(input));
        var parsed = LlmAnswerParser.Parse(input, NullLogger.Instance).Answer;

        // Assert: documented divergence; done carries the parser's (last) value.
        Assert.Equal("first", streamed);
        Assert.Equal("second", parsed);
    }

    [Fact]
    public void Push_ShouldSkipWhitespaceAfterFence()
    {
        // Arrange
        const string input = "```json\n\n   \n{\"answer\":\"x\"}\n```";

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(input));

        // Assert
        Assert.Equal("x", streamed);
    }

    [Fact]
    public void Push_ShouldEmitNothing_WhenFenceHasNoNewline()
    {
        // Arrange
        const string input = "```json{\"answer\":\"x\"}```";

        // Act
        var pieces = StreamerHarness.Run(new[] { input });

        // Assert: done (and the publisher's fallback delta) carry the parser's text.
        Assert.Empty(pieces);
        Assert.Equal("x", LlmAnswerParser.Parse(input, NullLogger.Instance).Answer);
    }

    [Fact]
    public void Push_ShouldHoldUnpairedSurrogate_InPlainText()
    {
        // Arrange
        var streamer = new JsonAnswerStreamer();

        // Act
        var first = streamer.Push("Hello \uD83D").ToList();
        var second = streamer.Push("\uDE00 there").ToList();
        var tail = streamer.Complete();

        // Assert
        Assert.Equal(new[] { "Hello" }, first);
        Assert.Equal(" 😀 there", string.Concat(second));
        Assert.Equal(string.Empty, tail);
        Assert.All(first.Concat(second), AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldReplaceUnpairedHighSurrogate_WhenNextCharacterIsNotItsPair()
    {
        // Arrange: an unpaired high surrogate mid-text, followed by ordinary text in the next chunk.
        var chunks = new[] { "Hi \uD83D", "X more" };

        // Act
        var pieces = StreamerHarness.Run(chunks);

        // Assert
        Assert.Equal("Hi \uFFFDX more", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldReplaceUnpairedHighSurrogate_WithinOneChunk()
    {
        // Act
        var pieces = StreamerHarness.Run(new[] { "a\uD83Db\uD83D \uD83D\uDE00c" });

        // Assert
        Assert.Equal("a\uFFFDb\uFFFD \uD83D\uDE00c", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldReplaceLoneLowSurrogate_InPlainText()
    {
        // Act
        var pieces = StreamerHarness.Run(new[] { "Hi ", "\uDE00", " there" });

        // Assert
        Assert.Equal("Hi \uFFFD there", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldReplaceLoneLowSurrogate_InJsonEscape()
    {
        // Arrange: a JSON \uDE00 escape with no preceding high surrogate.
        var chunks = new[] { "{\"answer\":\"Hi \\uDE", "00 there\"}" };

        // Act
        var pieces = StreamerHarness.Run(chunks);

        // Assert
        Assert.Equal("Hi \uFFFD there", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldReplaceUnpairedHighSurrogate_InJsonEscape()
    {
        // Act
        var pieces = StreamerHarness.Run(new[] { "{\"answer\":\"Hi \\uD83DX more\"}" });

        // Assert
        Assert.Equal("Hi \uFFFDX more", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Theory]
    [InlineData("{\"answer\":\"Hi \\uD83D\"}")]
    [InlineData("{\"answer\":\"Hi |\\uD83D|\"}")]
    [InlineData("{\"answer\":\"Hi \\uD8|3D\"|}")]
    [InlineData("{\"answer\":\"Hi \\|uD83D|\"|}")]
    public void Push_ShouldReplaceHeldHighSurrogate_WhenAnswerStringCloses(string splitInput)
    {
        // Arrange: '|' marks the chunk boundaries around a high escape right before the closing quote.
        var chunks = splitInput.Split('|');

        // Act
        var pieces = StreamerHarness.Run(chunks);

        // Assert
        Assert.Equal("Hi \uFFFD", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("\n")]
    [InlineData("\t")]
    [InlineData(" \n\t ")]
    public void Complete_ShouldReplaceHeldHighSurrogate_WhenOnlyTrailingWhitespaceFollows(string trailing)
    {
        // Arrange
        var streamer = new JsonAnswerStreamer();

        // Act
        var pieces = streamer.Push("Hi \uD83D").ToList();
        pieces.AddRange(streamer.Push(trailing));
        pieces.Add(streamer.Complete());

        // Assert: U+FFFD, and the trailing whitespace is still trimmed.
        Assert.Equal("Hi \uFFFD", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Complete_ShouldDropHeldHighSurrogate()
    {
        // Act
        var pieces = StreamerHarness.Run(new[] { "Hi there \uD83D" });

        // Assert
        Assert.Equal("Hi there", string.Concat(pieces));
        Assert.All(pieces, AssertNoLoneSurrogate);
    }

    [Fact]
    public void Push_ShouldDropFenceAndTrailingSpaces_WhenPlainTextIsFenced()
    {
        // Arrange
        const string input = "```text\nHello there,\nguest\n```   ";

        // Act
        var pieces = StreamerHarness.Run(StreamerHarness.SingleChars(input));

        // Assert
        Assert.Equal("Hello there,\nguest", string.Concat(pieces));
        Assert.DoesNotContain(pieces, p => p.Contains('`'));
    }

    [Fact]
    public void Push_ShouldEmitFenceUnchanged_WhenTextIsNotFenced()
    {
        // Arrange
        const string input = "Wrap code in ``` like this ``` please";

        // Act
        var streamed = StreamerHarness.Concat(StreamerHarness.SingleChars(input));

        // Assert
        Assert.Equal(input, streamed);
    }

    private static void AssertNoLoneSurrogate(string piece)
    {
        for (var i = 0; i < piece.Length; i++)
        {
            if (char.IsHighSurrogate(piece[i]))
            {
                Assert.True(i + 1 < piece.Length && char.IsLowSurrogate(piece[i + 1]), "lone high surrogate emitted");
                i++;
            }
            else
            {
                Assert.False(char.IsLowSurrogate(piece[i]), "lone low surrogate emitted");
            }
        }
    }
}
