using MCPClient.API.Interfaces;
using Microsoft.Extensions.AI;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Streaming variant of the tool-calling model call (call D). Enumerates the stream once, forwards
/// the reply text as deltas and each tool call as <c>status tools</c> plus a <c>lookup-N</c> step,
/// completes that step when the result with the same <c>CallId</c> arrives, and returns the same
/// <see cref="ChatResponse"/> composition as <c>GetResponseAsync</c> by buffering the updates.
/// </summary>
public static class StreamingChatCall
{
    public static async Task<ChatResponse> GetAsync(
        IChatClient client,
        IList<ChatMessage> messages,
        ChatOptions options,
        IChatEventSink sink,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(sink);

        var updates = new List<ChatResponseUpdate>();
        var streamer = new JsonAnswerStreamer();

        // CallId -> (lookup step id, tool name): a result carries no tool name of its own.
        var lookups = new Dictionary<string, (string LookupId, string? ToolName)>(StringComparer.Ordinal);
        var lookupCount = 0;

        await foreach (var update in client
                           .GetStreamingResponseAsync(messages, options, cancellationToken)
                           .WithCancellation(cancellationToken))
        {
            updates.Add(update);

            var isToolRole = update.Role == ChatRole.Tool;

            foreach (var content in update.Contents)
            {
                switch (content)
                {
                    case FunctionCallContent functionCall:
                        // A new assistant message follows the tool round-trip: start a fresh streamer.
                        await sink.DeltaAsync(streamer.Complete(), cancellationToken);
                        streamer = new JsonAnswerStreamer();
                        await sink.StatusAsync("tools", ToolLabels.ToPublicLabel(functionCall.Name), cancellationToken);

                        if (string.IsNullOrEmpty(functionCall.CallId) || !lookups.ContainsKey(functionCall.CallId))
                        {
                            var lookupId = ChatStepKinds.LookupId(++lookupCount);

                            await sink.StepStartedAsync(
                                lookupId,
                                ChatStepKinds.Lookup,
                                ChatStepDetails.LookupStarted(functionCall.Name),
                                cancellationToken);

                            if (!string.IsNullOrEmpty(functionCall.CallId))
                            {
                                lookups[functionCall.CallId] = (lookupId, functionCall.Name);
                            }
                        }

                        break;

                    case FunctionResultContent functionResult:
                        await sink.DeltaAsync(streamer.Complete(), cancellationToken);
                        streamer = new JsonAnswerStreamer();

                        if (!string.IsNullOrEmpty(functionResult.CallId)
                            && lookups.TryGetValue(functionResult.CallId, out var lookup))
                        {
                            await sink.StepCompletedAsync(
                                lookup.LookupId,
                                ChatStepDetails.LookupCompleted(lookup.ToolName, functionResult),
                                cancellationToken);
                        }

                        break;

                    case TextContent text when !isToolRole:
                        foreach (var piece in streamer.Push(text.Text))
                        {
                            await sink.DeltaAsync(piece, cancellationToken);
                        }

                        break;
                }
            }
        }

        await sink.DeltaAsync(streamer.Complete(), cancellationToken);

        return updates.ToChatResponse();
    }
}
