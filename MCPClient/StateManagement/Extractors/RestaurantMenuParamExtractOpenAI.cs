using System.Text.Json;
using Microsoft.Extensions.AI;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Extractors;

public class RestaurantMenuParamExtractOpenAI
    : IRestaurantMenuParamExtractOpenAI
{
    private readonly IChatClient _chatClient;
    private readonly ILogger<RestaurantMenuParamExtractOpenAI> _logger;

    public RestaurantMenuParamExtractOpenAI(
        IChatClient chatClient,
        ILogger<RestaurantMenuParamExtractOpenAI> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<RestaurantMenuExtractionResult>
        ExtractRestaurantMenuParametersAsync(
            string userPrompt,
            RestaurantMenuExtractionResult? previousContext = null,
            CancellationToken cancellationToken = default)
    {
        var previousJson =
            previousContext == null
                ? "{}"
                : JsonSerializer.Serialize(previousContext);

        var messages = new List<ChatMessage>
        {
            new(
                ChatRole.System,
                """
                You extract parameters required for restaurant menu-related requests.

                Extract information provided by the user.

                Supported fields:

                - hotelName
                - hotelCode
                - destCode
                - prompt

                Rules:

                0. hotelName is the resort or hotel name the user mentions,
                   for example "Divi Village". Extract the name only, without
                   words such as "menu" or "restaurant".

                1. hotelCode is the unique hotel/resort code.

                2. destCode is the destination code such as AUA, ANU, CUN, etc.

                3. prompt should contain the user's restaurant/menu request.
                   Preserve the meaning of the user's request.

                4. If the user provides a hotel code, extract it as hotelCode.

                5. If the user provides a destination code, extract it as destCode.

                6. Do not invent hotelName, hotelCode or destCode.
                   Guests often make typing mistakes: read a misspelled
                   word as the word they meant ("restraunt menu" is
                   restaurant menu). Correct the spelling of a hotel name
                   only when you are sure which name was meant; otherwise
                   keep it as typed.

                7. Preserve values from previous context when the user
                   does not provide a new value.

                8. If the user provides a new value, use the new value.

                9. Return JSON only.

                JSON format:

                {
                  "hotelName": null,
                  "hotelCode": null,
                  "destCode": null,
                  "prompt": null
                }
                """
            ),

            new(
                ChatRole.User,
                $"""
                Previous context:
                {previousJson}

                User request:
                {userPrompt}
                """
            )
        };

        var response = await _chatClient.GetResponseAsync(
            messages,
            cancellationToken: cancellationToken);

        var json = response.Text?.Trim();

        if (string.IsNullOrWhiteSpace(json))
        {
            return previousContext
                   ?? new RestaurantMenuExtractionResult();
        }

        json = CleanJsonResponse(json);

        try
        {
            return JsonSerializer.Deserialize<RestaurantMenuExtractionResult>(
                       json,
                       new JsonSerializerOptions
                       {
                           PropertyNameCaseInsensitive = true
                       })
                   ?? previousContext
                   ?? new RestaurantMenuExtractionResult();
        }
        catch (JsonException ex)
        {
            _logger.LogError(
                ex,
                "Failed to deserialize restaurant menu extraction response. Response={Response}",
                json);

            return previousContext
                   ?? new RestaurantMenuExtractionResult();
        }
    }

    private static string CleanJsonResponse(string response)
    {
        response = response.Trim();

        if (response.StartsWith("```"))
        {
            var firstNewLine = response.IndexOf('\n');

            if (firstNewLine >= 0)
            {
                response = response[(firstNewLine + 1)..];
            }

            var lastFence = response.LastIndexOf("```");

            if (lastFence >= 0)
            {
                response = response[..lastFence];
            }
        }

        return response.Trim();
    }
}