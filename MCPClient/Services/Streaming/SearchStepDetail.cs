namespace MCPClient.API.Services.Streaming;

/// <summary>
/// The <c>search</c> step's completion detail: packages extracted (<paramref name="Count"/>) and
/// packages shown after the three-filled-arguments gate (<paramref name="Shown"/>).
/// </summary>
public sealed record SearchStepDetail(int Count, int Shown) : ChatStepDetail;
