using System.Text.Json;
using Microsoft.Extensions.AI;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Extractors;

public class ResortParamExtractOpenAI : IResortParamExtractOpenAI
{
    private readonly IChatClient _chatClient;
    private readonly ILogger<ResortParamExtractOpenAI> _logger;

    public ResortParamExtractOpenAI(
        IChatClient chatClient,
        ILogger<ResortParamExtractOpenAI> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<ResortExtractionResult> ExtractResortParametersAsync(
        string userPrompt,
        ResortExtractionResult? previousContext = null,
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
                You extract parameters required for resort-related requests.

                Extract only information explicitly provided by the user.

                Supported fields:

                - hotelCode
                - destinationCode
                - hotelName
                - searchText
                - detailType

                Rules:

                1. hotelCode is the unique hotel/resort code.
                2. destinationCode is the destination code such as ANU.
                3. hotelName is the resort or hotel name.
                4. searchText should contain the user's resort search text
                   when the exact hotel code is not known.
                5. detailType must be one of:
                   location
                   transportation
                   propertyInformation
                   fees
                   policies
                   advisories
                   all

                6. Do not invent values. Guests often make typing mistakes:
                   read a misspelled word as the word they meant
                   ("amenties" is amenities, "polices" is policies,
                   "transportaion" is transportation) and choose detailType
                   from the corrected words. Correct the spelling of a
                   resort or place name only when you are sure which name
                   was meant; otherwise keep it as typed.
                7. Preserve values from previous context when the user
                   does not provide a new value.
                8. Return JSON only.

                JSON format:

                {
                  "hotelCode": null,
                  "destinationCode": null,
                  "hotelName": null,
                  "searchText": null,
                  "detailType": null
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
            return previousContext ?? new ResortExtractionResult();
        }

        json = CleanJsonResponse(json);

        try
        {
            return JsonSerializer.Deserialize<ResortExtractionResult>(
                       json,
                       new JsonSerializerOptions
                       {
                           PropertyNameCaseInsensitive = true
                       })
                   ?? previousContext
                   ?? new ResortExtractionResult();
        }
        catch (JsonException ex)
        {
            _logger.LogError(
                ex,
                "Failed to deserialize resort extraction response. Response={Response}",
                json);

            return previousContext ?? new ResortExtractionResult();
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