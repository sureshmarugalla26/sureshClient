
using System.Text.Json;
using MCPClient.API.Intent.Models;

namespace MCPClient.API.Intent.Models;

public sealed class IntentResult
{
    public UserIntent Intent { get; set; }

    public double Confidence { get; set; }

    public string? Reason { get; set; }

    /// <summary>
    /// Spec 0013: the service topic as the model wrote it. Kept raw so that any JSON kind (a number, an
    /// object, an array) deserializes without failing the intent; <c>IntentService.ClassifyAsync</c> maps it.
    /// </summary>
    public JsonElement? Topic { get; set; }
}
