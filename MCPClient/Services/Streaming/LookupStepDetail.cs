namespace MCPClient.API.Services.Streaming;

/// <summary>
/// A <c>lookup</c> step's detail. <paramref name="Target"/> is the public tool label; the other
/// fields are read from the tool result and are null when it has no such value.
/// </summary>
public sealed record LookupStepDetail(string? Target, string? Name, int? Count, IReadOnlyList<string>? Names) : ChatStepDetail;
