using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IConversationStateEvaluator
{
    PackageConversationMode Evaluate(
        PackageConversationState state);
}