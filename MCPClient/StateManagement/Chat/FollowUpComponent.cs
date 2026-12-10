namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// Spec 0005: tells the front end which input control a follow-up question needs, in the front
/// end's own vocabulary (<see cref="FollowUpComponentCodes"/>). Init-only: built once by
/// <c>FollowUpComponentResolver</c>.
/// </summary>
public sealed class FollowUpComponent
{
    /// <summary>A <see cref="FollowUpComponentCodes"/> suggestion code (<c>TDS</c>, <c>TD</c>, <c>PD</c>).</summary>
    public string SuggestionCd { get; init; } = "";

    /// <summary>A <see cref="FollowUpComponentCodes"/> component type (<c>List</c>, <c>TravelDate</c>).</summary>
    public string ComponentType { get; init; } = "";

    /// <summary>As the front end's vocabulary: 1 for <c>List</c> rows, 0 for <c>TD</c> (ignored there).</summary>
    public int NumberOfSelection { get; init; }
}
