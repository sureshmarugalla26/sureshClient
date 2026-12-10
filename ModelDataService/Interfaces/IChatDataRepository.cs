using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;

namespace ModelDataService.Interfaces
{
    public interface IChatDataRepository
    {
        Task<string> CreateNewChatSessionAsync(Session session, SessionRequest sessionRequest);
        Task<ICollection<ChatSuggestion>> GetChatSuggestions(string promptSessionId);
        Task<bool> ManageChatInputs(ChatInputs chatInputs, bool revertBack);
        Task InsertResponse(string sessionId, string prompt, string responseStr, string requestStr, int chatCompletionTokens, int promptTokens, ICollection<Package> packages, SearchItemArguments arguments, bool containesPackages, bool isFlow, string suggestionCd, string requestSource);
    }
}
