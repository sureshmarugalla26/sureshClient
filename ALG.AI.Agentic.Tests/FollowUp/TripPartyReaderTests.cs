using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.StateManagement.Extractors;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0007 AC18: what the party reader accepts from the model, and what it never logs.</summary>
public sealed class TripPartyReaderTests
{
    private static TripPartyContext Context(string message = "taking mum for her 60th", TripPartyMode mode = TripPartyMode.Full) =>
        new(message, mode, false, "Cancun", "December", null, null);

    private static async Task<(TripPartyRead? Read, FakeChatClient Client, TestLogger<TripPartyReaderOpenAI> Logger)> ReadAsync(
        string? reply, TripPartyContext? context = null, Exception? failure = null)
    {
        var client = new FakeChatClient(reply, failure);
        var logger = new TestLogger<TripPartyReaderOpenAI>();
        var read = await new TripPartyReaderOpenAI(client, logger).ReadAsync(context ?? Context());

        return (read, client, logger);
    }

    [Fact]
    public async Task ReadAsync_ShouldReadPartyOccasionAndQuestion_FromValidJson()
    {
        // Arrange
        const string reply = """{"party":"Family","occasion":"Birthday","question":"Sounds lovely, who is coming along?"}""";

        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.Equal(new TripPartyRead(Party.Family, Occasion.Birthday, "Sounds lovely, who is coming along?"), read);
    }

    [Theory]
    [InlineData("""{"party":"Kids","occasion":null,"question":null}""")]
    [InlineData("""{"party":"1","occasion":"7","question":null}""")]
    [InlineData("""{"party":"","occasion":"Retirement","question":null}""")]
    public async Task ReadAsync_ShouldReturnNullGroups_WhenTheNamesAreUnknown(string reply)
    {
        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.NotNull(read);
        Assert.Null(read.Party);
        Assert.Null(read.Occasion);
    }

    [Fact]
    public async Task ReadAsync_ShouldIgnoreCaseOfNames()
    {
        // Act
        var (read, _, _) = await ReadAsync("""{"party":"couple","occasion":"HONEYMOON","question":null}""");

        // Assert
        Assert.Equal(Party.Couple, read!.Party);
        Assert.Equal(Occasion.Honeymoon, read.Occasion);
    }

    [Fact]
    public async Task ReadAsync_ShouldUseMendedJson_WhenTheReplyIsAlmostJson()
    {
        // Arrange
        var reply = "```json\n{\n  \"party\": \"Friends\",\n  \"occasion\": null,\n}\n```";

        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.NotNull(read);
        Assert.Equal(Party.Friends, read.Party);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"party\": ")]
    [InlineData("")]
    public async Task ReadAsync_ShouldReturnNull_WhenTheReplyCannotBeMended(string reply)
    {
        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.Null(read);
    }

    [Fact]
    public async Task ReadAsync_ShouldDropTheQuestion_WhenItIsNotASingleShortQuestion()
    {
        // Arrange
        var reply = "{\"party\":null,\"occasion\":null,\"question\":\"" + new string('a', 200) + "?\"}";

        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.NotNull(read);
        Assert.Null(read.Question);
    }

    [Fact]
    public async Task ReadAsync_ShouldReturnNull_WhenTheModelFails()
    {
        // Act
        var (read, _, _) = await ReadAsync(null, failure: new InvalidOperationException("model down"));

        // Assert
        Assert.Null(read);
    }

    [Fact]
    public async Task ReadAsync_ShouldPropagateCancellation()
    {
        // Arrange
        var client = new FakeChatClient(null, new OperationCanceledException());

        // Act
        var failure = await Record.ExceptionAsync(() => new TripPartyReaderOpenAI(client, new TestLogger<TripPartyReaderOpenAI>()).ReadAsync(Context()));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    [Fact]
    public async Task ReadAsync_ShouldAskForJsonAndPassTheMessageAsTheUserTurn()
    {
        // Act
        var (_, client, _) = await ReadAsync("""{"party":null,"occasion":null,"question":null}""", Context("me and the lads"));

        // Assert
        Assert.Equal(ChatResponseFormat.Json, client.Options!.ResponseFormat);
        Assert.Contains("me and the lads", client.Messages![^1].Text);
        Assert.Equal(ChatRole.User, client.Messages[^1].Role);
        Assert.Contains("JSON", client.Messages[0].Text);
    }

    // ---- AC33 ----

    [Theory]
    [InlineData("Who is <b>coming</b>?")]
    [InlineData("Who is coming > along?")]
    [InlineData("Who is coming? See http://x?")]
    [InlineData("Who is coming? See HTTPS://x?")]
    [InlineData("Who is coming, see www.x?")]
    public async Task ReadAsync_ShouldDropAQuestionWithMarkupOrALink(string question)
    {
        // Arrange
        var reply = System.Text.Json.JsonSerializer.Serialize(new { party = "Family", occasion = (string?)null, question });

        // Act
        var (read, _, _) = await ReadAsync(reply);

        // Assert
        Assert.NotNull(read);
        Assert.Equal(Party.Family, read.Party);
        Assert.Null(read.Question);
    }

    [Fact]
    public async Task ReadAsync_ShouldCapTheOutputTokens_AndKeepGuestDerivedTripTextOutOfTheSystemMessage()
    {
        // Arrange
        var context = new TripPartyContext("me and the lads", TripPartyMode.Full, true, "Sentinelville Bay", "Sentinember", Party.Friends, null);

        // Act
        var (_, client, _) = await ReadAsync("""{"party":null,"occasion":null,"question":null}""", context);

        // Assert
        Assert.Equal(150, client.Options!.MaxOutputTokens);
        Assert.DoesNotContain("Sentinelville", client.Messages![0].Text);
        Assert.DoesNotContain("Sentinember", client.Messages[0].Text);
        Assert.Contains("Sentinelville Bay", client.Messages[^1].Text);
        Assert.Contains("Sentinember", client.Messages[^1].Text);
        Assert.Contains("me and the lads", client.Messages[^1].Text);
    }

    [Fact]
    public async Task ReadAsync_ShouldNeverLogTheMessageOrTheRead()
    {
        // Arrange
        const string secret = "sentinel-guest-text-71";
        const string reply = """{"party":"Family","occasion":"Birthday","question":"sentinel-question-88?"}""";

        // Act
        var (_, _, logger) = await ReadAsync(reply, Context(secret));

        // Assert
        Assert.NotEmpty(logger.Entries);
        Assert.DoesNotContain(logger.Entries, e => e.Message.Contains(secret) || e.Message.Contains("sentinel-question-88")
            || e.Message.Contains("Family") || e.Message.Contains("Birthday"));
    }

    // ---- AC42 ----

    [Fact]
    public void SystemPrompt_ShouldReadAWeddingOrHoneymoonAsked_AsTheGuestsOwnOccasion()
    {
        // Act
        var prompt = TripPartyReading.SystemPrompt(Context());

        // Assert: the rule, both worked examples, and the rule it qualifies still there.
        Assert.Contains("Asking for wedding resorts, a destination wedding or getting married states the Wedding occasion", prompt);
        Assert.Contains("honeymoon resorts state the Honeymoon occasion", prompt);
        Assert.Contains("\"Wedding resorts under $2,000\" -> party null, occasion Wedding", prompt);
        Assert.Contains("\"honeymoon resorts in Cancun\" -> party Couple, occasion Honeymoon", prompt);
        Assert.Contains("Never infer the party or occasion from a destination, a hotel theme or a budget.", prompt);
    }

    [Fact]
    public void SystemPrompt_ShouldKeepANamedPartnerAsACouple_ForAWeddingOrHoneymoon()
    {
        // Act
        var prompt = TripPartyReading.SystemPrompt(Context());

        // Assert: the wedding's null party only when no partner is named; a named partner stays a Couple.
        Assert.Contains("party stays null only when no partner is named; a named partner (fiance, wife, husband, partner) makes the party Couple", prompt);
        Assert.Contains("\"Wedding resorts under $2,000\" -> party null, occasion Wedding (no partner named)", prompt);
        Assert.Contains("\"my fiance and I are getting married\" -> party Couple, occasion Wedding", prompt);
        Assert.Contains("\"honeymoon resorts in Cancun\" -> party Couple, occasion Honeymoon", prompt);
    }

    [Fact]
    public void SystemPrompt_ShouldCarryWorkedExamples_AndKeepTheNegatives()
    {
        // Act
        var prompt = TripPartyReading.SystemPrompt(Context());

        // Assert: the three statements missed live, each with its answer.
        Assert.Contains("\"me and my wife\" -> party Couple", prompt);
        Assert.Contains("\"travelling solo\" -> party Solo", prompt);
        Assert.Contains("\"our wedding anniversary\" -> party Couple, occasion Anniversary", prompt);

        // The general rules they illustrate.
        Assert.Contains("spouse or partner", prompt);
        Assert.Contains("solo or alone", prompt);
        Assert.Contains("anniversary with no one else named", prompt);

        // And the negatives stay.
        Assert.Contains("\"no kids\" or \"adults only\" does not make a family", prompt);
        Assert.Contains("\"a couple of nights\" does not make a couple", prompt);
        Assert.Contains("Never infer the party or occasion from a destination", prompt);
    }

    [Fact]
    public void SystemPrompt_ShouldNotUseTheReaderForPartyInQuestionOnlyMode()
    {
        // Act
        var prompt = TripPartyReading.SystemPrompt(Context("December 2026", TripPartyMode.QuestionOnly));

        // Assert
        Assert.Contains("Set party and occasion to null", prompt);
    }

    private sealed class FakeChatClient : IChatClient
    {
        private readonly string? _reply;
        private readonly Exception? _failure;

        public FakeChatClient(string? reply, Exception? failure = null)
        {
            _reply = reply;
            _failure = failure;
        }

        public IList<ChatMessage>? Messages { get; private set; }

        public ChatOptions? Options { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Messages = messages.ToList();
            Options = options;

            return _failure is not null
                ? Task.FromException<ChatResponse>(_failure)
                : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _reply ?? string.Empty)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
