
using Microsoft.Extensions.AI;
using MCPClient.API.Models;
using System.Text.Json;
namespace MCPClient.API.Interfaces.Validation;

public interface IMcpToolValidator
{
    // ToolValidationResult Validate(
    //     AIFunction function,
    //     AIFunctionArguments arguments);

    ToolValidationResult Validate(
    string toolName,
    JsonElement schema,
    AIFunctionArguments arguments);

}

