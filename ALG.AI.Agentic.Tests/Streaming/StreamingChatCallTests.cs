using System.Text.Json;
using MCPClient.API.Services.Streaming;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// AC12: streaming call D through the real <see cref="FunctionInvokingChatClient"/>. These turn the
/// two §4.4 library checks (tools run while streaming and surface as content; ToChatResponse()
/// composes like GetResponseAsync) into repeatable tests.
/// </summary>
public sealed class StreamingChatCallTests
{
    private const string ToolName = "GetResortContent";
    private const string PreToolText = "Let me check that resort for you. ";
    private const string ToolNoise = "TOOL ROLE NOISE";

    private int _toolInvocations;

    [Fact]
    public async Task GetAsync_ShouldCallInnerStreamingTwiceAndNeverGetResponse()
    {
        // Arrange
        var inner = new ScriptedChatClient(BuildScripts());
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert
        Assert.Equal(2, inner.StreamingCalls);
        Assert.Equal(0, inner.ResponseCalls);
        Assert.Equal(1, _toolInvocations);
    }

    [Fact]
    public async Task GetAsync_ShouldEmitOneToolsStatusWithPublicLabel()
    {
        // Arrange
        var inner = new ScriptedChatClient(BuildScripts());
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert: the public label, never the internal MCP name.
        var tools = sink.Events.Where(e => e.Step == "tools").ToList();
        Assert.Single(tools);
        Assert.Equal("resort", tools[0].Tool);
    }

    [Fact]
    public async Task GetAsync_ShouldEmitNullToolLabel_WhenToolNameIsUnknown()
    {
        // Arrange
        const string unknownTool = "InternalDiagnosticsTool";
        var inner = new ScriptedChatClient(BuildScripts(unknownTool));
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(unknownTool), sink, CancellationToken.None);

        // Assert
        var tools = sink.Events.Where(e => e.Step == "tools").ToList();
        Assert.Single(tools);
        Assert.Null(tools[0].Tool);
        Assert.DoesNotContain(sink.Events, e => e.Payload.GetRawText().Contains(unknownTool));
    }

    [Theory]
    [InlineData("GetResortContent", "resort")]
    [InlineData("get_restaurant_menu", "menu")]
    [InlineData("GetHotelImages", "images")]
    [InlineData("GetSuggestionPackages", "packages")]
    [InlineData("GetPowerReviewSummary", "reviews")]
    [InlineData("PowerReview", "reviews")]
    [InlineData("getresortcontent", "resort")]
    [InlineData("getPowerReviews", "reviews")]
    [InlineData("SomethingElse", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ToPublicLabel_ShouldMapInternalToolNames(string? toolName, string? expected)
    {
        // Act
        var label = ToolLabels.ToPublicLabel(toolName);

        // Assert
        Assert.Equal(expected, label);
    }

    [Fact]
    public async Task GetAsync_ShouldStreamOnlyTheAnswer_WhenTextPrecedesToolCall()
    {
        // Arrange
        var inner = new ScriptedChatClient(BuildScripts());
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert: the pre-tool text came from its own streamer, and the fresh streamer after the
        // tool emitted only the JSON answer value (no braces, keys or disclaimer).
        var deltas = sink.Deltas.ToList();
        Assert.Equal(PreToolText.TrimEnd() + "Five pools and a spa", string.Concat(deltas));
        Assert.DoesNotContain(deltas, d => d.Contains('{') || d.Contains("disclaimer"));

        var toolsIndex = sink.Events.FindIndex(e => e.Step == "tools");
        var answerDeltaIndex = sink.Events.FindIndex(e => e.Name == "delta" && e.Payload.GetProperty("text").GetString()!.StartsWith("Five"));
        Assert.True(toolsIndex >= 0 && answerDeltaIndex > toolsIndex);

        Assert.Single(sink.Events, e => e.Step == "answering");
        Assert.True(sink.Events.FindIndex(e => e.Step == "answering") < sink.Events.FindIndex(e => e.Name == "delta"));
    }

    [Fact]
    public async Task GetAsync_ShouldIgnoreToolRoleText()
    {
        // Arrange: call 2 opens with a Tool-role update that carries text.
        var scripts = BuildScripts();
        var call2 = new List<ChatResponseUpdate>
        {
            new(ChatRole.Tool, ToolNoise) { MessageId = "noise" }
        };
        call2.AddRange(scripts[1]);
        var inner = new ScriptedChatClient(new[] { scripts[0], call2 });
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert
        Assert.DoesNotContain(sink.Deltas, d => d.Contains(ToolNoise));
        Assert.EndsWith("Five pools and a spa", string.Concat(sink.Deltas));
    }

    [Fact]
    public async Task GetAsync_ShouldReturnFunctionResultContentInMessages()
    {
        // Arrange
        var inner = new ScriptedChatClient(BuildScripts());
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        var response = await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert: what AgentOrchestrator reads at "DETERMINE USED TOOLS".
        var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
        var results = response.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToList();
        Assert.Single(calls);
        Assert.Equal(ToolName, calls[0].Name);
        Assert.Single(results);
        Assert.Equal(calls[0].CallId, results[0].CallId);
        Assert.Contains("\"pools\":5", results[0].Result?.ToString());
    }

    [Fact]
    public async Task GetAsync_ShouldMatchNonStreamingGetResponse()
    {
        // Arrange
        var streamingInner = new ScriptedChatClient(BuildScripts());
        using var streamingClient = new FunctionInvokingChatClient(streamingInner);
        var nonStreamingInner = new ScriptedChatClient(BuildScripts());
        using var nonStreamingClient = new FunctionInvokingChatClient(nonStreamingInner);

        // Act
        var streamed = await StreamingChatCall.GetAsync(
            streamingClient, NewMessages(), NewOptions(), new RecordingChatEventSink(), CancellationToken.None);
        var direct = await nonStreamingClient.GetResponseAsync(NewMessages(), NewOptions(), CancellationToken.None);

        // Assert
        Assert.Equal(2, nonStreamingInner.ResponseCalls);
        Assert.Equal(0, nonStreamingInner.StreamingCalls);
        Assert.Equal(direct.Text, streamed.Text);
        Assert.Equal(Describe(direct), Describe(streamed));
    }

    [Fact]
    public async Task GetAsync_ShouldEmitLookupSteps_PairedByCallId()
    {
        // Arrange: two calls, results arriving in the opposite order, then the answer.
        var longName = new string('L', 200);
        var menuJson = ChatStepDetailsTests.MenuJson("Coco Cafe", "Bayside", "COCO CAFE", longName, "Kimonos", "Neptune's", "Reggae Grill");
        var script = new List<ChatResponseUpdate>
        {
            Call("c1", "GetResortContent"),
            Call("c2", "get_restaurant_menu"),
            ToolResult("c2", new TextContent(menuJson)),
            ToolResult("c1", new TextContent(ResortJson("Beaches Negril"))),
            new(ChatRole.Assistant, "{\"answer\":\"Here you go.\"}") { MessageId = "m2" }
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert
        var labels = sink.Events.Select(Label).ToList();
        Assert.Equal(
            new[]
            {
                "status:tools:resort", "step:lookup-1:running", "status:tools:menu", "step:lookup-2:running",
                "step:lookup-2:done", "step:lookup-1:done", "status:answering", "step:answer:running", "delta"
            },
            labels);

        var lookup1Running = StepFrame(sink, "lookup-1", "running");
        Assert.Equal("{\"target\":\"resort\",\"name\":null,\"count\":null,\"names\":null}", lookup1Running.StepDetail.GetRawText());
        Assert.Equal("menu", StepFrame(sink, "lookup-2", "running").StepDetail.GetProperty("target").GetString());

        var menu = StepFrame(sink, "lookup-2", "done").StepDetail;
        Assert.Equal("menu", menu.GetProperty("target").GetString());
        Assert.Equal(6, menu.GetProperty("count").GetInt32());
        var names = menu.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList();
        Assert.Equal(5, names.Count);
        Assert.Contains(new string('L', 79) + "…", names);
        Assert.Equal(80, names.Single(n => n.StartsWith('L')).Length);

        var resort = StepFrame(sink, "lookup-1", "done").StepDetail;
        Assert.Equal("{\"target\":\"resort\",\"name\":\"Beaches Negril\",\"count\":null,\"names\":null}", resort.GetRawText());
        Assert.Equal(new[] { "lookup-1", "lookup-2", "answer" }, sink.Steps.Select(s => s.Id));
    }

    [Fact]
    public async Task GetAsync_ShouldReadImagesCount()
    {
        // Arrange
        var images = string.Join(",", Enumerable.Range(1, 12).Select(i => $"{{\"imageurl\":\"https://img/{i}.jpg\"}}"));
        var script = new List<ChatResponseUpdate>
        {
            Call("i1", "GetHotelImages"),
            ToolResult("i1", new TextContent($"{{\"hotelImages\":[{images}]}}"))
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert
        var done = StepFrame(sink, "lookup-1", "done").StepDetail;
        Assert.Equal("images", done.GetProperty("target").GetString());
        Assert.Equal(12, done.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task GetAsync_ShouldReadJsonElementStringResult_LikeTextContent()
    {
        // Arrange
        var script = new List<ChatResponseUpdate>
        {
            Call("c1", "GetResortContent"),
            ToolResult("c1", JsonSerializer.SerializeToElement(ResortJson("Beaches Negril")))
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert
        Assert.Equal("Beaches Negril", StepFrame(sink, "lookup-1", "done").StepDetail.GetProperty("name").GetString());
    }

    [Fact]
    public async Task GetAsync_ShouldSetOnlyNullTarget_ForUnknownTool()
    {
        // Arrange
        const string unknownTool = "InternalDiagnosticsTool";
        var script = new List<ChatResponseUpdate>
        {
            Call("c1", unknownTool),
            ToolResult("c1", new TextContent(ResortJson("Beaches Negril")))
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert
        Assert.All(sink.StepFrames, f =>
            Assert.Equal("{\"target\":null,\"name\":null,\"count\":null,\"names\":null}", f.StepDetail.GetRawText()));
        Assert.Equal(2, sink.StepFrames.Count());
        Assert.DoesNotContain(sink.Events, e => e.Payload.GetRawText().Contains(unknownTool));
    }

    [Fact]
    public async Task GetAsync_ShouldIgnoreUnmatchedResult()
    {
        // Arrange
        var script = new List<ChatResponseUpdate>
        {
            Call("c1", "GetResortContent"),
            ToolResult("other", new TextContent(ResortJson("Wrong Resort"))),
            ToolResult(string.Empty, new TextContent(ResortJson("Wrong Resort")))
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert: lookup-1 stays open (the sweep would close it), and nothing else was started.
        var frame = Assert.Single(sink.StepFrames);
        Assert.Equal("running", frame.StepState);
        Assert.DoesNotContain(sink.Events, e => e.Payload.GetRawText().Contains("Wrong Resort"));
    }

    [Fact]
    public async Task GetAsync_ShouldStartOneLookupPerCallId_AndOnePerCallWithoutId()
    {
        // Arrange
        var script = new List<ChatResponseUpdate>
        {
            Call("c1", "GetResortContent"),
            Call("c1", "GetResortContent"),
            // M.E.AI 10.8.3 rejects a null CallId in the constructor, so only empty is reachable.
            Call(string.Empty, "GetHotelImages"),
            Call(string.Empty, "GetHotelImages")
        };
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);

        // Assert: status tools is unchanged (one per call content); lookups are not repeated per CallId.
        Assert.Equal(4, sink.Events.Count(e => e.Step == "tools"));
        Assert.Equal(new[] { "lookup-1", "lookup-2", "lookup-3" }, sink.Steps.Select(s => s.Id));
        Assert.Equal(new[] { "resort", "images", "images" }, sink.StepFrames.Select(f => f.StepDetail.GetProperty("target").GetString()));
    }

    [Fact]
    public async Task GetAsync_ShouldPairLookups_ThroughFunctionInvokingChatClient()
    {
        // Arrange: the real function-invocation loop generates the result for the model's call.
        var inner = new ScriptedChatClient(BuildScripts());
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        await StreamingChatCall.GetAsync(client, NewMessages(), NewOptions(), sink, CancellationToken.None);

        // Assert
        Assert.Equal(1, _toolInvocations);
        var labels = sink.Events.Select(Label).ToList();
        var toolsIndex = labels.IndexOf("status:tools:resort");
        Assert.Equal("step:lookup-1:running", labels[toolsIndex + 1]);
        var doneIndex = labels.IndexOf("step:lookup-1:done");
        Assert.True(doneIndex > toolsIndex + 1);
        Assert.True(doneIndex < sink.Events.FindIndex(e => e.Name == "delta" && e.Payload.GetProperty("text").GetString()!.StartsWith("Five")));
        Assert.Equal("resort", StepFrame(sink, "lookup-1", "done").StepDetail.GetProperty("target").GetString());
    }

    [Fact]
    public async Task FunctionInvokingChatClient_ShouldCreateNotFoundResult_WhenToolsAreEmpty()
    {
        // Arrange: pins spec 0002 AC8's assumption, which does NOT hold on M.E.AI 10.8.3. With
        // ChatOptions.Tools empty (the orchestrator harness has no MCP tools), the function-invoking
        // client still answers an unknown call with a synthesized "not found" result and calls the
        // model again. That is why the "result never arrives" sweep test runs at StreamingChatCall
        // level with a bare ScriptedChatClient (AC8's stated fallback). (When the stream already carries
        // the call's result, it invokes nothing: see the orchestrator's Resort tests.)
        var inner = new ScriptedChatClient(new[]
        {
            new List<ChatResponseUpdate>
            {
                new(ChatRole.Assistant, "Checking. ") { MessageId = "m1" },
                Call("c1", "GetResortContent")
            },
            new List<ChatResponseUpdate> { new(ChatRole.Assistant, "Done.") { MessageId = "m2" } }
        });
        using var client = new FunctionInvokingChatClient(inner);
        var sink = new RecordingChatEventSink();

        // Act
        var response = await StreamingChatCall.GetAsync(
            client, NewMessages(), new ChatOptions { Tools = new List<AITool>() }, sink, CancellationToken.None);

        // Assert
        Assert.Equal(2, inner.StreamingCalls);
        var result = Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
        Assert.Equal("c1", result.CallId);
        Assert.Contains("not found", Assert.IsType<string>(result.Result));

        // The lookup still completes, with only its target: the error text is never sent.
        var done = Assert.Single(sink.StepFrames, f => f.StepId == "lookup-1" && f.StepState == "done");
        Assert.Equal("{\"target\":\"resort\",\"name\":null,\"count\":null,\"names\":null}", done.StepDetail.GetRawText());
    }

    [Fact]
    public async Task GetAsync_ThenSweep_ShouldCompleteLookupWithoutResult_AndListItInDone()
    {
        // Arrange: AC8 fallback. A bare client (no function invocation) so the call's result never arrives.
        var script = new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, "Let me check. ") { MessageId = "m1" },
            Call("c1", "get_restaurant_menu"),
            new(ChatRole.Assistant, "{\"answer\":\"Here is the menu.\"}") { MessageId = "m2" }
        };
        var sink = new RecordingChatEventSink();
        await StreamingChatCall.GetAsync(new ScriptedChatClient(new[] { script }), NewMessages(), new ChatOptions(), sink, CancellationToken.None);
        var openBeforeSweep = sink.Steps.Where(s => s.State == "running").Select(s => s.Id).ToList();

        // Act: what AgentOrchestrator.HandleAsync does after publishing.
        await sink.CompleteOpenStepsAsync(CancellationToken.None);
        await sink.CompleteAsync("done", ChatResponseEventPublisher.CreateDonePayload(
            new MCPClient.API.Models.Chat.ChatResponse { Status = 200, Data = new() }, sink.Steps), CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "answer", "lookup-1" }, openBeforeSweep);
        var labels = sink.Events.Select(Label).ToList();
        Assert.Equal(new[] { "step:answer:done", "step:lookup-1:done", "done" }, labels.TakeLast(3));
        var lookupDone = StepFrame(sink, "lookup-1", "done");
        Assert.Equal(StepFrame(sink, "lookup-1", "running").StepDetail.GetRawText(), lookupDone.StepDetail.GetRawText());

        var steps = sink.Events[^1].Payload.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(new[] { "answer", "lookup-1" }, steps.Select(s => s.GetProperty("id").GetString()));
        Assert.All(steps, s => Assert.Equal("done", s.GetProperty("state").GetString()));
        Assert.Equal(
            sink.StepFrames.Where(f => f.StepState == "done").Select(f => f.Payload.GetRawText()).OrderBy(x => x, StringComparer.Ordinal),
            steps.Select(s => s.GetRawText()).OrderBy(x => x, StringComparer.Ordinal));
    }

    private static string Label(RecordedEvent e) => e.Name switch
    {
        "status" when e.Tool is not null => $"status:{e.Step}:{e.Tool}",
        "status" => $"status:{e.Step}",
        "step" => $"step:{e.StepId}:{e.StepState}",
        _ => e.Name
    };

    private static RecordedEvent StepFrame(RecordingChatEventSink sink, string id, string state) =>
        sink.StepFrames.Single(f => f.StepId == id && f.StepState == state);

    public static ChatResponseUpdate Call(string callId, string name) =>
        new(ChatRole.Assistant, new List<AIContent>
        {
            new FunctionCallContent(callId, name, new Dictionary<string, object?> { ["hotelCode"] = "123" })
        }) { MessageId = "m1" };

    public static ChatResponseUpdate ToolResult(string callId, object? result) =>
        new(ChatRole.Tool, new List<AIContent> { new FunctionResultContent(callId, result) }) { MessageId = "t-" + callId };

    public static string ResortJson(string resortName) =>
        "{\"response\":\"ok\",\"content\":{\"basicInfo\":{\"hotelCode\":\"BNG\",\"hotelName\":\"Beaches Negril Resort\",\"resortName\":"
        + JsonSerializer.Serialize(resortName) + "},\"pools\":5}}";

    private static List<string> Describe(ChatResponse response)
    {
        return response.Messages
            .Select(m => $"{m.Role}:{string.Join(",", m.Contents.Select(c => c.GetType().Name))}")
            .ToList();
    }

    private static List<ChatMessage> NewMessages()
    {
        return new List<ChatMessage>
        {
            new(ChatRole.System, "You are Shelly."),
            new(ChatRole.User, "Tell me about the pools at hotel 123.")
        };
    }

    private ChatOptions NewOptions(string toolName = ToolName)
    {
        var tool = AIFunctionFactory.Create(
            (string hotelCode) =>
            {
                Interlocked.Increment(ref _toolInvocations);
                return "{\"pools\":5}";
            },
            toolName);

        return new ChatOptions { Tools = new List<AITool> { tool } };
    }

    /// <summary>Call 1: some text, then a tool call. Call 2: a JSON answer split over chunks.</summary>
    private static IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> BuildScripts(string toolName = ToolName)
    {
        var call1 = new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, "Let me check ") { MessageId = "m1" },
            new(ChatRole.Assistant, "that resort for you. ") { MessageId = "m1" },
            new(ChatRole.Assistant, new List<AIContent>
            {
                new FunctionCallContent("call-1", toolName, new Dictionary<string, object?> { ["hotelCode"] = "123" })
            }) { MessageId = "m1" }
        };

        var call2 = new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, "{\"ans") { MessageId = "m2" },
            new(ChatRole.Assistant, "wer\":\"Five pools") { MessageId = "m2" },
            new(ChatRole.Assistant, " and a spa\",\"disclaimer\":\"Subject to change\"}") { MessageId = "m2" }
        };

        return new IReadOnlyList<ChatResponseUpdate>[] { call1, call2 };
    }
}
