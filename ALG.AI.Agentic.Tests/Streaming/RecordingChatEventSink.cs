using System.Text.Json;
using MCPClient.API.Services.Streaming;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>Records every event, serialized with the same options the SSE endpoint uses.</summary>
public sealed class RecordingChatEventSink : ChatEventSinkBase
{
    public static readonly JsonSerializerOptions SerializerOptions =
        new Microsoft.AspNetCore.Mvc.JsonOptions().JsonSerializerOptions;

    private readonly bool _isStreaming;
    private readonly Action<RecordedEvent>? _onWrite;

    /// <param name="onWrite">Called after each event is recorded (to observe ordering or cancel mid-turn).</param>
    /// <param name="timeProvider">The clock for step elapsed times (spec 0002); the system clock when null.</param>
    public RecordingChatEventSink(bool isStreaming = true, Action<RecordedEvent>? onWrite = null, TimeProvider? timeProvider = null)
        : base(timeProvider)
    {
        _isStreaming = isStreaming;
        _onWrite = onWrite;
    }

    public override bool IsStreaming => _isStreaming;

    public List<RecordedEvent> Events { get; } = new();

    /// <summary>The recorded <c>step</c> frames (named so as not to hide the inherited <c>Steps</c>).</summary>
    public IEnumerable<RecordedEvent> StepFrames => Events.Where(e => e.Name == "step");

    /// <summary>Every event except <c>step</c> frames: what a 0001 client sees (spec 0002 AC13).</summary>
    public List<RecordedEvent> NonStepEvents => Events.Where(e => e.Name != "step").ToList();

    public IEnumerable<string> Deltas =>
        Events.Where(e => e.Name == "delta").Select(e => e.Payload.GetProperty("text").GetString() ?? string.Empty);

    protected override Task WriteAsync(string name, object payload, bool terminal, CancellationToken cancellationToken)
    {
        var element = JsonSerializer.SerializeToElement(payload, SerializerOptions);
        var recorded = new RecordedEvent(name, element, terminal);
        Events.Add(recorded);
        _onWrite?.Invoke(recorded);
        return Task.CompletedTask;
    }
}

public sealed record RecordedEvent(string Name, JsonElement Payload, bool Terminal)
{
    public string? Step => Name == "status" ? Payload.GetProperty("step").GetString() : null;

    public string? Tool => Name == "status" ? Payload.GetProperty("tool").GetString() : null;

    public string? StepId => Name == "step" ? Payload.GetProperty("id").GetString() : null;

    public string? StepState => Name == "step" ? Payload.GetProperty("state").GetString() : null;

    public JsonElement StepDetail => Name == "step" ? Payload.GetProperty("detail") : default;
}
