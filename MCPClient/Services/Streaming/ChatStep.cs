namespace MCPClient.API.Services.Streaming;

/// <summary>
/// One <c>step</c> frame, and one entry of <c>done.steps</c>. <see cref="Detail"/> is declared
/// <c>object?</c> on purpose: System.Text.Json then writes the detail record's runtime type, where
/// <see cref="ChatStepDetail"/> would write only the empty base type.
/// </summary>
public sealed record ChatStep(string Id, string Kind, string State, long? ElapsedMs, object? Detail);
