using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Models.RestaurantMenu;
using ModelDataService.Interfaces;

namespace ModelDataService.Services
{
    public class ChatDataService : IChatDataService
    {
        private readonly IChatDataRepository _chatDataRepository;

        public ChatDataService(IChatDataRepository chatDataRepository)
        {
            _chatDataRepository = chatDataRepository;


        }
        public async Task<string> CreateNewChatSessionAsync(Session session, SessionRequest sessionRequest)
        {
            return await _chatDataRepository.CreateNewChatSessionAsync(session, sessionRequest);
        }

        public async Task<bool> ManageChatInputs(ChatInputs chatInputs, bool revertBack)
        {
            return await _chatDataRepository.ManageChatInputs(chatInputs, revertBack);
        }


    }
}
