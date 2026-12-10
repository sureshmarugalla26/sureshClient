
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.Intent.Root;

public class ConversationState
{
    public string? SessionId { get; set; }

    public UserIntent Intent { get; set; } = UserIntent.General;

    public double IntentConfidence { get; set; }

    public PackageConversationState? PackageState { get; set; }

    public ResortConversationState? ResortState { get; set; }

    public RestaurantMenuConversationState? RestaurantMenuState { get; set; }

    public List<ConversationMessage> Messages { get; set; } = [];

    public Dictionary<string, string> Context { get; set; } = [];

    public GreetingResponse? GreetingResponse { get; set; }


    // public PowerReviewConversationState? PowerReviewState { get; set; }

    public string? FollowUpQuestion { get; set; }

    public List<FollowupOptions> FollowupOptions { get; set; } = [];

    /// <summary>Spec 0005: lives and dies with <see cref="FollowUpQuestion"/>.</summary>
    public FollowUpComponent? FollowUpComponent { get; set; }

    /// <summary>
    /// Spec 0010: true after a Greeting/OutOfScope turn that resumed the package flow, or after a General
    /// turn that carried it. Read as "the package flow is active" on the next turn.
    /// </summary>
    public bool ResumesPackage { get; set; }

    /// <summary>
    /// Spec 0010: true only right after a turn whose reply ended with an Options-mode closing. Set by the
    /// orchestrator, read once and reset at the start of the next turn.
    /// </summary>
    public bool BridgeOffered { get; set; }

    /// <summary>
    /// This turn's fixed answer for a General side question (a passport question during a trip), used instead
    /// of the model's; null on every other turn.
    /// </summary>
    public string? FixedAnswer { get; set; }

    /// <summary>Spec 0010: resume turns this session; picks the greeting variant.</summary>
    public int ResumeCount { get; set; }

    /// <summary>Spec 0014: the one origin this session searches from, returned as <c>selectedOrg</c>.</summary>
    public string? OriginCode { get; set; }

    /// <summary>Spec 0014: the last valid <c>origin</c> a request carried; a different one is a change in the UI.</summary>
    public string? RequestOrigin { get; set; }

    /// <summary>
    /// Spec 0014: this turn only - "Your origin is now San Jose (SJC)." when a searched trip is searched
    /// again from a new origin or to a new destination; put before the package reply. Null otherwise.
    /// </summary>
    public string? TripChangeNote { get; set; }
}

    public class ConversationMessage
    {
        public string Role { get; set; } = string.Empty;

        public string Content { get; set; } = string.Empty;

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

   
