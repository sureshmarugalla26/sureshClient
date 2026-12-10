namespace MCPClient.API.Services.Advisor;

/// <summary>The checked advice: an opening line ending in a question, and two to four picks.</summary>
public sealed record DestinationAdvice(string Intro, IReadOnlyList<DestinationPick> Picks);
