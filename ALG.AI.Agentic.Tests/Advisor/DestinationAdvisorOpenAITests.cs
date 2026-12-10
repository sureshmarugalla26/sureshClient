using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Services.Advisor;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>Spec 0009 AC5, AC13 and AC20: one model call, a null on any failure, and nothing private logged or put in the system message.</summary>
public sealed class DestinationAdvisorOpenAITests
{
    private const string SessionId = "session-dest-1";
    private const string GuestSentinel = "guest-sentinel-zq7";
    private const string WhenSentinel = "when-sentinel-k4m";
    private const string NightsSentinel = "nights-sentinel-p2x";
    private const string StyleSentinel = "style-sentinel-v9b";
    private const string PartySentinel = "party-sentinel-r3c";

    // 176 letters and no question: repaired it would be 205 characters.
    private const string LongIntro =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private const string IntroText = "A solo escape, great idea! Where are you thinking?";
    private const string ArubaReason = "Easy-going, sunny and safe to explore alone";
    private const string CancunReason = "Lively beaches and lots to do on your own";

    private const string GoodReply =
        "{\"intro\":\"" + IntroText + "\",\"picks\":[" +
        "{\"destination\":\"Aruba\",\"reason\":\"" + ArubaReason + "\"}," +
        "{\"destination\":\"Cancun\",\"reason\":\"" + CancunReason + "\"}," +
        "{\"destination\":\"saint lucia\",\"reason\":\"Calm and green\"}," +
        "{\"destination\":\"Curacao\",\"reason\":\"Calm and green\"}]}";

    private static readonly DestinationContext Context = new(
        SessionId,
        "I'm looking for a trip with myself " + GuestSentinel,
        "JFK",
        WhenSentinel,
        NightsSentinel,
        PartySentinel,
        StyleSentinel);

    private static DestinationAdvisorOpenAI Advisor(IChatClient client, TestLogger<DestinationAdvisorOpenAI>? logger = null, TimeSpan? timeout = null) =>
        new(
            client,
            Options.Create(new DestinationAdvisorSettings { Timeout = timeout ?? TimeSpan.FromSeconds(5) }),
            logger ?? new TestLogger<DestinationAdvisorOpenAI>());

    [Fact]
    public async Task AdviseAsync_ShouldReturnTheCheckedAdvice_FromOneJsonModeCall()
    {
        // Arrange
        var client = new ReplyChatClient(GoodReply);

        // Act
        var advice = await Advisor(client).AdviseAsync(Context);

        // Assert
        Assert.NotNull(advice);
        Assert.Equal(IntroText, advice!.Intro);
        Assert.Equal(new[] { "Aruba", "Cancun", "Curacao" }, advice.Picks.Select(p => p.Destination));
        Assert.Equal(ArubaReason, advice.Picks[0].Reason);
        Assert.Single(client.Calls);
        Assert.Equal(250, client.Options!.MaxOutputTokens);
        Assert.IsType<ChatResponseFormatJson>(client.Options.ResponseFormat);
    }

    // ---- AC5 ----

    [Fact]
    public async Task AdviseAsync_ShouldReturnNullAndLogTimeout_WhenTheModelIsSlowerThanTheTimeout()
    {
        // Arrange
        var logger = new TestLogger<DestinationAdvisorOpenAI>();
        var client = new ReplyChatClient(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return GoodReply;
        });

        // Act
        var advice = await Advisor(client, logger, TimeSpan.FromMilliseconds(50)).AdviseAsync(Context);

        // Assert
        Assert.Null(advice);
        Assert.Contains(logger.Entries, e => e.Message.Contains("FallbackReason=timeout"));
    }

    [Fact]
    public async Task AdviseAsync_ShouldReturnNullAndLogError_WhenTheModelFails()
    {
        // Arrange
        var logger = new TestLogger<DestinationAdvisorOpenAI>();
        var client = new ReplyChatClient(_ => throw new HttpRequestException("model down"));

        // Act
        var advice = await Advisor(client, logger).AdviseAsync(Context);

        // Assert
        Assert.Null(advice);
        Assert.Contains(logger.Entries, e => e.Message.Contains("FallbackReason=error"));
    }

    [Fact]
    public async Task AdviseAsync_ShouldPropagateCallerCancellation()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var client = new ReplyChatClient(async token =>
        {
            await caller.CancelAsync();
            token.ThrowIfCancellationRequested();
            return GoodReply;
        });

        // Act
        var failure = await Record.ExceptionAsync(() => Advisor(client).AdviseAsync(Context, caller.Token));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    [Theory]
    [InlineData("{\"intro\":\"Where to?\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Atlantis\",\"reason\":\"Sunny\"}]}", "check:picks")]
    [InlineData("{\"intro\":\"Top 3 places?\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Cancun\",\"reason\":\"Lively\"}]}", "check:intro-digit")]
    [InlineData("{\"intro\":\"Try 3 places!\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Cancun\",\"reason\":\"Lively\"}]}", "check:intro-digit")]
    [InlineData("{\"intro\":\"See www.x?\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Cancun\",\"reason\":\"Lively\"}]}", "check:intro-markup")]
    [InlineData("{\"intro\":\"" + LongIntro + "\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Cancun\",\"reason\":\"Lively\"}]}", "check:intro-length")]
    [InlineData("{\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Cancun\",\"reason\":\"Lively\"}]}", "check:intro-json")]
    [InlineData("not json at all", "check:intro-json")]
    public async Task AdviseAsync_ShouldReturnNullAndLogTheFailedCheck_AfterExactlyOneCall(string reply, string reason)
    {
        // Arrange
        var logger = new TestLogger<DestinationAdvisorOpenAI>();
        var client = new ReplyChatClient(reply);

        // Act
        var advice = await Advisor(client, logger).AdviseAsync(Context);

        // Assert
        Assert.Null(advice);
        Assert.Single(client.Calls);
        var line = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains($"FallbackReason={reason}", line.Message);
        Assert.Contains("Used=False", line.Message);
    }

    // ---- AC25: a repaired intro is used, not a fallback ----

    [Fact]
    public async Task AdviseAsync_ShouldUseARepairedIntro_AndLogItAsUsed_WithoutTheText()
    {
        // Arrange
        var logger = new TestLogger<DestinationAdvisorOpenAI>();
        var client = new ReplyChatClient(
            "{\"intro\":\"Great choice for a romantic trip!\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"Sunny\"},{\"destination\":\"Curacao\",\"reason\":\"Calm and green\"}]}");

        // Act
        var advice = await Advisor(client, logger).AdviseAsync(Context);

        // Assert
        Assert.Equal("Great choice for a romantic trip. Where would you like to go?", advice!.Intro);
        Assert.Single(client.Calls);
        var line = Assert.Single(logger.Entries);
        Assert.Contains("Used=True", line.Message);
        Assert.DoesNotContain("romantic", line.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FallbackReason", line.Message);
    }

    // ---- AC13 ----

    [Theory]
    [InlineData(GoodReply)]
    [InlineData("{\"intro\":\"" + IntroText + "\",\"picks\":[{\"destination\":\"Aruba\",\"reason\":\"" + ArubaReason + "\"}]}")]
    public async Task AdviseAsync_ShouldLogTheSessionId_AndNoGuestTextIntroReasonPartyOrStyle(string reply)
    {
        // Arrange
        var logger = new TestLogger<DestinationAdvisorOpenAI>();

        // Act
        await Advisor(new ReplyChatClient(reply), logger).AdviseAsync(Context);

        // Assert
        var line = Assert.Single(logger.Entries);
        Assert.Contains($"SessionId={SessionId}", line.Message);
        Assert.Contains("DurationMs=", line.Message);
        Assert.Contains("Picks=", line.Message);
        foreach (var secret in new[] { GuestSentinel, IntroText, ArubaReason, CancunReason, PartySentinel, StyleSentinel, WhenSentinel, NightsSentinel })
        {
            Assert.DoesNotContain(secret, line.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Null(line.Exception);
    }

    // ---- AC26: the undecided instruction, only when undecided ----

    [Fact]
    public async Task AdviseAsync_ShouldCarryTheUndecidedInstruction_OnlyWhenUndecided()
    {
        // Arrange
        var undecided = new ReplyChatClient(GoodReply);
        var decided = new ReplyChatClient(GoodReply);

        // Act
        await Advisor(undecided).AdviseAsync(Context with { Style = null, Undecided = true });
        await Advisor(decided).AdviseAsync(Context);

        // Assert
        var prompt = string.Join("\n", undecided.LastMessages.Select(m => m.Text));
        Assert.Contains(DestinationAdvisorPrompt.UndecidedInstruction, prompt);
        Assert.DoesNotContain(DestinationAdvisorPrompt.UndecidedInstruction, string.Join("\n", decided.LastMessages.Select(m => m.Text)));
        Assert.Contains("not sure yet", DestinationAdvisorPrompt.UndecidedInstruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("varied", DestinationAdvisorPrompt.UndecidedInstruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fresh", DestinationAdvisorPrompt.UndecidedInstruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No problem if you're not sure yet! Here's a mix of favourites to start with. Which catches your eye?", DestinationAdvisorPrompt.UndecidedInstruction);
        Assert.Contains("begin by acknowledging", DestinationAdvisorPrompt.UndecidedInstruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rather than restating the occasion", DestinationAdvisorPrompt.UndecidedInstruction, StringComparison.OrdinalIgnoreCase);

        // Also the last line of the user message, and only when undecided.
        var undecidedUser = undecided.LastMessages[1].Text;
        Assert.Equal(ChatRole.User, undecided.LastMessages[1].Role);
        Assert.EndsWith(DestinationAdvisorPrompt.UndecidedInstruction, undecidedUser.TrimEnd());
        Assert.Equal(DestinationAdvisorPrompt.UndecidedInstruction, undecidedUser.TrimEnd().Split('\n')[^1]);
        Assert.Contains(GuestSentinel, undecidedUser); // the trip is still there, before it
        Assert.DoesNotContain(DestinationAdvisorPrompt.UndecidedInstruction, decided.LastMessages[1].Text);
        Assert.DoesNotContain(DestinationAdvisorPrompt.UndecidedInstruction, decided.LastMessages[0].Text);
    }

    // ---- AC20 ----

    [Fact]
    public async Task AdviseAsync_ShouldPutGuestDerivedValuesOnlyInTheUserMessage()
    {
        // Arrange
        var client = new ReplyChatClient(GoodReply);

        // Act
        await Advisor(client).AdviseAsync(Context);

        // Assert
        var messages = client.LastMessages;
        Assert.Equal(2, messages.Count);
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Equal(ChatRole.User, messages[1].Role);

        foreach (var value in new[] { GuestSentinel, WhenSentinel, NightsSentinel, StyleSentinel, PartySentinel })
        {
            Assert.DoesNotContain(value, messages[0].Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(value, messages[1].Text, StringComparison.Ordinal);
        }

        Assert.Contains("JFK", messages[1].Text);
    }

    [Fact]
    public async Task AdviseAsync_ShouldGiveTheModelEverySoldDestinationVerbatim_AndTheCarefulWordingRules()
    {
        // Arrange
        var client = new ReplyChatClient(GoodReply);

        // Act
        await Advisor(client).AdviseAsync(Context);

        // Assert
        var system = client.LastMessages[0].Text;
        Assert.All(MCPClient.API.StateManagement.Chat.PackageVocabulary.Destinations, d => Assert.Contains(d, system));
        Assert.Contains("3 to 4", system);
        Assert.Contains("ends with a question", system);
        Assert.Contains("Never write numbers", system);
        Assert.Contains("60 characters", system);
        Assert.Contains("A solo escape, great idea! Where are you thinking of going?", system);
    }
}
