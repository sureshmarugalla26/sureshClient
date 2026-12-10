namespace MCPClient.API.Services.Advisor;

/// <summary>One pick as the model wrote it, before the checks.</summary>
public sealed class DestinationAdviceReplyPick
{
    public string? Destination { get; init; }

    public string? Reason { get; init; }
}
