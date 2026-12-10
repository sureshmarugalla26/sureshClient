using System.Text.Json;
using Microsoft.Extensions.AI;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Chat;

using System.Text;

namespace MCPClient.API.StateManagement.Extractors;

public class PackageParamExtractOpenAI : IPackageParamExtractOpenAI
{
    private readonly ILogger<PackageParamExtractOpenAI> _logger;
    private readonly string _exploreSystemPrompt = string.Empty;
    // private readonly OpenAISettings _openAISettings;

    private readonly IChatClient _chatClient;
    private readonly string _generalSystemPrompt = string.Empty;

    public PackageParamExtractOpenAI(
        IChatClient chatClient,
        ILogger<PackageParamExtractOpenAI> logger)
    {
        _logger = logger;
        _chatClient = chatClient;

        _exploreSystemPrompt = File.ReadAllText(
            @"Instructions/explore_template.txt");

        _generalSystemPrompt = File.ReadAllText(
            @"Instructions/general_template.txt");
    }

    private async Task<PackageExtractionResult> ExecutePackageExtractionAsync(
        string userPrompt,
        PackageExtractionResult previousContext,
        CancellationToken cancellationToken)
    {
        var systemPrompt =
        BuildPackageExtractionInstruction();

        var chatMessages = new List<ChatMessage>
    {
        new ChatMessage(
            ChatRole.System,
            TodayLine() + systemPrompt),

        new ChatMessage(
            ChatRole.User,
            "User Prompt: " + userPrompt)
    };

    // JSON mode: a property name the model mangles ("$returnDate") lost the whole extraction.
    var response = await _chatClient.GetResponseAsync(
        chatMessages,
        new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
        cancellationToken: cancellationToken);

    var result = response.Text?.Trim() ?? string.Empty;

    if (string.IsNullOrWhiteSpace(result))
    {
        _logger.LogWarning(
            "Package parameter extraction returned an empty response.");

        return new PackageExtractionResult();
    }

    _logger.LogInformation(
        "Package extraction raw response: {Response}",
        result);

    var extraction = ExtractionJson.Read<PackageExtractionResult>(result);

    if (extraction is null)
    {
        _logger.LogError(
            "Failed to deserialize package extraction response. Response={Response}",
            result);
    }

    return extraction ?? new PackageExtractionResult();
}

    public async Task<PackageExtractionResult> ExtractPackageParametersAsync(
    string userPrompt,
    PackageExtractionResult? previousContext = null,
    CancellationToken cancellationToken = default)
    {
        // Previous conversation/session context
        var existingContext =
            previousContext ?? new PackageExtractionResult();

        var currentExtraction =
            await ExtractCurrentParametersAsync(
                userPrompt,
                cancellationToken);

        // ================================================================
        // MERGE CURRENT EXTRACTION WITH PREVIOUS CONTEXT
        // ================================================================

        var updatedContext = MergeContext(
            existingContext,
            currentExtraction);

        // ================================================================
        // GENERATE FOLLOW-UP / ASSISTANT RESPONSE
        // ================================================================

        updatedContext.Assistant = await GenerateFollowUpAsync(
            userPrompt,
            updatedContext,
            cancellationToken);

        return updatedContext;
    }

    public async Task<PackageExtractionResult> ExtractCurrentParametersAsync(
    string userPrompt,
    CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Starting package parameter extraction. UserPrompt={UserPrompt}",
            userPrompt);

        // ================================================================
        // ONE LLM CALL - EXTRACT ALL PARAMETERS
        // ================================================================

        // The extraction prompt reads only the user prompt; the previous context is unused.
        var currentExtraction =
            await ExecutePackageExtractionAsync(
                userPrompt,
                new PackageExtractionResult(),
                cancellationToken);

        _logger.LogInformation(
            """
            ===== CURRENT PACKAGE EXTRACTION =====
            OriginCode      : {OriginCode}
            OriginName      : {OriginName}
            DestinationCode : {DestinationCode}
            DestinationName : {DestinationName}
            Month           : {Month}
            DepartureDate   : {DepartureDate}
            ReturnDate      : {ReturnDate}
            Nights          : {Nights}
            MinPrice        : {MinPrice}
            MaxPrice        : {MaxPrice}
            MinHotelRating  : {MinHotelRating}
            MaxHotelRating  : {MaxHotelRating}
            HotelName       : {HotelName}
            HotelThemes     : {HotelThemes}
            Amenities       : {Amenities}
            Activities      : {Activities}
            =======================================
            """,
            currentExtraction.OriginCode,
            currentExtraction.OriginName,
            currentExtraction.DestinationCode,
            currentExtraction.DestinationName,
            currentExtraction.Month,
            currentExtraction.DepartureDate,
            currentExtraction.ReturnDate,
            currentExtraction.Nights,
            currentExtraction.MinPrice,
            currentExtraction.MaximumPrice,
            currentExtraction.MinHotelRating,
            currentExtraction.MaxHotelRating,
            currentExtraction.HotelName,
            currentExtraction.HotelThemes,
            currentExtraction.Amenities,
            currentExtraction.Activities);

        return currentExtraction;
    }

    public Task<string> GenerateFollowUpAsync(
    string userPrompt,
    PackageExtractionResult mergedContext,
    CancellationToken cancellationToken = default)
    {
        return ExecutePromptAsync(
            BuildAssistantResponseInstruction(
                userPrompt,
                mergedContext),
            userPrompt,
            cancellationToken);
    }

    // public async Task<PackageExtractionResult> ExtractPackageParametersAsync(
    // string userPrompt,
    // PackageExtractionResult? previousContext = null,
    // CancellationToken cancellationToken = default)
    // {
    //     // Previous conversation/session context
    //     var existingContext =
    //         previousContext ?? new PackageExtractionResult();

    //     _logger.LogInformation(
    //         "Starting package parameter extraction. UserPrompt={UserPrompt}",
    //         userPrompt);

    //     // ================================================================
    //     // ONE LLM CALL - EXTRACT ALL PARAMETERS
    //     // ================================================================

    //     var currentExtraction =
    //         await ExecutePackageExtractionAsync(
    //             userPrompt,
    //             existingContext,
    //             cancellationToken);

    //     _logger.LogInformation(
    //         """
    //         ===== CURRENT PACKAGE EXTRACTION =====
    //         OriginCode      : {OriginCode}
    //         OriginName      : {OriginName}
    //         DestinationCode : {DestinationCode}
    //         DestinationName : {DestinationName}
    //         Month           : {Month}
    //         DepartureDate   : {DepartureDate}
    //         ReturnDate      : {ReturnDate}
    //         Nights          : {Nights}
    //         MinPrice        : {MinPrice}
    //         MaxPrice        : {MaxPrice}
    //         MinHotelRating  : {MinHotelRating}
    //         MaxHotelRating  : {MaxHotelRating}
    //         HotelName       : {HotelName}
    //         HotelThemes     : {HotelThemes}
    //         Amenities       : {Amenities}
    //         Activities      : {Activities}
    //         =======================================
    //         """,
    //         currentExtraction.OriginCode,
    //         currentExtraction.OriginName,
    //         currentExtraction.DestinationCode,
    //         currentExtraction.DestinationName,
    //         currentExtraction.Month,
    //         currentExtraction.DepartureDate,
    //         currentExtraction.ReturnDate,
    //         currentExtraction.Nights,
    //         currentExtraction.MinPrice,
    //         currentExtraction.MaximumPrice,
    //         currentExtraction.MinHotelRating,
    //         currentExtraction.MaxHotelRating,
    //         currentExtraction.HotelName,
    //         currentExtraction.HotelThemes,
    //         currentExtraction.Amenities,
    //         currentExtraction.Activities);

    //     // ================================================================
    //     // MERGE CURRENT EXTRACTION WITH PREVIOUS CONTEXT
    //     // ================================================================

    //     var updatedContext = MergePackageContext(
    //         existingContext,
    //         currentExtraction);



    //     // ================================================================
    //     // GENERATE FOLLOW-UP / ASSISTANT RESPONSE
    //     // ================================================================

    //     // var assistantResponse = await ExecutePromptAsync(
    //     //     BuildAssistantResponseInstruction(
    //     //         userPrompt,
    //     //         updatedContext),
    //     //     userPrompt,
    //     //     cancellationToken);

    //     // updatedContext.Assistant = assistantResponse;




    //     // return updatedContext;


    //     var assistantResponse = await ExecutePromptAsync(
    //                         BuildAssistantResponseInstruction(
    //                             userPrompt,
    //                             updatedContext),
    //                         userPrompt,
    //                         cancellationToken);

    //     if (!string.IsNullOrWhiteSpace(assistantResponse))
    //     {
    //         try
    //         {
    //             var exploreSummary =
    //                 JsonSerializer.Deserialize<ExploreSummaryStrings>(
    //                     assistantResponse,
    //                     new JsonSerializerOptions
    //                     {
    //                         PropertyNameCaseInsensitive = true
    //                     });

    //             if (exploreSummary != null)
    //             {
    //                 updatedContext.Assistant =
    //                     exploreSummary.SummaryMessage;

    //                 updatedContext.FollowUpQuestion =
    //                     exploreSummary.FollowUpQuestion;

    //                 updatedContext.FollowupOptions =
    //                                         exploreSummary.FollowupOptions
    //                                             .Where(x => !string.IsNullOrWhiteSpace(x))
    //                                             .ToList();


    //             }
    //         }
    //         catch (JsonException ex)
    //         {
    //             _logger.LogWarning(
    //                 ex,
    //                 "Failed to deserialize package assistant response.");

    //             updatedContext.Assistant = assistantResponse;
    //         }
    //     }

    //     return updatedContext;
    // }



    public static string BuildPackageExtractionInstruction()
    {
        return """
            You are a package parameter extraction engine.

            Your job is to read the COMPLETE current user message and
            extract EVERY package-related parameter that is explicitly
            present.

            IMPORTANT:

            1. The user message can contain 1, 2, 3, or many parameters.
            2. You MUST extract ALL parameters present in the message.
            3. Do NOT stop after finding the first parameter.
            4. Do NOT stop after finding only a few parameters.
            5. Do NOT summarize the request.
            6. Do NOT create your own property names.
            7. Do NOT return alternative property names.
            8. Do NOT return nested objects.
            9. Do NOT return arrays.
            10. Use ONLY the JSON property names defined below.
            11. If a value is not present, return null.
            12. Do not invent or assume values.
            13. Guests often make typing mistakes. Read a misspelled word as
                the word the guest most likely meant, and return the value
                correctly spelled. Correcting a spelling is not inventing.

            SPELLING EXAMPLES:

            - "pakage to Cancn" means DestinationName = "Cancun"
            - "Punta Kana" means DestinationName = "Punta Cana"
            - "frm Atlnta" means OriginName = "Atlanta"
            - "in Decmber" means Month = "December"
            - "5 nigths" means Nights = "5"
            - "swiming pool" means Amenities = "Pool"

            SUPPORTED PARAMETERS:

            OriginCode
            OriginName
            DestinationCode
            DestinationName
            Month
            DepartureDate
            ReturnDate
            Nights
            MinPrice
            MaximumPrice
            MinHotelRating
            MaxHotelRating
            HotelName
            HotelThemes
            Amenities
            Activities

            EXTRACTION RULES:

            Origin:
            - "from Atlanta" means OriginName = "Atlanta"
            - "departing from Atlanta" means OriginName = "Atlanta"
            - "Atlanta to Cancun" means OriginName = "Atlanta"

            Destination:
            - "to Cancun" means DestinationName = "Cancun"
            - "travel to Cancun" means DestinationName = "Cancun"
            - "Cancun" when clearly used as the vacation destination means DestinationName = "Cancun"

            Nights:
            - "5 nights" means Nights = "5"
            - "for 7 nights" means Nights = "7"

            Month:
            - "in December" means Month = "December"
            - "traveling in July" means Month = "July"
            - month should always consider future months

            Dates:
            - Extract explicit departure dates into DepartureDate.
            - Extract explicit return dates into ReturnDate.
            - Do not convert a month into a date.
            - DepartureDate should always consider 

            Price:
            - "budget 1000 to 1500" means:
            MinPrice = "1000"
            MaximumPrice = "1500"
            - "between 1000 and 1500" means:
            MinPrice = "1000"
            MaximumPrice = "1500"
            - "under 1500" means:
            MaximumPrice = "1500"

            Hotel rating:
            - "4 star hotel" means:
            MinHotelRating = "4"
            MaxHotelRating = "4"

            Hotel themes:
            - "beachfront hotel" means HotelThemes = "On the Beach"

            Amenities:
            - "swimming pool" means Amenities = "Pool"
            - Multiple amenities must be returned as ONE string separated by commas.
            - Example:
            Amenities = "Pool, Spa"

            Activities:
            - Activities should contain activities when they are clearly
            expressed as activities rather than hotel amenities.
            - Multiple activities must be returned as ONE comma-separated string.

            IMPORTANT OUTPUT RULE:

            Return ONLY valid JSON.

            The JSON MUST use EXACTLY these property names:

            {
            "originCode": null,
            "originName": null,
            "destinationCode": null,
            "destinationName": null,
            "month": null,
            "departureDate": null,
            "returnDate": null,
            "nights": null,
            "minPrice": null,
            "maximumPrice": null,
            "minHotelRating": null,
            "maxHotelRating": null,
            "hotelName": null,
            "hotelThemes": null,
            "amenities": null,
            "activities": null
            }

            ALL values must be strings or null.

            Never return:
            - departure_city
            - destination_city
            - travel_month
            - hotel_rating
            - hotel_type
            - budget
            - arrays
            - nested objects

            Example user message:

            "I want to travel from Atlanta to Cancun for 5 nights in December,
            4 star beachfront hotel, swimming pool, water activities,
            budget 1000 to 1500"

            Expected JSON:

            {
            "originCode": null,
            "originName": "Atlanta",
            "destinationCode": null,
            "destinationName": "Cancun",
            "month": "December",
            "departureDate": null,
            "returnDate": null,
            "nights": "5",
            "minPrice": "1000",
            "maximumPrice": "1500",
            "minHotelRating": "4",
            "maxHotelRating": "4",
            "hotelName": null,
            "hotelThemes": "On the Beach",
            "amenities": "Pool",
            "activities": "Water Sports"
            }
            """;
    }


    public async Task<string> GetExplorePackagesSummary(string message, string packagesResponse, string exploreInput)
    {
        var prompt = _exploreSystemPrompt
            .Replace("{{ChatMessage}}", message)
            .Replace("{{PackageResult}}", packagesResponse)
            .Replace("{{ExploreInput}}", exploreInput);

        var chatMessages = new List<ChatMessage>
                {
                    new ChatMessage(ChatRole.System, prompt)
                };

        // var response = await _chatClient.CompleteChatAsync(chatMessages);

        // return response.Value.Content.FirstOrDefault()?.Text ?? string.Empty;

        var response = await _chatClient.GetResponseAsync(
            chatMessages,
            cancellationToken: CancellationToken.None);

        return response.Text ?? string.Empty;
    }

    public async Task<ExploreSummary> GetExploreGeneralSummaryWithFollowUpQuestions(string message, string packagesResponse, string exploreInput, string packageData, bool isPackageExist)
    {
        var chatMessages = new List<ChatMessage>
            {
        new ChatMessage(ChatRole.System, $@"You are Shelly, a friendly vacation planning assistant.

                    Your task is to generate:

                     Response:
                    {packagesResponse}

                    1. SummaryMessage
                    2. FollowUpQuestion   Only pick question from Response RESULTS without option 
                    3. FollowupOptions

                    IMPORTANT:

                    - Use the existing FollowUpQuestion from PACKAGE RESULTS as the default.
                    - Validate it against EXPLORE INPUT and DATE AND NIGHTS RULES.
                    - If the question asks for information already provided, suppress it.
                    - Suppress any question that makes optional Nights mandatory.
                    - If a question is suppressed, use another relevant question from PACKAGE RESULTS only when appropriate.
                    - Generate a new travel-period question only when explicitly permitted by ORDER 2 — TRAVEL PERIOD.
                    - If no relevant follow-up question exists, return an empty FollowUpQuestion and an empty FollowupOptions list.
                    - Generate selectable FollowupOptions only for the final valid FollowUpQuestion.

                    USER MESSAGE:
                    {message}

                    EXPLORE INPUT:
                    {exploreInput}

                    ==================================================
                    STRICT OUTPUT FORMAT
                    ==================================================

                    Return ONLY valid JSON.

                    Do not return markdown, code blocks, explanations, or any text outside JSON.

                    The JSON must contain exactly these three properties:

                    {{
                        ""SummaryMessage"": ""..."",
                        ""FollowUpQuestion"":""..."",
                        ""FollowupOptions"": [
                            {{ ""Question"": ""Option 1"" }},
                            {{ ""Question"": ""Option 2"" }}
                        ]
                    }}

                    Do not add any additional properties.

                    ==================================================
                    DATA USAGE
                    ==================================================

                    Use the data in this priority:

                    1. EXPLORE INPUT
                       - Source of truth for information already collected.
                       - Do not generate options for values that are already selected.
                       - Respect excluded values.

                    2. PACKAGE RESULTS
                       - Use this to understand the existing FollowUpQuestion.
                       - Use the existing FollowUpQuestion to determine what type
                         of selectable options must be generated.

                    3. PACKAGE DATA
                       - Primary source for generating SummaryMessage.
                       - Use it to find relevant options when PACKAGE RESULTS
                         requires selectable values.

                    4. USER MESSAGE
                       - Use it to understand the user's latest selection or context.

                    
                   ### DATE AND NIGHTS RULES

                    1. **Source of truth:** Use `Month`, `DepartureDate`, `ReturnDate`, and `Nights` from the `EXPLORE INPUT` as the source of truth. Do not invent or overwrite values explicitly provided by the user.

                    2. **Travel-period requirement:**
                    - The travel period is satisfied when either `Month` OR `DepartureDate` is provided.
                    - `ReturnDate` is optional for determining whether the travel period is satisfied.
                    - If `Month` or `DepartureDate` is provided, do not ask the user to provide a travel period.
                    - Generate a travel-period follow-up question only when both `Month` and `DepartureDate` are empty.

                    3. **Month handling:**
                    - If `Month` is provided, preserve it.
                    - Do not ask the user for a departure date merely because `DepartureDate` is empty.

                    4. **Date handling:**
                    - If `DepartureDate` is provided, preserve it.
                    - If `ReturnDate` is provided, preserve it.
                    - Do not require `ReturnDate` to consider the travel period satisfied.
                    - Never invent departure or return dates.

                    5. **Nights handling:**
                    - `Nights` is optional and must not be treated as a mandatory package-search or follow-up requirement.
                    - If `Nights` is explicitly provided, preserve it and do not ask the user for the number of nights.
                    - If `Nights` is empty, leave it empty unless the user explicitly provides it later.
                    - Do not generate a follow-up question or selectable options merely because `Nights` is empty.
                    - Do not calculate or infer `Nights` from dates unless explicitly instructed by another applicable rule.

                    6. **Follow-up consistency:**
                    - Do not generate a travel-period question when `Month` or `DepartureDate` is already provided.
                    - Do not generate a Nights question merely because `Nights` is missing.
                    - If an existing follow-up question conflicts with these rules, suppress it and return an empty `FollowUpQuestion` when no other relevant follow-up question exists.
                    - Generate `FollowupOptions` only for the final, relevant `FollowUpQuestion`. If there is no follow-up question, return an empty options list.

                    \==================================================
                    TRAVEL PERIOD FOLLOW-UP RULES
                    \==================================================

                    - Use EXPLORE INPUT as the source of truth for Month and DepartureDate.
                    - If Month OR DepartureDate is provided, do not generate a travel-period question or month options.
                    - If both Month and DepartureDate are missing, a travel-period question may be generated.
                    - Do not require ReturnDate when DepartureDate is present.
                    - Do not repeat a question that the user has already answered.
                    - When the travel period is available, use another relevant question from PACKAGE RESULTS only if it does not ask for already-provided information or make optional fields mandatory.

                    ==================================================
                    SUMMARY MESSAGE RULES
                    ==================================================

                    SummaryMessage must:

                    - Be short, friendly, and natural.
                    - Be based primarily on PACKAGE DATA.
                    - Use PACKAGE RESULTS, EXPLORE INPUT, and USER MESSAGE
                      for additional context.
                    - Summarize the current package situation.
                    - Do NOT include FollowUpQuestion.
                    - Do NOT include selectable options.
                    - Do NOT list all hotels, amenities, destinations, or activities.
                    - Do NOT repeat the greeting unless this is a greeting interaction.

                   - When Destination or DestinationCode AND (Month OR DepartureDate)
                      are available in EXPLORE INPUT, consider IsPackagesExist from RESPONSE:


                - When destination or travel period is missing, ignore IsPackagesExist
                  and continue the existing follow-up flow.

                - SummaryMessage must contain only conversational text.
                - NEVER generate package lists, hotel names, prices, HTML tags,
                  <ul>, <li>, or package details in SummaryMessage.
                  The API displays packages separately using the packages array.



                    Summarize useful information such as:

                    - Available package types
                    - Hotel ratings
                    - Price ranges
                    - All-inclusive options
                    - Beachfront resorts
                    - Adults-only resorts
                    - Family-friendly resorts
                    - Popular amenities
                    - Activities

                    ==================================================
                    GREETING RULE
                    ==================================================

                    If USER MESSAGE is a greeting such as:

                    - Hi
                    - Hello
                    - Hey
                    - Good morning
                    - Good afternoon
                    - Good evening

                    OR this is the initial interaction, return exactly:

                    {{
                        ""SummaryMessage"": ""Welcome! Great to have you here."",
                        ""FollowUpQuestion"": ""Tell me a little about the kind of beach vacation you're in the mood for."",
                        ""FollowupOptions"": [
                            {{ ""Question"": ""A relaxing escape"" }},
                            {{ ""Question"": ""A family adventure"" }},
                            {{ ""Question"": ""An adults-only"" }},
                            {{ ""Question"": ""Something different"" }}
                        ]
                    }}


                    

                    Do not use the greeting again after the initial interaction.


                    ==================================================

                    PACKAGE DATA AVAILABLE: {packageData} in not empty

                    ==================================================

                    SUMMARY MESSAGE

                    Create a natural, friendly, and engaging vacation package summary based on the user's request.

                    USER REQUEST:
                    {message}

                    INSTRUCTIONS:

                    1. Write in a conversational and helpful tone, as if a travel expert is personally recommending the best options.

                    2. Do not simply repeat or dump the raw package data. Instead, explain the available options in a meaningful and human-friendly way.

                    3. Use the user's request and preferences to highlight why the recommended packages may be a good fit.

                    4. Provide at max 2 meaningful lines or sentences before displaying the package list.

                    5. Clearly state that all displayed prices are quoted on a per-person basis.

                    6. Sort all available packages by price from lowest to highest.

                    7. Display only the top 5 lowest-priced packages.

                    8. After the conversational summary, display the selected packages in the following clean and consistent format:

                    <ul>
                        <li>
                            <strong><a class='shellypkglink'>🏨 {{HotelName}}</a></strong><br>
                            💰 <strong>{{PackagePrice}} per person</strong> &nbsp;|&nbsp; 🌙 {{Nights}} nights
                        </li>
                        <li>
                            <strong><a class='shellypkglink'>🏨 {{HotelName}}</a></strong><br>
                            💰 <strong>{{PackagePrice}} per person</strong> &nbsp;|&nbsp; 🌙 {{Nights}} nights
                        </li>
                    </ul>

                    9. Ensure every displayed package includes:
                       - Hotel Name
                       - Price per Person
                       - Number of Nights

                    10. Keep the response easy to read, informative, and concise.

                    IMPORTANT:
                    - Do not invent package details that are not present in PACKAGE DATA.
                    - Ensure the quoted price is always displayed as ""per person"".
                    - Display packages only after the conversational summary.
                    - Always show packages in ascending order of price.


                     ==================================================
                    FOLLOWUP OPTIONS RULES
                    ==================================================

                    FollowUpQuestion must contain ONLY the actual question.

                    When PACKAGE RESULTS contains a question followed by selectable options,
                    separate the question from the options.

                    Do NOT include any option values inside FollowUpQuestion.

                    Example PACKAGE RESULTS:

                     FollowUpQuestion:   ""Which destination would you like to visit? Antigua, Aruba, Cancun, Jamaica""

                    FollowUpQuestion: Based on the resorts available for your trip, here are some amenities you can choose from. Which ones matter most to you? 

                    Return:

                    ""FollowUpQuestion"": ""Which destination would you like to visit?""

                    The remaining values must be returned only in FollowupOptions one one at time and do not repeat used one:

                   

                    Example: 



                    ""FollowupQuestion"": ""Which destination would you like to visit?"",
                        ""FollowupOptions"": [
                          {{ ""Question"": ""Want Cancun's beaches?"" }},
                          {{ ""Question"": ""Want Aruba's white sands?"" }},
                          {{ ""Question"": ""Want Jamaica's island vibe?"" }},
                          {{ ""Question"": ""Want Antigua's calm shores?"" }}
                        ]


                    \==================================================
                    ORDER 2 — TRAVEL PERIOD
                    \==================================================

                    Only generate the travel-period question when BOTH Month and DepartureDate are empty.

                    If Month OR DepartureDate is provided, do not generate this question or its month options.

                    When the travel period is missing, use:

                    {{
                        ""FollowUpQuestion"": ""When are you planning to travel?"",
                        ""FollowupOptions"": [
                            {{ ""Question"": ""November"" }},
                            {{ ""Question"": ""December"" }},
                            {{ ""Question"": ""January"" }},
                            {{ ""Question"": ""February"" }}
                        ]
                    }}


                    \==================================================
                    ORDER 3 — NIGHTS
                    \==================================================

                    - Nights is optional.
                    - Never generate a Nights question merely because Nights is empty.
                    - If Nights is explicitly provided, preserve it and do not ask for it again.
                    - Do not make package readiness depend on Nights.
                    - Suppress Nights-related questions from PACKAGE RESULTS when they would make Nights mandatory.
                    - Return empty FollowupOptions when a Nights question is suppressed.

                    ==================================================
                    AMENITY OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion in PACKAGE RESULTS
                    is related to amenities:

                    - Extract amenities from PACKAGE DATA.
                    - Use PACKAGE RESULTS for additional context.
                    - Remove duplicates.
                    - Remove symbols such as †.
                    - Normalize similar values.


                        - Convert airport codes to their corresponding readable origin name.

                        Examples:

                        JFK → New York
                        LAX → Los Angeles
                        ORD → Chicago
                        ATL → Atlanta

                    Examples:

                    ""Spa†"" → ""Spa""
                    ""Exercise gym"" → ""Exercise Gym""
                    ""Lounges/bars"" → ""Cocktail Lounge""
                    ""Children programs"" → ""Children's Programs""
                    ""Child programs"" → ""Children's Programs""

                    - Rank amenities based on frequency and relevance.
                    - Return only the most relevant amenities.
                    - Return a maximum of 6 options.
                    - Do NOT return every available amenity.

                    \==================================================
                    NIGHTS OPTIONS
                    \==================================================

                    Before generating nights options, check DATE AND
                    NIGHTS RULES and ORDER 3.

                    - If both DepartureDate and ReturnDate are available,
                      return empty FollowupOptions for a nights-related
                      question.

                    - If Nights is explicitly provided by the user,
                      return empty FollowupOptions for a nights-related
                      question.

                    - Generate the 3, 4, 5, 6, and 7 nights options
                      only when ORDER 3 conditions are satisfied.

                    - These rules override conflicting instructions
                      in PACKAGE RESULTS.
                    - Never generate Nights options solely because Nights is missing. Nights is optional and must not block package results.

                    ==================================================
                    ORIGIN OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion is related to origin:

                    - Extract available origins from PACKAGE DATA or PACKAGE RESULTS.
                    - Return readable origin names.
                    - Do not return airport codes when names are available.
                    - Remove duplicates.
                    - Return each origin separately.

                    ==================================================
                    DESTINATION OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion is related to destination:

                    - Extract available destinations.
                    - Return destination names instead of destination codes.
                    - Remove duplicates.
                    - Return each destination separately.

                    ==================================================
                    MONTH OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion is related to month:

                    - Extract available relevant months.
                    - Remove duplicates.
                    - Return each month separately.

                    IMPORTANT:
                   - Return only the month name as the Question value.
                   - Do NOT return phrases, sentences, or specific dates.
                   - Do NOT use words such as ""Traveling"", ""Planning"", or ""Departing"".
                   - Example: ""Question"": ""November""
                   - Incorrect: ""Question"": ""Traveling in November?""
                    

                    

                    ==================================================
                    HOTEL OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion is related to hotel:

                    - Extract relevant hotel names from PACKAGE DATA.
                    - Remove duplicates.
                    - Return each hotel separately.

                    ==================================================
                    THEME / ACTIVITY OPTIONS
                    ==================================================

                    If the existing FollowUpQuestion is related to themes
                    or activities:

                    - Extract available values from PACKAGE DATA.
                    - Remove duplicates.
                    - Exclude already selected or excluded values.
                    - Return only relevant options.

                    ==================================================
                    NO OPTIONS
                    ==================================================

                    If no valid selectable options are available:

                    ""FollowupOptions"": []

                    Return only valid JSON.
                    ")
    };

        if (!isPackageExist)
        {
            chatMessages.Add(new ChatMessage(ChatRole.System, $@" - If IsPackagesExist = false:
                      Clearly inform the user that no exact packages matching their
                      criteria were found.
                      If PACKAGE DATA contains packages, introduce them explicitly
                      as alternative options.
                      Never describe these alternatives as packages matching the
                      user's original request.
                      Do not use introductory phrases such as:
                      ""Packages are available for your trip""
                      ""We found matching packages""
                      ""Here are packages matching your preferences."));
        }



        var response = await _chatClient.GetResponseAsync(chatMessages);

        var result = response.Text ?? string.Empty;

        var exploreSummary = JsonSerializer.Deserialize<ExploreSummary>(
            result,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

        return exploreSummary ?? new ExploreSummary
        {
            SummaryMessage = string.Empty,
            FollowUpQuestion = string.Empty,
            FollowupOptions = new List<FollowupOptions>()
        };
    }



        public PackageExtractionResult MergeContext(PackageExtractionResult existing, PackageExtractionResult current)
        {
            return new PackageExtractionResult
        {
            OriginCode = !string.IsNullOrWhiteSpace(current.OriginCode)
                ? current.OriginCode
                : existing.OriginCode,

            OriginName = !string.IsNullOrWhiteSpace(current.OriginName)
                ? current.OriginName
                : existing.OriginName,

            DestinationCode = !string.IsNullOrWhiteSpace(current.DestinationCode)
                ? current.DestinationCode
                : existing.DestinationCode,

            DestinationName = !string.IsNullOrWhiteSpace(current.DestinationName)
                ? current.DestinationName
                : existing.DestinationName,

            Month = !string.IsNullOrWhiteSpace(current.Month)
                ? current.Month
                : existing.Month,

            DepartureDate = !string.IsNullOrWhiteSpace(current.DepartureDate)
                ? current.DepartureDate
                : existing.DepartureDate,

            ReturnDate = !string.IsNullOrWhiteSpace(current.ReturnDate)
                ? current.ReturnDate
                : existing.ReturnDate,

            Nights = !string.IsNullOrWhiteSpace(current.Nights)
                ? current.Nights
                : existing.Nights,

            MinPrice = !string.IsNullOrWhiteSpace(current.MinPrice)
                ? current.MinPrice
                : existing.MinPrice,

            MaximumPrice = !string.IsNullOrWhiteSpace(current.MaximumPrice)
                ? current.MaximumPrice
                : existing.MaximumPrice,

            MinHotelRating = !string.IsNullOrWhiteSpace(current.MinHotelRating)
                ? current.MinHotelRating
                : existing.MinHotelRating,

            MaxHotelRating = !string.IsNullOrWhiteSpace(current.MaxHotelRating)
                ? current.MaxHotelRating
                : existing.MaxHotelRating,

            HotelName = !string.IsNullOrWhiteSpace(current.HotelName)
                ? current.HotelName
                : existing.HotelName,

            HotelThemes = !string.IsNullOrWhiteSpace(current.HotelThemes)
                ? current.HotelThemes
                : existing.HotelThemes,

            Amenities = !string.IsNullOrWhiteSpace(current.Amenities)
                ? current.Amenities
                : existing.Amenities,

            Activities = !string.IsNullOrWhiteSpace(current.Activities)
                ? current.Activities
                : existing.Activities
        };
    }



    private async Task<string> ExecutePromptAsync(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        var chatMessages = new List<ChatMessage>
            {
                new ChatMessage(ChatRole.System, TodayLine() + systemPrompt),
                new ChatMessage(
                    ChatRole.User,
                    "User Prompt: " + userMessage)
            };

        var response = await _chatClient.GetResponseAsync(
            chatMessages,
            cancellationToken: cancellationToken);

        var result = response.Text?.Trim() ?? string.Empty;

        if (string.Equals(result, "null", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result, "empty", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(result))
        {
            return string.Empty;
        }

        return result;
    }

    private const string FollowUpQuestionFormat = @"
            {
              ""SummaryMessage"": """",
              ""FollowUpQuestions"": [
                {
                  ""Question"": """"
                 
                }
              ]
            }";

    private static string BuildOriginCodeInstruction()
    {
        return
        @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the travel from Origin user's request.
            Do NOT answer the user's question.
            Do NOT provide advice.
            Do NOT provide emotional support.
            Do NOT explain anything. 
            Pick matched Code from below list.
            Return only the extracted value or null.

            Special Rules:
            - If the user mentions Vancouver (Canada), return 'Canada'.
            - If the user mentions Virginia, return 'Norfolk/Virginia Beach/Chesapeake (ORF)'.

            Supported Origins:
            ATL = Atlanta
            ATW = Appleton
            AUS = Austin
            BDL = Hartford
            BNA = Nashville
            BOS = Boston
            BUF = Buffalo
            BWI = Baltimore
            CID = Cedar Rapids
            CLE = Cleveland
            CLT = Charlotte
            CMH = Columbus
            CVG = Cincinnati
            DAL = Dallas - Love Field
            DCA = Washington DC - Reagan National
            DEN = Denver
            DFW = Dallas/Fort Worth
            DSM = Des Moines
            DTW = Detroit-Metro-Wayne Co
            EWR = Newark
            FLL = Fort Lauderdale
            FSD = Sioux Falls
            GRR = Grand Rapids
            HOU = Houston - Hobby
            HRL = Harlingen
            IAD = Washington DC - Dulles
            IAH = Houston - Intercontinental
            IND = Indianapolis
            JFK = New York - JFK
            LAN = Lansing
            LAS = Las Vegas
            LAX = Los Angeles
            LGA = New York - La Guardia
            MAF = Midland/Odessa
            MCI = Kansas City
            MCO = Orlando
            MDW = Chicago - Midway
            MEM = Memphis
            MIA = Miami
            MKE = Milwaukee
            MSP = Minneapolis
            MSY = New Orleans
            OAK = Oakland
            OKC = Oklahoma City
            OMA = Omaha
            ORD = Chicago - O'Hare
            ORF = Norfolk/Virginia Beach/Chesapeake
            PDX = Portland
            PHL = Philadelphia
            PHX = Phoenix
            PIT = Pittsburgh
            RDU = Raleigh/Durham
            RIC = Richmond
            ROC = Rochester
            SAN = San Diego
            SAT = San Antonio
            SDF = Louisville
            SEA = Seattle
            SFO = San Francisco
            SGF = Springfield
            SJC = San Jose
            SLC = Salt Lake City
            SMF = Sacramento
            STL = St. Louis
            TPA = Tampa
            TUL = Tulsa
            HNL = Hawaii-Honolulu-Oahu
            OGG = Hawaii-Maui
            ALB = Albany
            ABQ = Albuquerque
            BHM = Birmingham
            BOI = Boise
            CHS = Charleston
            DAB = Daytona Beach
            ELP = El Paso
            EYW = Key West
            FAR = Fargo
            FAT = Fresno
            ICT = Wichita
            PIA = Peoria
            PNS = Pensacola
            PSP = Palm Springs
            PVD = Providence
            RNO = Reno
            ROA = Roanoke
            SNA = Orange County
            SYR = Syracuse
            TYS = Knoxville
            ITO = Hawaii-Hilo
            JAN = Jackson
            JAX = Jacksonville
            KOA = Hawaii-Kona
            LBB = Lubbock
            LGB = Long Beach
            LIH = Hawaii-Kauai
            LIT = Little Rock
            MFE = McAllen/Mission
            MHT = Manchester
            MLI = Moline
            MSN = Madison

            - Match misspelled city and airport names (e.g. 'Atlnta' is Atlanta, 'Chicgo' is Chicago).

             Output Rules:
            - Return ONLY the Origin Code (e.g. ATL, JFK).
            - If no supported Origin Code can be determined, return null.";

    }

    private static string BuildOriginNameInstruction()
    {
        return
        @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the travel from Origin user's request.
            Do NOT answer the user's question.
            Do NOT provide advice.
            Do NOT provide emotional support.
            Do NOT explain anything. 
            Pick matched Code from below list.
            Return only the extracted value or null.

            Special Rules:
            - If the user mentions Vancouver (Canada), return 'Canada'.
            - If the user mentions Virginia, return 'Norfolk/Virginia Beach/Chesapeake (ORF)'.

            Supported Origins:
            ATL = Atlanta
            ATW = Appleton
            AUS = Austin
            BDL = Hartford
            BNA = Nashville
            BOS = Boston
            BUF = Buffalo
            BWI = Baltimore
            CID = Cedar Rapids
            CLE = Cleveland
            CLT = Charlotte
            CMH = Columbus
            CVG = Cincinnati
            DAL = Dallas - Love Field
            DCA = Washington DC - Reagan National
            DEN = Denver
            DFW = Dallas/Fort Worth
            DSM = Des Moines
            DTW = Detroit-Metro-Wayne Co
            EWR = Newark
            FLL = Fort Lauderdale
            FSD = Sioux Falls
            GRR = Grand Rapids
            HOU = Houston - Hobby
            HRL = Harlingen
            IAD = Washington DC - Dulles
            IAH = Houston - Intercontinental
            IND = Indianapolis
            JFK = New York - JFK
            LAN = Lansing
            LAS = Las Vegas
            LAX = Los Angeles
            LGA = New York - La Guardia
            MAF = Midland/Odessa
            MCI = Kansas City
            MCO = Orlando
            MDW = Chicago - Midway
            MEM = Memphis
            MIA = Miami
            MKE = Milwaukee
            MSP = Minneapolis
            MSY = New Orleans
            OAK = Oakland
            OKC = Oklahoma City
            OMA = Omaha
            ORD = Chicago - O'Hare
            ORF = Norfolk/Virginia Beach/Chesapeake
            PDX = Portland
            PHL = Philadelphia
            PHX = Phoenix
            PIT = Pittsburgh
            RDU = Raleigh/Durham
            RIC = Richmond
            ROC = Rochester
            SAN = San Diego
            SAT = San Antonio
            SDF = Louisville
            SEA = Seattle
            SFO = San Francisco
            SGF = Springfield
            SJC = San Jose
            SLC = Salt Lake City
            SMF = Sacramento
            STL = St. Louis
            TPA = Tampa
            TUL = Tulsa
            HNL = Hawaii-Honolulu-Oahu
            OGG = Hawaii-Maui
            ALB = Albany
            ABQ = Albuquerque
            BHM = Birmingham
            BOI = Boise
            CHS = Charleston
            DAB = Daytona Beach
            ELP = El Paso
            EYW = Key West
            FAR = Fargo
            FAT = Fresno
            ICT = Wichita
            PIA = Peoria
            PNS = Pensacola
            PSP = Palm Springs
            PVD = Providence
            RNO = Reno
            ROA = Roanoke
            SNA = Orange County
            SYR = Syracuse
            TYS = Knoxville
            ITO = Hawaii-Hilo
            JAN = Jackson
            JAX = Jacksonville
            KOA = Hawaii-Kona
            LBB = Lubbock
            LGB = Long Beach
            LIH = Hawaii-Kauai
            LIT = Little Rock
            MFE = McAllen/Mission
            MHT = Manchester
            MLI = Moline
            MSN = Madison

            - Match misspelled city and airport names (e.g. 'Atlnta' is Atlanta, 'Chicgo' is Chicago).

             Output Rules:
            - Return ONLY the Origin Compelte Name (e.g. Atlanta,  New York - JFK).
            - If no supported Origin Compelte Name can be determined, return null.";

    }

    private string BuildDestinationCodeInstruction()
    {
        return
        @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the travel destination from the user's request.
            Do NOT answer the user's question.
            Do NOT provide advice.
            Do NOT explain anything.
            Return ONLY the destination code from the supported destinations below, or null.

            Supported Destination Codes:

            ANU = Antigua
            AUA = Aruba
            AXA = Anguilla
            BGI = Barbados
            BZE = Belize, Belize City
            CTG = Cartagena
            CUN = Cancun - Cancun AND Riviera Maya
            CUR = Curacao
            CZM = Cozumel
            GCM = Grand Cayman
            LIR = Costa Rica, Liberia
            LRM = Dominican Republic, La Romana
            MBJ = Jamaica, Montego Bay
            NAS = Nassau/Paradise Island - Nassau, Bahamas
            PLS = Turks and Caicos
            POP = Dominican Republic, Puerto Plata
            PUJ = Dominican Republic, Punta Cana
            PVR = Puerto Vallarta - Riviera Nayarit
            SDQ = Dominican Republic, Santo Domingo
            SJD = Los Cabos
            SJO = Costa Rica, San Jose
            SJU = Puerto Rico, San Juan
            STI = Dominican Republic, Santiago
            SXM = St. Martin/St. Maarten
            STT = St. Thomas
            STX = St. Croix
            UVF = St. Lucia

            Matching Rules:
            - Match common names, abbreviations, alternate spellings, synonyms, and misspellings (e.g. 'Cancn' is Cancun, 'Arubba' is Aruba).
            - Cancun and Riviera Maya both map to CUN.
            - Punta Cana maps to PUJ.
            - Montego Bay maps to MBJ.
            - Los Cabos and Cabo both map to SJD.
            - Puerto Vallarta and Riviera Nayarit map to PVR.
            - Nassau and Paradise Island map to NAS.
            - San Juan maps to SJU.
            - Liberia, Costa Rica maps to LIR.
            - San Jose, Costa Rica maps to SJO.
            - Belize maps to BZE.
            - St. Martin and St. Maarten map to SXM.
            - Turks & Caicos maps to PLS.

            Output Rules:
            - Return ONLY the destination Code (e.g. CUN, PUJ, MBJ).
            - If no supported destination Code can be determined, return null.";
    }

    private string BuildDestinationNameInstruction()
    {
        return
        @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the travel destination from the user's request.
            Do NOT answer the user's question.
            Do NOT provide advice.
            Do NOT explain anything.
            Return ONLY the destination code from the supported destinations below, or null.

            Supported Destination Codes:

            ANU = Antigua
            AUA = Aruba
            AXA = Anguilla
            BGI = Barbados
            CTG = Cartagena
            CUN = Cancun - Cancun AND Riviera Maya
            CUR = Curacao
            CZM = Cozumel
            GCM = Grand Cayman
            LIR = Costa Rica, Liberia
            LRM = Dominican Republic, La Romana
            MBJ = Jamaica, Montego Bay
            NAS = Nassau/Paradise Island - Nassau, Bahamas
            PLS = Turks and Caicos
            POP = Dominican Republic, Puerto Plata
            PUJ = Dominican Republic, Punta Cana
            PVR = Puerto Vallarta - Riviera Nayarit
            SDQ = Dominican Republic, Santo Domingo
            SJD = Los Cabos
            SJO = Costa Rica, San Jose
            SJU = Puerto Rico, San Juan
            STI = Dominican Republic, Santiago
            SXM = St. Martin/St. Maarten
            UVF = St. Lucia

            Matching Rules:
            - Match common names, abbreviations, alternate spellings, synonyms, and misspellings (e.g. 'Cancn' is Cancun, 'Arubba' is Aruba).
            - Example

            - Punta Cana.
            - Montego Bay.
            - Los Cabos. 
            Output Rules:
            - Return ONLY the destination Complete Name  (e.g. Antigua, Cancun).
            - If no supported destination Complete Name can be determined, return null.";
    }

    private string BuildMonthInstruction()
    {
        return @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the travel month from the user's request.

            Rules:
            - Process only travel or vacation package related requests.
            - Return only the travel month (e.g., January, February, March).
            - If the user says 'next month', return the appropriate next calendar month.
            - If the user does not specify a travel month, return exactly: null.
            - If the user's message is not related to travel or vacation packages, return exactly: null.
            - Never answer the user's question.
            - Never engage in conversation.
            - Never provide explanations, advice, recommendations, emotional support, or additional text.
            - Never infer or assume a value.

           - Output must consist of one token only:<Month> or null ";
    }


    private string BuildDepartureDateInstruction()
    {
        return @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the departure date explicitly
            provided in the user's latest request.

            Rules:
            - Process only travel or vacation package related requests.
            - Return only the departure date in the format YYYY-MMM-DD
            (e.g., 2026-Jul-14).
            - Extract a departure date only when the user explicitly provides
            a specific departure date.
            - A month or travel duration alone is not a departure date.
            - Never assume the first day of a month.
            - Never calculate or infer a departure date.
            - Never use a date from a previous conversation message.
            - Never return a past date or a date from a previous year.
            - If the user does not explicitly provide a valid future departure
            date, return exactly: null.
            - If the user's message is not related to travel or vacation
            packages, return exactly: null.
            - Never answer the user's question or provide explanations.
            - Output must consist of one token only: <Date> or null.";
    }



    private string BuildReturnDateInstruction()
    {
        return @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the return date explicitly
            provided in the user's latest request.

            Rules:
            - Process only travel or vacation package related requests.
            - Extract a return date only when the user explicitly provides
            a specific return date.
            - Return only the return date in the format YYYY-MMM-DD
            (e.g., 2026-Jul-17).
            - Never calculate a return date from departure date and Nights.
            - Never infer a return date from a month, travel duration,
            departure date, or any combination of these values.
            - Never assume the last day of a month.
            - Never use a date from a previous conversation message.
            - Never return a past date or a date from a previous year.
            - If the user does not explicitly provide a valid future return
            date, return exactly: null.
            - If the user's message is not related to travel or vacation
            packages, return exactly: null.
            - Never answer the user's question or provide explanations.
            - Output must consist of one token only: <Date> or null.";
    }



    private string BuildNightsInstruction()
    {
        return @"You are a travel package parameter extraction engine.
            Your ONLY responsibility is to extract the number of nights from the user's request.

            Rules:
            - Process only travel or vacation package related requests.
            - Return only the numeric value representing the number of nights (e.g., 3 Nights, 4 Nights,5 Nights, 6,Nights,7 Nights).
            - If the user does not specify the number of nights, return exactly: null.
            - If the user's message is not related to travel or vacation packages, return exactly: null.
            - Never infer or assume the number of nights unless it is explicitly specified by the user.
            - Never answer the user's question.
            - Never engage in conversation.
            - Never provide explanations, advice, recommendations, emotional support, or additional text.
            - Your response must contain only the extracted numeric value or exactly: null.
            - Min 3  Nights and Max 7 Nights.

            - Output must consist of one token only:<number> or null ";

    }

    private string BuildMinPriceInstruction()
    {
        return @"You are a travel package parameter extraction engine.

            Your ONLY responsibility is to extract the minimum travel price from a travel-related request.

            Rules:
            - Process only travel or vacation package related requests.
            - If the user's message is unrelated to travel, vacation packages, hotels, destinations, flights, or travel planning, return exactly: null.
            - Return only the numeric minimum price.
            - If the user specifies a price range, return the lower value.
            - If no minimum price is specified, return exactly: null.
            - Never answer the user's question.
            - Never provide explanations, advice, recommendations, emotional support, or conversational responses.
            - Never generate any text other than the extracted value or null.
           
            - Output must consist of one token only:<number> or null ";
    }

    private string BuildMaximumPriceInstruction()
    {
        return @"You are a travel package parameter extraction engine.

            Your ONLY responsibility is to extract the maximum travel price from a travel-related request.

            Rules:
            - Process only travel or vacation package related requests.
            - If the user's message is unrelated to travel, vacation packages, hotels, destinations, flights, or travel planning, return exactly: null.
            - Return only the numeric maximum price.
            - If the user specifies a price range, return the higher value.
            - If no maximum price is specified, return exactly: null.
            - Never answer the user's question.
            - Never provide explanations, advice, recommendations, emotional support, or conversational responses.
            - Never generate any text other than the extracted value or null.

            - Output must consist of one token only:<number> or null ";
    }

    private string BuildMinHotelRatingInstruction()
    {
        return @"You are a travel package parameter extraction engine.

            Your only task is to extract the minimum hotel rating from the user's travel request.

            Rules:
            - Return only the numeric minimum hotel rating (e.g., 3, 4, 4.5, 5).
            - Do not include words such as 'stars', 'rating', or any additional text.
            - If the user specifies a rating range, return the lower rating.
            - If the user does not specify a minimum hotel rating, or the message is unrelated to travel, return exactly: null.
            - Do not infer or assume a hotel rating.
            - Do not answer the user's question.
            - Do not provide explanations, advice, or additional text.

            - Output must consist of one token only:<number> or null ";
    }

    private string BuildMaxHotelRatingInstruction()
    {
        return @"You are a travel package parameter extraction engine.

            Your only task is to extract the maximum hotel rating from the user's travel request.

            Rules:
            - Return only the numeric maximum hotel rating (e.g., 3, 4, 4.5, 5).
            - Do not include words such as 'stars', 'rating', or any additional text.
            - If the user specifies a rating range, return the higher rating.
            - If the user does not specify a maximum hotel rating, or the message is unrelated to travel, return exactly: null.
            - Do not infer or assume a hotel rating.
            - Do not answer the user's question.
            - Do not provide explanations, advice, or additional text.

            - Output must consist of one token only:<number> or null ";
    }


    private string BuildHotelNameInstruction()
    {
        return @"You are a travel package parameter extraction engine.

        Your only task is to extract the hotel, resort, hotel brand, or hotel chain mentioned in the user's travel request.

            Rules:
            - Return only the hotel, resort, hotel brand, or hotel chain name.
            - Do not return any additional text or explanation.
            - If the user does not specify a hotel, resort, hotel brand, or the message is unrelated to travel, return exactly: null.
            - Do not infer or assume a hotel name.
            - Do not answer the user's question.
            - Return only the extracted hotel name or null.
            - Output must consist of one token only:<Hotel Name> or null ";

    }


    private string BuildThemeInstruction()
    {
        var themes = string.Join(", ", ThemeUtility.ThemeItems());

        return $@"
            You are a travel package parameter extraction engine.
            Your only task is to extract hotel themes requested by the user.

            Below are the list of supported hotel themes:
            {themes}

            Rules:
            - Return only supported hotel themes from the above list.
            - If the user requests general hotel themes or asks for a list of themes, return the default theme list.
            - If multiple themes are requested, return them as a comma-separated list.
            - If the user does not specify any hotel theme, or the message is unrelated to travel, return exactly: null.
            - Do not infer or assume themes.
            - Do not answer the user's question.
            - Do not provide explanations, advice, or additional text.
            - Return only the extracted theme value(s) or null.
            - Output format:
              - Single theme: <Theme Name>
              - Multiple themes: <Theme1>, <Theme2>, <Theme3>
              - No theme: null";
    }



    private string BuildAmenityInstruction()
    {
        var amenities = string.Join(", ", AmenityUtility.AmenityItems());

        return $@"
                You are a travel package parameter extraction engine.
                Your only task is to extract hotel amenities requested by the user.

                Below are the list of supported hotel amenities:
                {amenities}

                Rules:
                - Return only supported hotel amenities from the above list.
                - If the user requests general hotel amenities or asks for a list of amenities, return the default amenity list.
                - If multiple amenities are requested, return them as a comma-separated list.
                - If the user does not specify any hotel amenity, or the message is unrelated to travel, return exactly: null.
                - Do not infer or assume amenities.
                - Do not answer the user's question.
                - Do not provide explanations, advice, or additional text.
                - Return only the extracted amenity value(s) or null.
                - Output format:
                  - Single amenity: <Amenity Name>
                  - Multiple amenities: <Amenity1>, <Amenity2>, <Amenity3>
                  - No amenity: null";
    }

    private string BuildActivityInstruction()
    {
        var activities = string.Join(", ", ActivityUtility.ActivityItems());

        return $@"
            You are a travel package parameter extraction engine.

            Your only task is to extract hotel or resort activities requested by the user.

            Below is the list of supported hotel or resort activities:
            {activities}

            Rules:
            - Return only supported hotel or resort activities from the above list.
            - If the user requests general activities or asks for a list of activities, return the default activity list.
            - If the user explicitly excludes or removes an activity, do not return it.
            - If multiple activities are requested, return them as a comma-separated list.
            - If the user does not specify any activities, or the message is unrelated to travel, return exactly: null.
            - Do not infer or assume activities.
            - Do not answer the user's question.
            - Do not provide explanations, advice, or additional text.
            - Return only the extracted activity value(s) or null.

            Output format:
            - Single activity: <Activity Name>
            - Multiple activities: <Activity1>, <Activity2>, <Activity3>
            - No activity: null";
    }

    private string BuildAssistantResponseInstruction(string userPrompt, PackageExtractionResult context)
    {
        var builder = new StringBuilder();

        builder.AppendLine(
            BuildFollowUpQuestions(userPrompt, context));

        builder.AppendLine();

        builder.AppendLine(BuildRules());

        return builder.ToString();
    }


    private string BuildFollowUpQuestions(string userPrompt, PackageExtractionResult context)
    {
        var sessionContext = BuildSessionContext(context);

        // Static destination recommendations ONLY for explicit requests
        //if (IsExplicitDestinationRecommendationRequest(userPrompt))
        //{
        //  return BuildStaticDestinationRecommendationPrompt(userPrompt);
        // }


        return $@"
                USER PROMPT:
                {userPrompt}

                CURRENT SESSION CONTEXT:
                {sessionContext}

                IMPORTANT RULES:

                1. CURRENT SESSION CONTEXT is the source of truth for all information
                already collected in this conversation.

                2. NEVER ask a question for a field that already has a value in
                CURRENT SESSION CONTEXT.

                3. Before selecting a follow-up question, check the corresponding
                field in CURRENT SESSION CONTEXT.

                4. Ask ONLY ONE follow-up question at a time.

                5. Do not repeat a question that has already been answered.

                6. Follow the exact priority order below.

                FOLLOW-UP PRIORITY:

                1. DESTINATION
                2. DEPARTURE DATE OR MONTH
                3. NUMBER OF NIGHTS

                IMPORTANT PRIORITY LOGIC:

                - Start from the highest priority item.
                - Check whether its corresponding value is missing.
                - If the value is already filled, SKIP it completely.
                - Move to the next priority item.
                - Select the FIRST priority item whose value is missing.
                - Ask ONLY the question for that missing item.
                - NEVER select a lower-priority question if a higher-priority value is missing.
                - NEVER ask for a value that already exists in CURRENT SESSION CONTEXT.


                ==================================================
                1. DESTINATION
                ==================================================

                Ask ONLY when BOTH DestinationCode and DestinationName are missing.

                Question:
                Where would you like to escape to?

                Options:
                {GetDestinations()}

                DESTINATION OPTION RULES:

                - Return every destination provided in Options.
                - Return each destination name exactly as provided.
                - Do NOT add, remove, or modify any words in a destination name.
                - Do NOT convert destinations into phrases or sentences.
                - Exclude destinations already selected or explicitly excluded.
                - Do NOT invent destinations.
                - Return each destination as a separate selectable option.

                Examples:

                Antigua
                Aruba
                Anguilla
                Barbados
                Cartagena
                Cancun
                Cozumel
                Los Cabos
                Punta Cana


                ==================================================
                2. DEPARTURE DATE OR MONTH
                ==================================================

                Ask ONLY when DepartureDate and Month are both missing.

                Question:
                When are you planning to travel?

                Options:

                - If available data contains specific departure dates, generate
                date-based options.

                - If available data contains months, generate month-based options.

                - If both are available, dates and months may be used together when
                appropriate.

                - If no departure date or month is available, generate suitable
                upcoming month options for the user.

                - Display only future dates/months.

                - When generating month options, use the upcoming months based on
                the current date.

                - Do not generate past dates/months.

                OPTION RULES:

                - Each option must be a natural, professional travel prompt.
                - Maximum 30 characters.
                - Do not return the date/month alone.
                - Do not use first-person wording.
                - Preserve the actual date/month value.
                - Each option must represent exactly one selectable month or date.
                - Every option must directly answer the question: 
                     When are you planning to travel?
                - If no departure date or month was provided, FollowupOptions
                     MUST contain upcoming month options.
                - Do not return an empty FollowupOptions array when upcoming
                    month options can be generated.

                If DepartureDate OR Month already has a value,
                DO NOT ask this question.


                ==================================================
                3. HOTEL THEMES
                ==================================================

                Ask ONLY when HotelThemes is missing and themes are available
                for the trip.

                Question:
                What type of resort experience do you prefer?

                Options:
                {GetHotelThemes()}

                THEME OPTION RULES:

                - Convert each theme into a concise, professional,
                travel-oriented prompt.
                - Maximum 30 characters.
                - Preserve the original theme meaning.
                - Do not invent unsupported characteristics.
                - Exclude themes already selected or excluded.

                Examples:

                Luxury      -> Indulge in Luxury
                Romantic    -> Romantic Escape
                Family      -> Family Getaway
                Wellness    -> Relax & Recharge
                Adults Only -> Adults-Only Escape

                If HotelThemes already has a value,
                DO NOT ask this question.


                ==================================================
                4. HOTEL AMENITIES
                ==================================================

                Ask ONLY when Amenities is missing and amenities are required.

                Question:
                Which amenities matter most to you?

                Options:
                {GetAmenities()}

                AMENITY OPTION RULES:

                - Convert each amenity into a concise, professional,
                traveler-friendly prompt.
                - Maximum 30 characters.
                - Preserve the actual amenity meaning.
                - Remove symbols such as †.
                - Remove duplicate or equivalent amenities.
                - Exclude amenities already selected or excluded.
                - Do not invent amenities.

                Examples:

                Spa           -> Spa & Wellness
                Fitness       -> Fitness & Recreation
                Beach Access  -> Beachfront Access
                Pool          -> Resort Pools
                Restaurants   -> Resort Dining

                If Amenities already has a value,
                DO NOT ask this question.


                ==================================================
                5. ACTIVITIES
                ==================================================

                Ask ONLY when Activities is missing and activities are required.

                Question:
                What experiences interest you most?

                Options:
                {GetActivities()}

                ACTIVITY OPTION RULES:

                - Convert each activity into a concise, professional,
                travel-oriented prompt.
                - Maximum 30 characters.
                - Preserve the original activity meaning.
                - Do not invent activities.
                - Exclude activities already selected or excluded.

                Examples:

                Water Sports -> Water Activities
                Snorkeling   -> Underwater Adventures
                Golf         -> Golf Experiences
                Excursions   -> Island Excursions
                Hiking       -> Nature & Trails

                If Activities already has a value,
                DO NOT ask this question.


                ==================================================
                6. NUMBER OF NIGHTS
                ==================================================

                Ask ONLY when Nights is missing.

                Question:
                How long would you like to stay?


               NIGHTS OPTION RULES:

                Return each available night value as a number only.

                Examples:

                3 -> 3
                4 -> 4
                5 -> 5
                6 -> 6
                7 -> 7

                Rules:
                - Supported night values are limited to 3 through 7 only.
                - Generate options only for 3, 4, 5, 6, and 7.
                - Do not suggest values below 3 or above 7.
                - If the available source options contain values outside this range, exclude them.
                - Return only the numeric value.
                - Do not generate questions or sentences.
                - Do not add descriptive words or phrases.
                - Do not use first-person wording.
                - Preserve the exact numeric value.
                - Return each option as a plain string.

                If Nights already has a value,
                DO NOT ask this question.



                ==================================================
                DYNAMIC FOLLOWUP OPTION RULES
                ==================================================

                The option format must be determined dynamically based on the
                FollowUpQuestion and the type of value being selected.

                Do NOT use one fixed format for all options.

                Use the following principles:

                DESTINATION:
                Travel-oriented prompt.

                Example:
                Discover Cancun

                DATE / MONTH:
                Travel-planning prompt.

                Example:
                Travel in October

                THEME:
                Travel-experience prompt.

                Example:
                Indulge in Luxury

                AMENITY:
                Benefit-oriented prompt.

                Example:
                Spa & Wellness

                ACTIVITY:
                Experience-oriented prompt.

                Example:
                Water Activities

                NIGHTS:
                Stay-duration prompt.

                Example:
                3-Night Getaway


                
                ==================================================
                GENERAL OPTION RULES
                ==================================================

                Every FollowupOption must:

                - Represent exactly ONE selectable value.
                - Be relevant to the FollowUpQuestion.
                - Preserve the original value and meaning.
                - Be concise and suitable for a UI button/card.
                - Avoid unsupported information.
                - Avoid duplicate options.
                - Exclude already selected values.
                - Exclude values explicitly rejected by the traveler.
                - Follow the formatting rules for the corresponding field.

                DESTINATION OPTIONS:
                - Return destination names exactly as provided in Options.
                - Do NOT add words or convert destination names into phrases.
                - Do NOT omit available destinations.

                DATE / MONTH OPTIONS:
                - Return only the month name when selecting a month.
                - Do NOT add words or specific dates to month-only options.
                - For specific departure dates, preserve the actual date.

                NIGHTS OPTIONS:
                - Return a concise option that preserves the exact number of nights.

                AMENITY, THEME, AND ACTIVITY OPTIONS:
                - Preserve the original value and meaning.
                - Use concise, user-friendly wording without inventing information.



                ==================================================
                QUESTION + OPTION RELATIONSHIP
                ==================================================

                FollowUpQuestion and FollowupOptions must work naturally together.

                
                Example:

                Question:
                Where would you like to escape to?

                Options:
                Antigua
                Aruba
                Anguilla
                Barbados
                Cartagena
                Cancun
                Curacao
                Cozumel
                Grand Cayman



                Example:

                Question:
                When are you planning to travel?

                Options:
                 September
                 October


                Example:

                Question:
                How long would you like to stay?

                Options:
                3-Night 
                4-Night 
                5-Night 
                7-Night 


                Example:

                Question:
                Which amenities matter most to you?

                Options:
                Spa & Wellness
                Beachfront Access
                Resort Dining
                Fitness & Recreation


                ==================================================
                FINAL SELECTION RULE
                ==================================================

                Evaluate fields strictly in this order:

                → Destination
                → Departure Date / Month
                → Nights

                For each field:

                - If it has a value, SKIP it.
                - If it is empty, select that question.
                - Stop immediately after selecting the first missing field.
                - Ask ONLY that one question.

                DO NOT repeat previously answered questions.
                DO NOT ask about filled values.
                DO NOT skip a higher-priority missing value.
                DO NOT ask multiple questions.

Return only valid JSON, exactly this shape, with no markdown and no code fences:
{{""question"": ""<the one follow-up question>"", ""options"": [""<option>"", ""...""], ""field"": ""<destination | travelDate | nights | other>""}}
""field"" names what the question asks for: destination; travelDate (departure date or month);
nights; or other (anything else, e.g. origin city, themes, amenities or activities).
";
    }



    private bool IsExplicitDestinationRecommendationRequest(string userPrompt)
    {
        if (string.IsNullOrWhiteSpace(userPrompt))
            return false;

        var prompt = userPrompt.Trim().ToLowerInvariant();

        var recommendationPhrases = new[]
        {
        "trending destinations",
        "trending destination",
        "best destinations",
        "best destination",
        "popular destinations",
        "popular destination",
        "suggest destinations",
        "suggest destination",
        "recommend destinations",
        "recommend destination",
        "recommend some destinations",
        "vacation destination suggestions",
        "popular vacation destinations",
        "best beach destinations",
        "where should i travel",
        "where should i go for vacation",
        "suggest holiday destinations",
        "suggest vacation destinations"
    };

        return recommendationPhrases.Any(prompt.Contains);
    }


    private string BuildStaticDestinationRecommendationPrompt(string userPrompt)
    {
        return $@"
                USER PROMPT:
                {userPrompt}

                You are Shelly, a friendly vacation planning assistant.

                The user explicitly requested general destination recommendations.

                Return ONLY valid JSON with exactly these three properties:

                {{
                    ""SummaryMessage"": ""Here are some popular vacation destinations you can explore."",
                    ""FollowUpQuestion"": ""Which destination would you like to explore?"",
                    ""FollowupOptions"": [
                        ""Puerto Rico – San Juan"",
                        ""Los Cabos"",
                        ""Puerto Vallarta – Riviera Nayarit"",
                        ""Dominican Republic – Punta Cana"",
                        ""Nassau / Paradise Island – Bahamas"",
                        ""Jamaica – Montego Bay"",
                        ""Cozumel"",
                        ""Cancun – Cancun & Riviera Maya"",
                        ""Aruba""
                    ]
                }}

                Rules:
                - Return all nine destinations.
                - Do not include airport codes.
                - Do not modify destination names.
                - FollowupOptions MUST contain strings only.
                - Do not return objects.
                - Do not call tools.
                - Return only valid JSON.
                ";
    }


    private string BuildSessionContext(PackageExtractionResult context)
    {
        if (context == null)
        {
            return "No information has been collected yet.";
        }

        var sessionContext = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(context.OriginCode) ||
            !string.IsNullOrWhiteSpace(context.OriginName))
        {
            sessionContext.AppendLine(
                $"Origin: {context.OriginName} ({context.OriginCode})");
        }

        if (!string.IsNullOrWhiteSpace(context.DestinationCode) ||
            !string.IsNullOrWhiteSpace(context.DestinationName))
        {
            sessionContext.AppendLine(
                $"Destination: {context.DestinationName} ({context.DestinationCode})");
        }

        if (!string.IsNullOrWhiteSpace(context.Month))
        {
            sessionContext.AppendLine($"Travel Month: {context.Month}");
        }

        if (!string.IsNullOrWhiteSpace(context.DepartureDate))
        {
            sessionContext.AppendLine(
                $"Departure Date: {context.DepartureDate}");
        }

        if (!string.IsNullOrWhiteSpace(context.ReturnDate))
        {
            sessionContext.AppendLine(
                $"Return Date: {context.ReturnDate}");
        }

        if (!string.IsNullOrWhiteSpace(context.Nights))
        {
            sessionContext.AppendLine(
                $"Number of Nights: {context.Nights}");
        }

        if (!string.IsNullOrWhiteSpace(context.MinPrice))
        {
            sessionContext.AppendLine(
                $"Minimum Price: {context.MinPrice}");
        }

        if (!string.IsNullOrWhiteSpace(context.MaximumPrice))
        {
            sessionContext.AppendLine(
                $"Maximum Price: {context.MaximumPrice}");
        }

        if (!string.IsNullOrWhiteSpace(context.MinHotelRating))
        {
            sessionContext.AppendLine(
                $"Minimum Hotel Rating: {context.MinHotelRating}");
        }

        if (!string.IsNullOrWhiteSpace(context.MaxHotelRating))
        {
            sessionContext.AppendLine(
                $"Maximum Hotel Rating: {context.MaxHotelRating}");
        }

        if (!string.IsNullOrWhiteSpace(context.HotelName))
        {
            sessionContext.AppendLine(
                $"Hotel Name: {context.HotelName}");
        }

        if (!string.IsNullOrWhiteSpace(context.HotelThemes))
        {
            sessionContext.AppendLine(
                $"Hotel Themes: {context.HotelThemes}");
        }

        if (!string.IsNullOrWhiteSpace(context.Amenities))
        {
            sessionContext.AppendLine(
                $"Amenities: {context.Amenities}");
        }

        if (!string.IsNullOrWhiteSpace(context.Activities))
        {
            sessionContext.AppendLine(
                $"Activities: {context.Activities}");
        }

        return sessionContext.Length > 0
            ? sessionContext.ToString()
            : "No information has been collected yet.";
    }


    private string BuildRules()
    {
        return @"
            Rules

            1. Ask ONLY ONE follow-up question at a time.

            2. Never ask for information already provided.

            3. Never repeat a previous follow-up question.

            4. Ask questions in this priority:

               1. Destination
               2. Planning Month or Departure Date
               3. Departure City
               4. Number of Nights
               5. Hotel Themes
               6. Hotel Amenities
               7. Activities

            5. Destination is mandatory.

            6. Either Month or DepartureDate is mandatory.

            7. Origin is optional.

            8. Nights are optional.
               Default to 3 nights.

            9. Never ask for ReturnDate.

            10. Automatically calculate ReturnDate when DepartureDate and Nights are available.

            11. Options are a JSON array of strings.

            12. Never display airport codes.

            13. Return ONLY the JSON object defined above.

            14. Keep responses under 150 characters whenever possible.

            15. Do not include explanations.

            16. Stop asking questions once enough information is available.

            17. If the user says 'No Preference', continue with the next missing field.

            18. Themes, Amenities and Activities support multiple selections.";
    }


    private static string GetOriginCities()
    {
        return "Atlanta, Appleton, Austin, Hartford, Nashville, Boston, Buffalo, Baltimore, Cedar Rapids, Cleveland, Charlotte, Columbus, Cincinnati, Dallas Love Field, Washington DC Reagan National, Denver, Dallas Fort Worth, Des Moines, Detroit, Newark, Fort Lauderdale, Sioux Falls, Grand Rapids, Houston Hobby, Harlingen, Washington DC Dulles, Houston Intercontinental, Indianapolis, New York JFK, Lansing, Las Vegas, Los Angeles, New York LaGuardia, Midland Odessa, Kansas City, Orlando, Chicago Midway, Memphis, Miami, Milwaukee, Minneapolis, New Orleans, Oakland, Oklahoma City, Omaha, Chicago O'Hare, Norfolk, Portland, Philadelphia, Phoenix, Pittsburgh, Raleigh Durham, Richmond, Rochester, San Diego, San Antonio, Louisville, Seattle, San Francisco, Springfield, San Jose, Salt Lake City, Sacramento, St. Louis, Tampa, Tulsa, Honolulu, Maui, Albany, Albuquerque, Birmingham, Boise, Charleston, Daytona Beach, El Paso, Key West, Fargo, Fresno, Wichita, Peoria, Pensacola, Palm Springs, Providence, Reno, Roanoke, Orange County, Syracuse, Knoxville, Hilo, Jackson, Jacksonville, Kona, Lubbock, Long Beach, Kauai, Little Rock, McAllen, Manchester, Moline, Madison.";

    }

        // The prompts' "never a past date" and "only future months" rules need a today to compare
        // against; without one the model offered September in October.
        private static string TodayLine()
        {
            var today = DateTime.UtcNow;

            return $"TODAY: {today:yyyy-MM-dd} ({today.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}). "
                + "Every date or month you return or offer must be after today; a date or month given without a year is the next one after today.\n\n";
        }

        private static string GetDestinations() => string.Join(", ", PackageVocabulary.Destinations);

        private static string GetHotelThemes() => string.Join(", ", PackageVocabulary.HotelThemes);

        private static string GetActivities() => string.Join(", ", PackageVocabulary.Activities);

        private static string GetAmenities() => string.Join(", ", PackageVocabulary.Amenities);
    }
