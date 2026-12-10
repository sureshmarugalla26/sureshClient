using MCPClient.API.Models.Resort;

namespace MCPClient.API.Interfaces;

/// <summary>"Ask Shelly about this resort" (spec 0006, second slice): answers from one resort's details only.</summary>
public interface IResortQuestionService
{
    /// <summary>The answer, or null when the resort has no details to answer from.</summary>
    Task<ResortAnswer?> AskAsync(string hotelCode, string? destinationCode, string question, CancellationToken cancellationToken = default);
}
