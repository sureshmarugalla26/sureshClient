using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;



namespace MCPClient.API.StateManagement.Evaluators;
public class ConversationStateEvaluator : IConversationStateEvaluator
{
    public PackageConversationMode Evaluate(
        PackageConversationState state)
    {
        if (state.FilledArguments < 4)
            return PackageConversationMode.Explore;

        if (state.FilledArguments < 6)
            return PackageConversationMode.Planner;

        return PackageConversationMode.Booker;
    }
}