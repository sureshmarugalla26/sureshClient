namespace MCPClient.API.StateManagement.Models;

/// <summary>When the package follow-up question (call C) is generated (spec 0003 C2).</summary>
public enum PackageFollowUpPolicy
{
    /// <summary>Every turn, as before spec 0003.</summary>
    Always,

    /// <summary>Only when the turn reads it: <c>!ReadyForMcp || FilledArguments &lt; 3</c>.</summary>
    WhenUsed,

    /// <summary>Never (PowerReview turns never read it).</summary>
    Never
}
