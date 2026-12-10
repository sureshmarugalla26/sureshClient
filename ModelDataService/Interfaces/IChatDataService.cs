using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Models.RestaurantMenu;

namespace ModelDataService.Interfaces
{
    public interface IChatDataService
    {
        Task<string> CreateNewChatSessionAsync(Session session, SessionRequest sessionRequest);
        Task<bool> ManageChatInputs(ChatInputs chatInputs, bool revertBack);
    }
}
