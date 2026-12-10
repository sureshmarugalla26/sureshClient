using MCPClient.API.Intent.Models;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Spec 0013 section 4.6: the service topic the safety gate found for this request (rules first, then the
/// focused classifier). Scoped: the controller writes it, and ConversationStateManager reads it in place of
/// the intent classifier's topic when it is not <see cref="ServiceTopic.None"/>.
/// </summary>
public sealed class ServiceTopicContext
{
    public ServiceTopic Topic { get; set; }
}
