using MCPClient.API.Services.Streaming;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Regression sensor for the verbatim move of the answer parsing out of AgentOrchestrator:
/// pins today's chatOld behavior, including the pre-existing quirks.
/// </summary>
public sealed class LlmAnswerParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    public void Parse_ShouldReturnFallback_WhenResponseIsBlank(string? input)
    {
        // Act
        var (answer, disclaimer) = LlmAnswerParser.Parse(input, NullLogger.Instance);

        // Assert
        Assert.Equal("I was unable to generate a response.", answer);
        Assert.Equal(string.Empty, disclaimer);
    }

    [Fact]
    public void Parse_ShouldReadAnswerAndDisclaimer_WhenJsonIsFenced()
    {
        // Act
        var (answer, disclaimer) = LlmAnswerParser.Parse(
            "```json\n{\"answer\":\"Five pools.\",\"disclaimer\":\"Subject to change\"}\n```", NullLogger.Instance);

        // Assert
        Assert.Equal("Five pools.", answer);
        Assert.Equal("Subject to change", disclaimer);
    }

    [Fact]
    public void Parse_ShouldReturnFallbackAndEmptyDisclaimer_WhenAnswerIsNotAString()
    {
        // Act
        var (answer, disclaimer) = LlmAnswerParser.Parse("{\"answer\":5,\"disclaimer\":7}", NullLogger.Instance);

        // Assert
        Assert.Equal(LlmAnswerParser.FallbackAnswer, answer);
        Assert.Equal(string.Empty, disclaimer);
    }

    [Fact]
    public void Parse_ShouldReturnTrimmedText_WhenResponseIsPlain()
    {
        // Act
        var (answer, _) = LlmAnswerParser.Parse("  Hello guest.  ", NullLogger.Instance);

        // Assert
        Assert.Equal("Hello guest.", answer);
    }

    [Fact]
    public void Parse_ShouldReturnCleanedRawTextAndLogWarning_WhenJsonIsInvalid()
    {
        // Arrange
        var logger = new CountingLogger();

        // Act
        var (answer, _) = LlmAnswerParser.Parse("Note: {not json}", logger);

        // Assert: pre-existing behavior; the cleaner keeps only the brace span.
        Assert.Equal("{not json}", answer);
        Assert.Equal(1, logger.Warnings);
    }

    private sealed class CountingLogger : ILogger
    {
        public int Warnings { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings++;
            }
        }
    }

    // ---- Spec 0010 AC28 ----

    [Theory]
    [InlineData("{\"answer\":\"a\",\"nextStep\":\"Want more?\"}", "Want more?")]
    [InlineData("```json\n{\"answer\":\"a\",\"nextStep\":\"Want more?\"}\n```", "Want more?")]
    [InlineData("{\"nextStep\":\"Want more?\"}", "Want more?")]
    [InlineData("{\"answer\":\"a\"}", null)]
    [InlineData("{\"answer\":\"a\",\"nextStep\":\"\"}", null)]
    [InlineData("{\"answer\":\"a\",\"nextStep\":\"   \"}", null)]
    [InlineData("{\"answer\":\"a\",\"nextStep\":5}", null)]
    [InlineData("{\"answer\":\"a\",\"nextStep\":null}", null)]
    [InlineData("{\"answer\":\"a\",\"nextStep\":[\"x\"]}", null)]
    [InlineData("just words", null)]
    [InlineData("{broken", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseNextStep_ShouldReadOptionalField(string? input, string? expected)
    {
        // Act
        var nextStep = LlmAnswerParser.ParseNextStep(input);

        // Assert
        Assert.Equal(expected, nextStep);
    }

    [Fact]
    public void Parse_ShouldIgnoreNextStep()
    {
        // Act
        var (answer, disclaimer) = LlmAnswerParser.Parse("{\"answer\":\"a\",\"disclaimer\":\"d\",\"nextStep\":\"Want more?\"}", NullLogger.Instance);

        // Assert
        Assert.Equal("a", answer);
        Assert.Equal("d", disclaimer);
    }
}
