namespace MCPClient.API.StateManagement.Models;

/// <summary>How much of the party reader's answer a turn uses (spec 0007 section 4.3).</summary>
public enum TripPartyMode
{
    /// <summary>A typed reply: party, occasion and the question are all used.</summary>
    Full,

    /// <summary>The reply is one of last turn's offered options: only the question is used.</summary>
    QuestionOnly
}
