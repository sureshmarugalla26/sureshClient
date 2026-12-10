using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ChatApiResponse = MCPClient.API.Models.Chat.ChatResponse;
using ChatResponseData = MCPClient.API.Models.Chat.ChatResponseData;
using Package = MCPClient.API.Models.Chat.Package;

namespace MCPClient.API.Services;

/// <summary>
/// The JSON a reply is saved as in conversation memory, which is replayed to the model cut at a fixed
/// length. It is the reply serialised as before, without each package's <c>Excursions</c> and the
/// reply's <c>ResortContent</c>, so they cannot push later hotels' codes out of that window or be
/// replayed to the model as its own earlier output. The reply object itself is not changed.
/// </summary>
public static class SavedChatHistory
{
    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                typeInfo =>
                {
                    if (typeInfo.Type == typeof(Package))
                    {
                        Remove(typeInfo, nameof(Package.Excursions));
                    }
                    else if (typeInfo.Type == typeof(ChatResponseData))
                    {
                        Remove(typeInfo, nameof(ChatResponseData.ResortContent));
                    }
                }
            }
        }
    };

    private static void Remove(JsonTypeInfo typeInfo, string name)
    {
        var property = typeInfo.Properties.FirstOrDefault(p => p.Name == name);

        if (property is not null)
        {
            typeInfo.Properties.Remove(property);
        }
    }

    public static string Serialize(ChatApiResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        return JsonSerializer.Serialize(
            new
            {
                answer = response.Data.Assistant,
                data = response.Data
            },
            Options);
    }
}
