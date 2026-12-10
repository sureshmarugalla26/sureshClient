namespace ALG.AI.Agentic.Core
{
    public class CommonResponse
    {
        public CommonResponse()
        {
            Status = 200;
            ErrorMessage = string.Empty;
        }
        public int Status { get; set; }
        public string? ErrorMessage { get; set; }
        public Object? Data { get; set; }
    }
}
