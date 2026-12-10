namespace ALG.AI.Agentic.Core
{
    public record Session
    {
        public string SessionId { get; set; }
        public string? Name { get; set; }

        public Session()
        {
            Name = "Guest User";
        }
    }
}
