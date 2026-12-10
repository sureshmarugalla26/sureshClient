namespace ALG.AI.Agentic.Core
{
    public record ChatSuggestion
    {
        public string? SugessionText { get; set; }
        public string? SuggestionCd { get; set; }
        public string? SuggestionPrompt { get; set; }
        public string? CounterPrompt { get; set; }
        public int Order { get; set; }
        public string? ComponentType { get; set; }
        public int NumberOfSelection { get; set; }
    }
}
