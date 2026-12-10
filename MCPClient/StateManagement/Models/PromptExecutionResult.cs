
using OpenAI.Chat;

namespace MCPClient.API.StateManagement.Models;
public class PromptExecutionResult
    {
        public string? Value { get; set; }
        public ChatTokenUsage? Usage { get; set; }
    }

