using System.Text.Json;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
namespace MCPClient.API.Intent.Services;

public sealed class IntentService : IIntentService
{
    // Spec 0013: the names the classifier may write as "topic"; None is never a topic, and UnsafeRequest
    // comes only from the safety gate (section 4.6).
    private static readonly string[] TopicNames =
        Enum.GetNames<ServiceTopic>()
            .Where(name => name is not (nameof(ServiceTopic.None) or nameof(ServiceTopic.UnsafeRequest)))
            .ToArray();

    private readonly IIntentOpenAIService _intentOpenAIService;

    public IntentService(
        IIntentOpenAIService intentOpenAIService)
    {
        _intentOpenAIService = intentOpenAIService;
    }



    public async Task<UserIntent> GetIntentAsync(
    string userPrompt,
    ConversationState? previousState = null,
    CancellationToken cancellationToken = default)
    {
    var result =
        await _intentOpenAIService.DetectIntentAsync(
            userPrompt,
            previousState,
            cancellationToken);

    return result?.Intent ?? UserIntent.General;
    }

    public async Task<IntentClassification> ClassifyAsync(
        string userPrompt,
        ConversationState? previousState = null,
        CancellationToken cancellationToken = default)
    {
        var result =
            await _intentOpenAIService.DetectIntentAsync(
                userPrompt,
                previousState,
                cancellationToken);

        return new IntentClassification(GuardIntent(result?.Intent), MapTopic(result?.Topic));
    }

    /// <summary>
    /// Spec 0013 intent guard: ServiceRedirect (and, spec 0014, OriginChange) is produced only by
    /// routing, so a model that writes it, or a value outside the enum (e.g. 42), is read as General.
    /// </summary>
    private static UserIntent GuardIntent(UserIntent? intent) =>
        intent is { } value && value is not (UserIntent.ServiceRedirect or UserIntent.OriginChange) && Enum.IsDefined(value)
            ? value
            : UserIntent.General;

    /// <summary>
    /// Spec 0013: a topic only when the model wrote one of the seven names as a string (trimmed, any
    /// case). Numbers, numeric strings, lists, unknown names, "None", null and a missing field are None.
    /// </summary>
    private static ServiceTopic MapTopic(JsonElement? topic)
    {
        if (topic is not { ValueKind: JsonValueKind.String } element)
        {
            return ServiceTopic.None;
        }

        var name = element.GetString()?.Trim();
        var match = TopicNames.FirstOrDefault(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));

        return match is null ? ServiceTopic.None : Enum.Parse<ServiceTopic>(match);
    }
}
