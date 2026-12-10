namespace MCPClient.API.Services.Advisor;

/// <summary>The model's JSON reply as read, before the checks: every value may be missing.</summary>
public sealed class DestinationAdviceReply
{
    public string? Intro { get; init; }

    public List<DestinationAdviceReplyPick>? Picks { get; init; }
}
