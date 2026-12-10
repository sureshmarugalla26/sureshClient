using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.Advisor;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>Spec 0007 AC23 and AC27 (the advisor's part): a failed model call or check is a null, never an error.</summary>
public sealed class PackageAdvisorOpenAITests
{
    private static readonly AdvisorInput Input = AdvisorInput.From(
        [
            new Package { OnlyHotelName = "Riu Cancun", HotelName = "Riu Cancun All Inclusive", PackagePrice = "812", Nights = "7" },
            new Package { OnlyHotelName = "Sandos", HotelName = "Sandos Cancun", PackagePrice = "900", Nights = "7" }
        ],
        new PackageConversationState { Destination = "Cancun", Month = "December", Party = Party.Family },
        false,
        "Found 2 packages in Cancun in December, from $812 per person.");

    private static PackageAdvisorOpenAI Advisor(IChatClient client, TestLogger<PackageAdvisorOpenAI>? logger = null, TimeSpan? timeout = null) =>
        new(client, Options.Create(new PackageAdvisorSettings { Timeout = timeout ?? TimeSpan.FromSeconds(5) }), logger ?? new TestLogger<PackageAdvisorOpenAI>());

    [Fact]
    public async Task AdviseAsync_ShouldReturnTheReply_WhenItPassesTheChecks()
    {
        // Arrange
        var client = new ReplyChatClient("  For a family, Riu Cancun at $812 has plenty to do.  ");

        // Act
        var advice = await Advisor(client).AdviseAsync(Input);

        // Assert
        Assert.Equal("For a family, Riu Cancun at $812 has plenty to do.", advice);
        Assert.Equal(ChatRole.System, client.LastMessages[0].Role);
        Assert.Contains("a family with kids", client.LastMessages[1].Text);
        Assert.Contains("Sandos", client.LastMessages[1].Text);
    }

    [Fact]
    public async Task AdviseAsync_ShouldAskForAtMostFortyWordsInTwoSentences_AndCapTheOutputTokens()
    {
        // Arrange
        var client = new ReplyChatClient("Riu Cancun is a fine family pick.");

        // Act
        await Advisor(client).AdviseAsync(Input);

        // Assert
        Assert.Equal(120, client.Options!.MaxOutputTokens);
        Assert.Contains("At most 2 sentences", client.LastMessages[0].Text);
        Assert.Contains("at most 40 words", client.LastMessages[0].Text);
    }

    [Fact]
    public async Task AdviseAsync_ShouldReturnNullAndLogCheck_WhenTheReplyQuotesAPriceItWasNotShown()
    {
        // Arrange
        var logger = new TestLogger<PackageAdvisorOpenAI>();

        // Act
        var advice = await Advisor(new ReplyChatClient("Riu Cancun at $499 is a steal."), logger).AdviseAsync(Input);

        // Assert
        Assert.Null(advice);
        Assert.Contains(logger.Entries, e => e.Message.Contains("AdvisorFallbackReason=check:price"));
    }

    [Theory]
    [InlineData("Riu Cancun at $499 is a steal.", "check:price")]
    [InlineData("   ", "check:length")]
    [InlineData("Riu Cancun is the **best** pick.", "check:markup")]
    [InlineData("Riu Cancun, see <a>here</a>.", "check:markup")]
    public async Task AdviseAsync_ShouldLogWhichCheckFailed_WithoutTheText(string reply, string reason)
    {
        // Arrange
        var logger = new TestLogger<PackageAdvisorOpenAI>();

        // Act
        var advice = await Advisor(new ReplyChatClient(reply), logger).AdviseAsync(Input);

        // Assert
        Assert.Null(advice);
        var line = Assert.Single(logger.Entries);
        Assert.Contains($"AdvisorFallbackReason={reason},", line.Message);
        Assert.DoesNotContain("Riu", line.Message);
    }

    [Fact]
    public async Task AdviseAsync_ShouldLogCheckWords_ForTooLongAReply()
    {
        // Arrange
        var logger = new TestLogger<PackageAdvisorOpenAI>();
        var reply = "Riu " + string.Join(' ', Enumerable.Repeat("fun", 70));

        // Act
        await Advisor(new ReplyChatClient(reply), logger).AdviseAsync(Input);

        // Assert
        Assert.Contains("AdvisorFallbackReason=check:words,", Assert.Single(logger.Entries).Message);
    }

    [Fact]
    public async Task AdviseAsync_ShouldLogCheckHotel_ForAHotelBeyondTheSix()
    {
        // Arrange: eight results, the reply names the eighth.
        var packages = Enumerable.Range(0, 8)
            .Select(i => new Package { OnlyHotelName = $"Resort{i}", HotelName = $"Resort{i} Cancun", PackagePrice = "900" })
            .ToList();
        var input = AdvisorInput.From(packages, new PackageConversationState(), false, "Found 8 packages.");
        var logger = new TestLogger<PackageAdvisorOpenAI>();

        // Act
        var advice = await Advisor(new ReplyChatClient("Resort7 is lovely."), logger).AdviseAsync(input);

        // Assert
        Assert.Null(advice);
        Assert.Contains("AdvisorFallbackReason=check:hotel,", Assert.Single(logger.Entries).Message);
    }

    [Fact]
    public async Task AdviseAsync_ShouldReturnNull_WhenTheModelIsTooSlow()
    {
        // Arrange
        var client = new ReplyChatClient(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return "never";
        });
        var logger = new TestLogger<PackageAdvisorOpenAI>();

        // Act
        // Bounded: a timeout that stopped working fails here instead of hanging the run.
        var advice = await Advisor(client, logger, TimeSpan.FromMilliseconds(50)).AdviseAsync(Input).WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Null(advice);
        Assert.Contains(logger.Entries, e => e.Message.Contains("AdvisorFallbackReason=timeout"));
    }

    [Fact]
    public async Task AdviseAsync_ShouldReturnNull_WhenTheModelFails()
    {
        // Arrange
        var client = new ReplyChatClient(_ => throw new InvalidOperationException("model down"));
        var logger = new TestLogger<PackageAdvisorOpenAI>();

        // Act
        var advice = await Advisor(client, logger).AdviseAsync(Input);

        // Assert
        Assert.Null(advice);
        Assert.Contains(logger.Entries, e => e.Message.Contains("AdvisorFallbackReason=error"));
    }

    [Fact]
    public async Task AdviseAsync_ShouldPropagateCallerCancellation()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var client = new ReplyChatClient(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return "never";
        });

        // Act
        var pending = Advisor(client).AdviseAsync(Input, caller.Token);
        await caller.CancelAsync();
        var failure = await Record.ExceptionAsync(() => pending);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    [Fact]
    public async Task AdviseAsync_ShouldNotLogGeneratedTextOrTheParty()
    {
        // Arrange
        var logger = new TestLogger<PackageAdvisorOpenAI>();
        var client = new ReplyChatClient("SENTINEL-ADVICE-42 Riu Cancun is a fine family pick.");

        // Act
        var used = await Advisor(client, logger).AdviseAsync(Input);
        var dropped = await Advisor(new ReplyChatClient("SENTINEL-ADVICE-43 costs $1."), logger).AdviseAsync(Input);

        // Assert
        Assert.NotNull(used);
        Assert.Null(dropped);
        Assert.NotEmpty(logger.Entries);
        Assert.DoesNotContain(logger.Entries, e => e.Message.Contains("SENTINEL") || e.Message.Contains("Family", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("family"));
    }
}
