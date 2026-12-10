using System.Text.Json;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// The orchestrator overload end to end in-process: event sequences (AC2), save order, the
/// streaming-only pre-save check (AC13 / Save order), and chatOld parity (regression sensor for AC8).
/// </summary>
public sealed class AgentOrchestratorStreamingTests
{
    private const string Prompt = "Tell me about the pools.";

    [Fact]
    public async Task HandleAsync_ShouldStreamGeneralTurn_ThenSaveThenDone()
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("```json\n{\"answer\":\"Five ", "pools and ", "a spa.\",\"disclaimer\":\"d\"}\n```"));
        var savedAtEvent = new Dictionary<string, int>();
        var sink = new RecordingChatEventSink(onWrite: e => savedAtEvent[e.Name] = harness.SavedMessageCount);

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert (0001 sequence, read without spec 0002's step frames)
        var events = sink.NonStepEvents;
        Assert.Equal("intent", events[0].Step);
        Assert.DoesNotContain(events, e => e.Step == "extracting");
        Assert.Equal("answering", events[1].Step);
        Assert.True(sink.Deltas.Count() > 1);
        Assert.Equal("Five pools and a spa.", string.Concat(sink.Deltas));
        Assert.Equal("done", sink.Events[^1].Name);
        Assert.Single(sink.Events, e => e.Terminal);
        Assert.Equal(response.Data.Assistant, sink.Events[^1].Payload.GetProperty("assistant").GetString());
        // The fixed disclaimer: the model's own "disclaimer" is not used.
        Assert.Equal(new MCPClient.API.Models.Chat.ChatResponseData().Disclaimer, sink.Events[^1].Payload.GetProperty("disclaimer").GetString());

        Assert.Equal(1, harness.Inner.StreamingCalls);
        Assert.Equal(0, harness.Inner.ResponseCalls);
        Assert.Equal(0, savedAtEvent["delta"]);
        Assert.Equal(2, savedAtEvent["done"]);
        Assert.Equal(1, harness.SavedLines);
    }

    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Greeting)]
    [InlineData(UserIntent.OutOfScope)]
    [InlineData(UserIntent.Resort)]
    public async Task HandleAsync_ShouldReturnAndSaveSameAsChatOld_WhenStreaming(UserIntent intent)
    {
        // Arrange
        string[] chunks = { "{\"answer\":\"Here is ", "what I found.\"}" };
        var chatOld = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript(chunks));
        var streaming = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript(chunks));
        var sink = new RecordingChatEventSink();

        // Act
        var oldResponse = await chatOld.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None);
        var streamResponse = await streaming.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert: same envelope, and the same {answer, data} saved with default serializer options.
        Assert.Equal(JsonSerializer.Serialize(oldResponse), JsonSerializer.Serialize(streamResponse));
        Assert.Equal(1, chatOld.SavedLines);
        Assert.Equal(1, streaming.SavedLines);

        var oldSaved = chatOld.Memory.Get(OrchestratorHarness.SessionId)!.Messages;
        var streamSaved = streaming.Memory.Get(OrchestratorHarness.SessionId)!.Messages;
        Assert.Equal(new[] { "user", "assistant" }, oldSaved.Select(m => m.Role));
        Assert.Equal(oldSaved.Select(m => m.Content), streamSaved.Select(m => m.Content));
        // Spec 0012 AC5: saved history leaves out ResortContent (and package Excursions), so the saved
        // JSON is the default serialisation minus that key. It was the whole default serialisation before.
        var expectedSaved = JsonSerializer.Serialize(new { answer = oldResponse.Data.Assistant, data = oldResponse.Data });
        Assert.Contains(",\"ResortContent\":null", expectedSaved);
        Assert.Equal(expectedSaved.Replace(",\"ResortContent\":null", ""), oldSaved[1].Content);

        Assert.Equal(0, chatOld.Inner.StreamingCalls);
        Assert.Equal(streaming.Inner.StreamingCalls, chatOld.Inner.ResponseCalls);
        Assert.Equal(oldResponse.Data.Assistant, sink.Events[^1].Payload.GetProperty("assistant").GetString());
    }

    [Fact]
    public async Task HandleAsync_ShouldEmitGreetingSequence()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"), sink, CancellationToken.None);

        // Assert
        Assert.Equal(
            new[] { "status:intent", "status:answering", "delta", "followups", "done" },
            sink.NonStepEvents.Select(Label));
        Assert.Equal("Welcome! Great to have you here.", sink.Deltas.Single());
        Assert.Equal(0, harness.Inner.StreamingCalls + harness.Inner.ResponseCalls);
        Assert.Equal(1, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldEmitPackageFollowUpSequence()
    {
        // Arrange
        var packageState = new PackageConversationState
        {
            ReadyForMcp = false,
            FilledArguments = 1,
            MissingArguments = new List<string> { "destination" },
            FollowUpQuestion = "Where would you like to escape to? Options: Cancun, Aruba"
        };
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: packageState);
        var sink = new RecordingChatEventSink();

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "a beach trip", OrchestratorHarness.Origin, OrchestratorHarness.Request("a beach trip"), sink, CancellationToken.None);

        // Assert
        Assert.Equal(
            new[] { "status:intent", "status:extracting", "status:answering", "delta", "followups", "done" },
            sink.NonStepEvents.Select(Label));
        Assert.Equal("Where would you like to escape to?", sink.Deltas.Single());
        var followups = sink.Events.Single(e => e.Name == "followups").Payload;
        Assert.Equal("Where would you like to escape to?", followups.GetProperty("followUpQuestion").GetString());
        Assert.Equal(2, followups.GetProperty("followupOptions").GetArrayLength());
        Assert.Equal(response.Data.Assistant, sink.Events[^1].Payload.GetProperty("assistant").GetString());
        Assert.Equal(1, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldSendNoAnsweringOrDelta_WhenPackageFollowUpTextIsEmpty()
    {
        // Arrange
        var packageState = new PackageConversationState { ReadyForMcp = false, FilledArguments = 0, FollowUpQuestion = null };
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: packageState);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "trip", OrchestratorHarness.Origin, OrchestratorHarness.Request("trip"), sink, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status:intent", "status:extracting", "done" }, sink.NonStepEvents.Select(Label));
    }

    [Theory]
    [InlineData(UserIntent.Resort)]
    [InlineData(UserIntent.RestaurantMenu)]
    [InlineData(UserIntent.PowerReview)]
    public async Task HandleAsync_ShouldEmitExtracting_AfterIntent_ForExtractingIntents(UserIntent intent)
    {
        // Arrange
        var harness = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript("Sure."));
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status:intent", "status:extracting", "status:answering", "delta", "done" }, sink.NonStepEvents.Select(Label));
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowAndNotSave_WhenSinkFaultsBeforeSave()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, OrchestratorHarness.AnswerScript("Hello there."));
        var sink = new FaultingSink();

        // Act
        var exception = await Record.ExceptionAsync(() => harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(0, harness.SavedLines);
        Assert.Equal(0, harness.SavedMessageCount);
        Assert.False(sink.Completed);
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowAndNotSave_WhenCancelledWhileStreaming()
    {
        // Arrange: the client goes away while the content events are written.
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        using var cts = new CancellationTokenSource();
        var sink = new RecordingChatEventSink(onWrite: e =>
        {
            if (e.Name == "followups")
            {
                cts.Cancel();
            }
        });

        // Act
        var exception = await Record.ExceptionAsync(() => harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"), sink, cts.Token));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(0, harness.SavedLines);
        Assert.DoesNotContain(sink.Events, e => e.Terminal);
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowAndNotSave_WhenCallDFailsAfterDeltas()
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("First words ", "and more ", "never sent"),
            beforeStreamedUpdate: (call, update) =>
            {
                if (update == 2)
                {
                    throw new InvalidOperationException("model failed");
                }
            });
        var sink = new RecordingChatEventSink();

        // Act
        var exception = await Record.ExceptionAsync(() => harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.NotEmpty(sink.Deltas);
        Assert.DoesNotContain(sink.Events, e => e.Terminal);
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldDelegateWithNullSink_ForExistingSignature()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"));

        // Assert
        Assert.Equal(200, response.Status);
        Assert.Equal("Welcome! Great to have you here.", response.Data.Assistant);
        Assert.Null(response.Data.GreetingResponse);
        Assert.Equal(1, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldStillSave_ForChatOld_WhenTokenIsCancelledAfterModelCall()
    {
        // Arrange: chatOld keeps saving even if its client has gone (pre-save check is streaming only).
        using var cts = new CancellationTokenSource();
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("Hello there."),
            beforeStreamedUpdate: (_, _) => cts.Cancel());

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), cts.Token);

        // Assert
        Assert.True(cts.IsCancellationRequested);
        Assert.Equal("Hello there.", response.Data.Assistant);
        Assert.Equal(1, harness.SavedLines);
    }

    // ====================================================================
    // Spec 0002: step events
    // ====================================================================

    private static readonly string[] DataEvents = { "packages", "powerPackages", "resortContent", "hotelImages", "restaurantMenu", "followups" };

    [Fact]
    public async Task HandleAsync_ShouldEmitUnderstandStep_BeforeExtracting()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: FollowUpState());
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "a beach trip", OrchestratorHarness.Origin, OrchestratorHarness.Request("a beach trip"), sink, CancellationToken.None);

        // Assert
        var labels = sink.Events.Where(e => e.Name != "delta" && !DataEvents.Contains(e.Name)).Select(StepLabel).ToList();
        Assert.Equal(
            new[] { "status:intent", "step:understand:running", "step:understand:done", "status:extracting", "step:tripDetails:running" },
            labels.Take(5));
        Assert.Equal("{\"intent\":\"package\"}", StepFrame(sink, "understand", "done").StepDetail.GetRawText());
        Assert.Equal(JsonValueKind.Null, StepFrame(sink, "understand", "running").StepDetail.ValueKind);
    }

    [Fact]
    public async Task HandleAsync_ShouldEmitNoTripDetails_ForGeneral()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, OrchestratorHarness.AnswerScript("{\"answer\":\"Sure.\"}"));
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        Assert.Equal("general", StepFrame(sink, "understand", "done").StepDetail.GetProperty("intent").GetString());
        Assert.DoesNotContain(sink.StepFrames, f => f.StepId == "tripDetails");
        Assert.DoesNotContain(sink.Events, e => e.Step == "extracting");
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task HandleAsync_ShouldCompleteTripDetails_BeforeSearchToolsOrAnswer(int filledArguments, bool needsMoreDetails)
    {
        // Arrange: every allow-listed field set; the follow-up path (the ready path needs a live MCP server).
        var packageState = ChatStepDetailsTests.FullPackageState();
        packageState.MissingArguments = new List<string> { "Destination", "Bogus", "destination" };
        packageState.FilledArguments = filledArguments;
        packageState.ReadyForMcp = false;
        packageState.FollowUpQuestion = "When would you like to travel?";
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: packageState);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "Cancun in March", OrchestratorHarness.Origin, OrchestratorHarness.Request("Cancun in March"), sink, CancellationToken.None);

        // Assert
        var detail = StepFrame(sink, "tripDetails", "done").StepDetail;
        Assert.Equal(ChatStepDetailsTests.TripPropertyNames, detail.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Cancún", detail.GetProperty("destinationName").GetString());
        Assert.Equal("CUN", detail.GetProperty("destinationCode").GetString());
        Assert.Equal("JFK", detail.GetProperty("originCode").GetString());
        Assert.Equal("7", detail.GetProperty("nights").GetString());
        Assert.Equal("Adults only", detail.GetProperty("themes").GetString());
        Assert.Equal(new[] { "destination" }, detail.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(needsMoreDetails, detail.GetProperty("needsMoreDetails").GetBoolean());
        AssertTripDoneBefore(sink, e => e.Step is "searching" or "tools" or "answering");
        AssertTripDoneBefore(sink, e => e.Name == "done");
    }

    [Fact]
    public async Task HandleAsync_ShouldCompleteTripDetails_ForPowerReview_BeforeToolsOrAnswer()
    {
        // Arrange
        var packageState = ChatStepDetailsTests.FullPackageState();
        packageState.MissingArguments = new List<string> { "Destination" };
        packageState.FilledArguments = 0;
        var harness = new OrchestratorHarness(UserIntent.PowerReview, OrchestratorHarness.AnswerScript("{\"answer\":\"Reviews.\"}"), packageState);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        var detail = StepFrame(sink, "tripDetails", "done").StepDetail;
        Assert.Equal("Cancún", detail.GetProperty("destinationName").GetString());
        Assert.Equal(0, detail.GetProperty("missing").GetArrayLength());
        Assert.False(detail.GetProperty("needsMoreDetails").GetBoolean());
        AssertTripDoneBefore(sink, e => e.Step is "searching" or "tools" or "answering");
        AssertTripDoneBefore(sink, e => e.Name == "done");
    }

    [Fact]
    public async Task HandleAsync_ShouldCompleteTripDetails_ForResort_BeforeDataEvents()
    {
        // Arrange
        var resortState = new ResortConversationState { SessionId = OrchestratorHarness.SessionId, HotelName = "Beaches Negril" };
        var harness = new OrchestratorHarness(UserIntent.Resort, ResortScripts(), resortState: resortState);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        var detail = StepFrame(sink, "tripDetails", "done").StepDetail;
        Assert.Equal("Beaches Negril", detail.GetProperty("hotelName").GetString());
        AssertAllEmptyExcept(detail, "hotelName");
        Assert.Contains(sink.Events, e => e.Name == "followups");
        AssertTripDoneBefore(sink, e => e.Name == "followups");
        AssertTripDoneBefore(sink, e => e.Name == "done");
        Assert.Equal("Beaches Negril", StepFrame(sink, "lookup-1", "done").StepDetail.GetProperty("name").GetString());

        // The stream carried c1's result, so the function-invoking client made no second model call.
        Assert.Equal(1, harness.Inner.StreamingCalls);
    }

    [Fact]
    public async Task HandleAsync_ShouldCompleteTripDetails_ForRestaurantMenu_WithEmptyValues()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.RestaurantMenu, OrchestratorHarness.AnswerScript("{\"answer\":\"Menus.\"}"));
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        AssertAllEmptyExcept(StepFrame(sink, "tripDetails", "done").StepDetail);
        AssertTripDoneBefore(sink, e => e.Name == "done");
    }

    [Fact]
    public async Task HandleAsync_ShouldStartAnswerStep_AfterAnsweringStatus()
    {
        // Arrange: a turn with a data event (followups) so the sweep's position can be checked.
        var harness = new OrchestratorHarness(UserIntent.Resort, ResortScripts());
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        var labels = sink.Events.Select(StepLabel).ToList();
        var answering = labels.IndexOf("status:answering");
        Assert.Equal("step:answer:running", labels[answering + 1]);
        Assert.Equal("delta", labels[answering + 2]);
        Assert.Equal(answering + 2, labels.IndexOf("delta"));

        var answerDone = labels.IndexOf("step:answer:done");
        var lastData = labels.FindLastIndex(l => DataEvents.Contains(l));
        Assert.True(lastData >= 0);
        Assert.True(answerDone > lastData, string.Join(", ", labels));
        Assert.Equal(labels.Count - 1, labels.IndexOf("done"));
        Assert.True(answerDone < labels.Count - 1);
    }

    [Fact]
    public async Task HandleAsync_ShouldStartAnswerStep_AfterAnsweringStatus_ForGeneral()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, OrchestratorHarness.AnswerScript("{\"answer\":\"Five ", "pools.\"}"));
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        Assert.Equal(
            new[]
            {
                "status:intent", "step:understand:running", "step:understand:done", "status:answering",
                "step:answer:running", "delta", "delta", "step:answer:done", "done"
            },
            sink.Events.Select(StepLabel));
    }

    [Fact]
    public async Task HandleAsync_ShouldSendNoAnswerStep_WhenNoDelta()
    {
        // Arrange
        var packageState = new PackageConversationState { ReadyForMcp = false, FilledArguments = 0, FollowUpQuestion = null };
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: packageState);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "trip", OrchestratorHarness.Origin, OrchestratorHarness.Request("trip"), sink, CancellationToken.None);

        // Assert
        Assert.DoesNotContain(sink.StepFrames, f => f.StepId == "answer");
        Assert.Equal(new[] { "understand", "tripDetails" }, DoneSteps(sink).Select(s => s.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task HandleAsync_ShouldSweepOpenStepsAndListThemInDone()
    {
        // Arrange: a Resort turn whose lookup result never arrives (bare client, AC8 fallback).
        var script = new List<ChatResponseUpdate>
        {
            StreamingChatCallTests.Call("c1", "GetResortContent"),
            new(ChatRole.Assistant, "{\"answer\":\"Here is what I found.\"}") { MessageId = "a2" }
        };
        var harness = new OrchestratorHarness(UserIntent.Resort, new IReadOnlyList<ChatResponseUpdate>[] { script }, invokeFunctions: false);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        var steps = DoneSteps(sink);
        var startOrder = sink.StepFrames.Where(f => f.StepState == "running").Select(f => f.StepId).ToList();
        Assert.Equal(new[] { "understand", "tripDetails", "lookup-1", "answer" }, startOrder);
        Assert.Equal(startOrder, steps.Select(s => s.GetProperty("id").GetString()));
        Assert.All(steps, s => Assert.Equal("done", s.GetProperty("state").GetString()));
        Assert.All(steps, s => Assert.True(s.GetProperty("elapsedMs").GetInt64() >= 0));

        foreach (var step in steps)
        {
            var frame = StepFrame(sink, step.GetProperty("id").GetString()!, "done");
            Assert.Equal(frame.Payload.GetRawText(), step.GetRawText());
        }

        Assert.All(sink.StepFrames, f => Assert.True(sink.Events.IndexOf(f) < sink.Events.Count - 1));
        Assert.Single(sink.StepFrames, f => f.StepId == "answer" && f.StepState == "done");

        // lookup-1 was closed by the sweep, keeping its start detail, after the data events and before done.
        var labels = sink.Events.Select(StepLabel).ToList();
        Assert.Equal(new[] { "step:lookup-1:done", "step:answer:done", "done" }, labels.TakeLast(3));
        Assert.Equal(
            StepFrame(sink, "lookup-1", "running").StepDetail.GetRawText(),
            StepFrame(sink, "lookup-1", "done").StepDetail.GetRawText());
        Assert.Equal("{\"target\":\"resort\",\"name\":null,\"count\":null,\"names\":null}", StepFrame(sink, "lookup-1", "done").StepDetail.GetRawText());
    }

    [Fact]
    public async Task HandleAsync_ShouldListCompletedLookupInDone_ThroughFunctionInvokingChatClient()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Resort, ResortScripts());
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        var steps = DoneSteps(sink);
        Assert.Equal(new[] { "understand", "tripDetails", "lookup-1", "answer" }, steps.Select(s => s.GetProperty("id").GetString()));
        Assert.Equal("Beaches Negril", steps[2].GetProperty("detail").GetProperty("name").GetString());
        Assert.All(steps, s => Assert.Equal(StepFrame(sink, s.GetProperty("id").GetString()!, "done").Payload.GetRawText(), s.GetRawText()));
        Assert.Equal("Here is what I found.", string.Concat(sink.Deltas));
        Assert.Equal(1, harness.Inner.StreamingCalls);
    }

    [Fact]
    public async Task HandleAsync_ShouldListGreetingSteps()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var sink = new RecordingChatEventSink();

        // Act
        await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"), sink, CancellationToken.None);

        // Assert
        var steps = DoneSteps(sink);
        Assert.Equal(new[] { "understand", "answer" }, steps.Select(s => s.GetProperty("id").GetString()));
        Assert.Equal("{\"intent\":\"greeting\"}", steps[0].GetProperty("detail").GetRawText());
        Assert.Equal(JsonValueKind.Null, steps[1].GetProperty("detail").ValueKind);
        Assert.All(steps, s => Assert.Equal("done", s.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task HandleAsync_ShouldNotSweepOrSendSteps_WhenCallDFails()
    {
        // Arrange: call D writes text, starts a lookup, writes more text, then fails. The bare client
        // is needed: the function-invoking client holds the stream back from a call until it has a result.
        var script = new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, "Let me look that up. ") { MessageId = "m1" },
            StreamingChatCallTests.Call("c1", "GetResortContent"),
            new(ChatRole.Assistant, "Still ") { MessageId = "m2" },
            new(ChatRole.Assistant, "working ") { MessageId = "m2" },
            new(ChatRole.Assistant, "never sent") { MessageId = "m2" }
        };
        var harness = new OrchestratorHarness(
            UserIntent.General,
            new IReadOnlyList<ChatResponseUpdate>[] { script },
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 4)
                {
                    throw new InvalidOperationException("model failed");
                }
            },
            invokeFunctions: false);
        var sink = new RecordingChatEventSink();

        // Act
        var exception = await Record.ExceptionAsync(() => harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains(sink.StepFrames, f => f.StepId == "lookup-1" && f.StepState == "running");
        Assert.True(sink.Deltas.Count() >= 2);
        Assert.DoesNotContain(sink.StepFrames, f => f.StepId is "lookup-1" or "answer" && f.StepState == "done");
        Assert.DoesNotContain(sink.Events, e => e.Terminal);
        Assert.DoesNotContain(sink.Events, e => e.Payload.ValueKind == JsonValueKind.Object && e.Payload.TryGetProperty("steps", out _));
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldNeverSendSentinels_InStepFrames()
    {
        // Turn 1: a package follow-up turn.
        var packageState = new PackageConversationState
        {
            ReadyForMcp = false,
            FilledArguments = 1,
            Destination = "Cancún",
            MissingArguments = new List<string> { "TravelDate" },
            Restaurants = "SENTINEL-restaurants",
            ExcludedDestinations = "SENTINEL-xdest",
            ExcludedThemes = "SENTINEL-xthemes",
            ExcludedAmenities = "SENTINEL-xamenities",
            ExcludedActivities = "SENTINEL-xactivities",
            ExcludedHotelNames = "SENTINEL-xhotels",
            ExcludedNights = "SENTINEL-xnights",
            ExcludedOrigins = "SENTINEL-xorigins",
            FollowUpQuestion = "SENTINEL-followup? Options: SENTINEL-option"
        };
        var turn1 = new OrchestratorHarness(UserIntent.Package, packageState: packageState);
        var sink1 = new RecordingChatEventSink();
        const string prompt1 = "SENTINEL-prompt-one beach trip";
        var request1 = OrchestratorHarness.Request(prompt1);
        request1.AnonymousId = "SENTINEL-anonymous";

        await turn1.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, prompt1, OrchestratorHarness.Origin, request1, sink1, CancellationToken.None);

        // Turn 2: a Resort turn with tool arguments and a menu result carrying sentinels.
        var resortState = new ResortConversationState
        {
            SessionId = OrchestratorHarness.SessionId,
            HotelName = "Beaches Negril",
            HotelCode = "SENTINEL-hotelcode",
            SearchText = "SENTINEL-searchtext"
        };
        var call1 = new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, new List<AIContent>
            {
                new FunctionCallContent("c1", "GetResortContent", new Dictionary<string, object?> { ["hotelCode"] = "SENTINEL-arg-resort" }),
                new FunctionCallContent("c2", "get_restaurant_menu", new Dictionary<string, object?> { ["hotelCode"] = "SENTINEL-arg-menu" })
            }) { MessageId = "m1" },
            StreamingChatCallTests.ToolResult("c1", new TextContent(StreamingChatCallTests.ResortJson("Beaches Negril"))),
            StreamingChatCallTests.ToolResult("c2", new TextContent(
                "{\"data\":[{\"restaurantName\":\"Coco Cafe\",\"description\":\"SENTINEL-description\"}]}")),
            AnswerUpdates("SENTINEL-model-text Here you go.")[0]
        };
        var turn2 = new OrchestratorHarness(
            UserIntent.Resort,
            new IReadOnlyList<ChatResponseUpdate>[] { call1 },
            resortState: resortState);
        var sink2 = new RecordingChatEventSink();
        const string prompt2 = "SENTINEL-prompt-two pools?";

        await turn2.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, prompt2, OrchestratorHarness.Origin, OrchestratorHarness.Request(prompt2), sink2, CancellationToken.None);

        // Assert
        foreach (var sink in new[] { sink1, sink2 })
        {
            var stepText = string.Join("\n", sink.StepFrames.Select(f => f.Payload.GetRawText()))
                + "\n" + sink.Events.Single(e => e.Name == "done").Payload.GetProperty("steps").GetRawText();

            Assert.DoesNotContain("SENTINEL", stepText);
            Assert.DoesNotContain(OrchestratorHarness.SessionId, stepText);
        }

        // The turns did carry their values: the frames are not trivially empty.
        Assert.Equal("Cancún", StepFrame(sink1, "tripDetails", "done").StepDetail.GetProperty("destinationName").GetString());
        Assert.Equal(new[] { "Coco Cafe" }, StepFrame(sink2, "lookup-2", "done").StepDetail.GetProperty("names").EnumerateArray().Select(n => n.GetString()));
        Assert.Contains(sink2.Events, e => e.Payload.GetRawText().Contains("SENTINEL-model-text"));
    }

    [Theory]
    [InlineData(UserIntent.Greeting)]
    [InlineData(UserIntent.Resort)]
    public async Task HandleAsync_ShouldNotAddSteps_ToChatOldResponseOrSavedContent(UserIntent intent)
    {
        // Arrange
        var harness = new OrchestratorHarness(intent, ResortScripts());

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        var serialized = JsonSerializer.Serialize(response);
        var mvcSerialized = JsonSerializer.Serialize(response, RecordingChatEventSink.SerializerOptions);
        var saved = harness.Memory.Get(OrchestratorHarness.SessionId)!.Messages.Select(m => m.Content).ToList();
        Assert.DoesNotContain("\"steps\"", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"steps\"", mvcSerialized, StringComparison.OrdinalIgnoreCase);
        Assert.All(saved, c => Assert.DoesNotContain("\"steps\"", c, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldNotFetchTools_ForGreetingAndPackageFollowUp()
    {
        // Arrange (spec 0003 AC5): the catalog is fetched only on the paths that use tools.
        var greeting = new OrchestratorHarness(UserIntent.Greeting, toolSource: ToolCatalog.FakeMcpToolSource.WithShellyTools());
        var followUp = new OrchestratorHarness(UserIntent.Package, packageState: FollowUpState(), toolSource: ToolCatalog.FakeMcpToolSource.WithShellyTools());
        var ready = new OrchestratorHarness(
            UserIntent.Package,
            packageState: new PackageConversationState { ReadyForMcp = true, FilledArguments = 4, DestinationCode = "CUN" },
            toolSource: ToolCatalog.FakeMcpToolSource.WithShellyTools());

        // Act
        await greeting.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);
        await followUp.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);
        var readyResponse = await ready.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);

        // Assert
        Assert.Equal(0, greeting.ToolSource.ConnectCalls);
        Assert.Equal(0, followUp.ToolSource.ConnectCalls);
        Assert.Equal(1, ready.ToolSource.ConnectCalls);
        Assert.Equal(1, ready.ToolSource.ListCalls);
        Assert.Equal(1, ready.ToolSource.ToolInvocations);
        Assert.Equal(2, readyResponse.Data.Packages.Count);
    }

    private static PackageConversationState FollowUpState() => new()
    {
        ReadyForMcp = false,
        FilledArguments = 1,
        MissingArguments = new List<string> { "destination" },
        FollowUpQuestion = "Where would you like to escape to? Options: Cancun, Aruba"
    };

    /// <summary>
    /// Call D for a Resort turn: a GetResortContent call, its Tool-role result, then the answer. The
    /// stream already carries the call's result, so the harness's function-invoking client does not
    /// invoke anything or call the model again (one streaming call).
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> ResortScripts() => new IReadOnlyList<ChatResponseUpdate>[]
    {
        new List<ChatResponseUpdate>
        {
            StreamingChatCallTests.Call("c1", "GetResortContent"),
            StreamingChatCallTests.ToolResult("c1", new TextContent(StreamingChatCallTests.ResortJson("Beaches Negril"))),
            AnswerUpdates("Here is what I found.")[0]
        }
    };

    private static List<ChatResponseUpdate> AnswerUpdates(string answer) => new()
    {
        new(ChatRole.Assistant, "{\"answer\":" + JsonSerializer.Serialize(answer) + "}") { MessageId = "a2" }
    };

    private static string StepLabel(RecordedEvent e) => e.Name switch
    {
        "status" => $"status:{e.Step}",
        "step" => $"step:{e.StepId}:{e.StepState}",
        _ => e.Name
    };

    private static RecordedEvent StepFrame(RecordingChatEventSink sink, string id, string state) =>
        sink.StepFrames.Single(f => f.StepId == id && f.StepState == state);

    private static List<JsonElement> DoneSteps(RecordingChatEventSink sink) =>
        sink.Events.Single(e => e.Name == "done").Payload.GetProperty("steps").EnumerateArray().ToList();

    private static void AssertTripDoneBefore(RecordingChatEventSink sink, Func<RecordedEvent, bool> later)
    {
        var tripDone = sink.Events.FindIndex(e => e.StepId == "tripDetails" && e.StepState == "done");
        Assert.True(tripDone >= 0, "tripDetails was not completed");

        var first = sink.Events.FindIndex(e => later(e));
        Assert.True(first < 0 || tripDone < first, string.Join(", ", sink.Events.Select(StepLabel)));
    }

    private static void AssertAllEmptyExcept(JsonElement detail, params string[] except)
    {
        Assert.Equal(ChatStepDetailsTests.TripPropertyNames, detail.EnumerateObject().Select(p => p.Name));

        foreach (var property in detail.EnumerateObject().Where(p => !except.Contains(p.Name)))
        {
            switch (property.Name)
            {
                case "missing":
                    Assert.Equal(0, property.Value.GetArrayLength());
                    break;
                case "needsMoreDetails":
                    Assert.False(property.Value.GetBoolean());
                    break;
                default:
                    Assert.Equal(JsonValueKind.Null, property.Value.ValueKind);
                    break;
            }
        }
    }

    private static string Label(RecordedEvent e) => e.Name == "status" ? $"status:{e.Step}" : e.Name;

    /// <summary>A streaming sink whose writes fail after the first delta, like a dropped connection.</summary>
    private sealed class FaultingSink : ChatEventSinkBase
    {
        public override bool IsStreaming => true;

        public bool Completed { get; private set; }

        protected override Task WriteAsync(string name, object payload, bool terminal, CancellationToken cancellationToken)
        {
            if (name == "delta")
            {
                IsFaulted = true;
            }

            if (terminal && !IsFaulted)
            {
                Completed = true;
            }

            return Task.CompletedTask;
        }
    }
}
