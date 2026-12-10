namespace MCPClient.API.Models;

public sealed class ToolValidationResult
{
    public bool IsValid { get; init; }

    public string? ErrorMessage { get; init; }

    public static ToolValidationResult Success()
    {
        return new ToolValidationResult
        {
            IsValid = true
        };
    }

    public static ToolValidationResult Failure(string message)
    {
        return new ToolValidationResult
        {
            IsValid = false,
            ErrorMessage = message
        };
    }
}