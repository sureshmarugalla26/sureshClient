using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Controllers;
using MCPClient.API.Models.Resort;
using MCPClient.API.Services;
using MCPClient.API.Services.Resort;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Resort;

/// <summary>
/// Spec 0006: the resort detail panel's endpoint. Content in the shape GetResortContent returns -
/// packed "roomType:…,description:…" text, HTML policies, structured reviews - comes back as plain
/// entries, cached per hotel.
/// </summary>
public sealed class ResortDetailsTests
{
    // The shape seen live for hotel 96822 (PUJ), shortened.
    private const string Content = """
        {
          "basicInfo": { "hotelCode": "96822", "destinationCode": "PUJ", "hotelName": "Catalonia Punta Cana", "resortName": "Catalonia Punta Cana - All Inclusive", "address": "Playa Bavaro, Punta Cana", "hotelRating": "4 Star" },
          "details": {
            "hotel transportation": "<p>Cabeza de Toro Beach-1 km / 0.6 mi,Bavaro Lagoon-1.8 km / 1.1 mi</p>",
            "hotel policies": "Check In:  - 3:00 PM,Check Out:  - 12:00 PM,Minimum Check-In Age:  - 18,General Policies:  - <span><p>Check-in Policy</p></span>"
          },
          "amenities": { "amenities": { "HotelAmenities": "Beach volleyball on site,Gift shops or newsstand", "wifi": "Free WiFi", "spa_services": "Full-service spa,Spa services on site", "dup": "Free WiFi" } },
          "dining": {
            "OnsiteDining": "restaurantName:Various Lounges/Bars, description-La Palapa - lobby bar, Cuisine: Coffee, Snack restaurantName:Various Restaurants, description-Gran Caribe: International buffet., Cuisine: Buffet, Italian",
            "diningcount": "Restaurants:8, Bars & Lounges:5"
          },
          "activities": { "onsiteRecreation": "activityname:Children's pool,description-There is 1 children's pool on site.,activityname:Golf location (onsite/nearby) *,description-Two courses nearby.", "offsiteRecreation": null },
          "rooms": { "HotelRoomTypes": "roomType:Junior Suite,description:2 Double Beds OR 1 King Bed &amp; garden views roomType:Premium Junior Suite,description:1 King Bed" },
          "themes": "Beach property,Golf property",
          "aboutHotel": "Distances are displayed to the nearest 0.1 mile. <br /> <p>Cabeza de Toro Beach - 1 km</p>",
          "petPolicy": [ { "polocyCatogory": "pets", "polocy": "Pets not allowed" } ],
          "reviews": {
            "total average rating": 3.58, "total review count": 36, "recommended ratio": 0.53,
            "service properties": [ { "service property name": "Bar", "service property rating out of 5": 3.88 }, { "service property name": "Cleanliness", "service property rating out of 5": 3.79 } ],
            "Hotel Reviews": [ { "review comment": "The venue and staff were fantastic.", "review title": "Incredible Vacation", "review rating": "5" } ]
          }
        }
        """;

    private static ResortDetails Mapped() => ResortDetailsMapper.Map(JsonDocument.Parse(Content).RootElement, "96822");

    // ---------------------------------------------------------------- mapping (AC1, AC3)

    [Fact]
    public void Map_ShouldUnpackEverySection()
    {
        var details = Mapped();

        Assert.Equal("96822", details.HotelCode);
        Assert.Equal("PUJ", details.DestinationCode);
        Assert.Equal("Catalonia Punta Cana - All Inclusive", details.Name);
        Assert.Equal("4 Star", details.Rating);

        Assert.Equal("3:00 PM", details.Overview.CheckIn);
        Assert.Equal("12:00 PM", details.Overview.CheckOut);
        Assert.Equal(["Beach property", "Golf property"], details.Overview.Themes);
        Assert.Equal(["Cabeza de Toro Beach-1 km / 0.6 mi", "Bavaro Lagoon-1.8 km / 1.1 mi"], details.Overview.Nearby);
        Assert.Equal("Distances are displayed to the nearest 0.1 mile. Cabeza de Toro Beach - 1 km", details.Overview.About);

        Assert.Equal(["Junior Suite", "Premium Junior Suite"], details.Rooms.Select(r => r.Name));
        Assert.Equal("2 Double Beds OR 1 King Bed & garden views", details.Rooms[0].Description);

        Assert.Equal(["Restaurants: 8", "Bars & Lounges: 5"], details.Dining.Summary);
        Assert.Equal(["Various Lounges/Bars", "Various Restaurants"], details.Dining.Venues.Select(v => v.Name));
        Assert.Equal("La Palapa - lobby bar", details.Dining.Venues[0].Description);
        Assert.Equal("Coffee, Snack", details.Dining.Venues[0].Cuisine);
        Assert.Equal("Buffet, Italian", details.Dining.Venues[1].Cuisine);

        Assert.Equal(["Beach volleyball on site", "Gift shops or newsstand", "Free WiFi", "Full-service spa", "Spa services on site"], details.Amenities);

        Assert.Equal(["Children's pool", "Golf location (onsite/nearby)"], details.Activities.Select(a => a.Name));
        Assert.Equal("Two courses nearby.", details.Activities[1].Description);

        Assert.Equal("Pets not allowed", details.PetPolicy);

        var reviews = details.Reviews!;
        Assert.Equal(3.6m, reviews.AverageRating);
        Assert.Equal(36, reviews.ReviewCount);
        Assert.Equal(53, reviews.RecommendedPercent);
        Assert.Equal([new ResortReviewCategory("Bar", 3.9m), new ResortReviewCategory("Cleanliness", 3.8m)], reviews.Categories);
        Assert.Equal(new ResortReview("Incredible Vacation", "The venue and staff were fantastic.", 5), Assert.Single(reviews.Recent));
    }

    [Fact]
    public void Map_ShouldGiveEmptySections_NotMissingOnes()
    {
        var details = ResortDetailsMapper.Map(JsonDocument.Parse("{}").RootElement, "X1");

        Assert.Equal("X1", details.HotelCode);
        Assert.Empty(details.Rooms);
        Assert.Empty(details.Activities);
        Assert.Empty(details.Amenities);
        Assert.Empty(details.Dining.Venues);
        Assert.Empty(details.Overview.Themes);
        Assert.Null(details.Reviews);
        Assert.Null(details.PetPolicy);
    }

    [Theory]
    [InlineData("<p>One &amp; two</p>", "One & two")]
    [InlineData("  a \n\n b  ", "a b")]
    [InlineData("<br />", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Clean_ShouldStripHtmlAndSpace(string? text, string? expected)
    {
        Assert.Equal(expected, ResortDetailsMapper.Clean(text));
    }

    [Fact]
    public void Entries_ShouldSurviveAMissingDescription()
    {
        var entries = ResortDetailsMapper.Entries("roomType:Suite roomType:Villa,description:Ocean front", "roomType:");

        Assert.Equal([new ResortEntry("Suite", null), new ResortEntry("Villa", "Ocean front")], entries);
        Assert.Empty(ResortDetailsMapper.Entries("no markers here", "roomType:"));
        Assert.Empty(ResortDetailsMapper.Entries(null, "roomType:"));
    }

    // ---------------------------------------------------------------- reading the tool result

    [Fact]
    public void ContentOf_ShouldReadEachShapeTheToolCallReturns()
    {
        const string response = """{"response":"ok","content":{"basicInfo":{"hotelCode":"96822"}}}""";

        Assert.NotNull(ResortDetailsService.ContentOf(new TextContent(response)));
        Assert.NotNull(ResortDetailsService.ContentOf(response));
        Assert.NotNull(ResortDetailsService.ContentOf(JsonSerializer.SerializeToElement(new { Text = response })));
        Assert.NotNull(ResortDetailsService.ContentOf(JsonDocument.Parse(response).RootElement));

        Assert.Null(ResortDetailsService.ContentOf(null));
        Assert.Null(ResortDetailsService.ContentOf(""));
        Assert.Null(ResortDetailsService.ContentOf("not json"));
        Assert.Null(ResortDetailsService.ContentOf("{}"));               // a resort without content
        Assert.Null(ResortDetailsService.ContentOf("{\"content\":[]}"));  // the MCP "no result" shape
    }

    // ---------------------------------------------------------------- service and endpoint (AC1, AC2, AC4)

    [Fact]
    public async Task Endpoint_ShouldReturnTheDetails_AndCacheThem()
    {
        var (controller, tools) = Create("{\"response\":\"ok\",\"content\":" + Content + "}");

        var first = await controller.GetResort("96822", "PUJ", CancellationToken.None);
        var second = await controller.GetResort("96822", "puj", CancellationToken.None);

        Assert.Equal(200, first.Status);
        var details = Assert.IsType<ResortDetails>(first.Data);
        Assert.Equal("Catalonia Punta Cana - All Inclusive", details.Name);
        Assert.Equal(2, details.Rooms.Count);
        Assert.Equal(200, second.Status);
        Assert.Equal(1, tools.ToolInvocations); // the second came from the cache
    }

    [Fact]
    public async Task Endpoint_ShouldSayNotFound_InTheBody()
    {
        var (controller, _) = Create("{}");

        var result = await controller.GetResort("NOPE", "PUJ", CancellationToken.None);

        Assert.Equal(404, result.Status);
        Assert.Equal("Resort details not found.", result.ErrorMessage);
        Assert.Null(result.Data);
    }

    [Fact]
    public async Task Endpoint_ShouldRejectABlankHotelCode()
    {
        var (controller, tools) = Create("{}");

        var result = await controller.GetResort("  ", null, CancellationToken.None);

        Assert.Equal(400, result.Status);
        Assert.Equal(0, tools.ToolInvocations);
    }

    [Fact]
    public async Task Endpoint_ShouldSayFailed_WhenTheToolIsMissing()
    {
        var tools = new FakeMcpToolSource(FakeMcpToolSource.PackagesTool); // no resort tool
        var controller = Controller(tools);

        var result = await controller.GetResort("96822", "PUJ", CancellationToken.None);

        Assert.Equal(500, result.Status);
        Assert.Equal("Resort details could not be loaded.", result.ErrorMessage);
    }

    // ---------------------------------------------------------------- suggested questions

    [Fact]
    public void SuggestedQuestions_ShouldOnlyAskWhatTheDetailsCanAnswer()
    {
        var details = Mapped();

        Assert.Equal(
            ["Is it good for kids?", "What restaurants are there?", "Tell me about the spa.", "Which room should I choose?"],
            details.SuggestedQuestions);

        var bare = ResortDetailsMapper.Map(JsonDocument.Parse("{}").RootElement, "X1");
        Assert.Empty(bare.SuggestedQuestions);
    }

    // ---------------------------------------------------------------- chips under a resort answer in the chat

    [Fact]
    public void FollowUpsFor_ShouldOfferMoreAboutTheResort_WithoutTheQuestionJustAsked()
    {
        var content = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Content);

        var followUps = ResortQuestions.FollowUpsFor(content, "About Catalonia Punta Cana - All Inclusive: Tell me about the spa.")!.Value;

        Assert.Equal("Ask more about Catalonia Punta Cana - All Inclusive", followUps.Question);
        Assert.Equal(["Is it good for kids?", "What restaurants are there?", "Which room should I choose?"], followUps.Options);
    }

    [Fact]
    public void FollowUpsFor_ShouldReadTheOrchestratorsFlattenedContent()
    {
        // ExtractResortContentData lifts each section's properties to the top (seen live).
        var flattened = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in JsonDocument.Parse(Content).RootElement.EnumerateObject())
        {
            if (section.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in section.Value.EnumerateObject())
                {
                    flattened[property.Name] = property.Value.Clone();
                }
            }
            else
            {
                flattened[section.Name] = section.Value.Clone();
            }
        }

        var followUps = ResortQuestions.FollowUpsFor(flattened, "About Catalonia Punta Cana - All Inclusive: Tell me about the spa.")!.Value;

        Assert.Equal("Ask more about Catalonia Punta Cana - All Inclusive", followUps.Question);
        Assert.Equal(["Is it good for kids?", "What restaurants are there?", "Which room should I choose?"], followUps.Options);
    }

    [Fact]
    public void FollowUpsFor_ShouldOfferNothing_WithoutContent()
    {
        Assert.Null(ResortQuestions.FollowUpsFor(null, "spa?"));
        Assert.Null(ResortQuestions.FollowUpsFor(new Dictionary<string, JsonElement>(), "spa?"));
    }

    [Fact]
    public void FollowUpsFor_ShouldTopUpThinContent_AndNameTheResortFromTheQuestion()
    {
        // Seen live: a spa question fetched only the amenities, so there was no name and one suggestion.
        var thin = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"amenities":{"spa_services":"Full-service spa"}}""");

        var followUps = ResortQuestions.FollowUpsFor(thin, "About Catalonia Punta Cana - All Inclusive: Tell me about the spa.")!.Value;

        Assert.Equal("Ask more about Catalonia Punta Cana - All Inclusive", followUps.Question);
        Assert.Equal(["What restaurants are there?", "Which room should I choose?", "What do guests say?"], followUps.Options);
    }

    // ---------------------------------------------------------------- photos

    [Fact]
    public void ImagesOf_ShouldReadTheToolsPhotos_DroppingBadOnes()
    {
        const string response = """
            {"assistantReply":"These images…","hotelImages":[
              {"imageurl":"https://img.example.com/a.jpg","category":"Primary image"},
              {"imageurl":"https://img.example.com/a.jpg","category":"Duplicate"},
              {"imageurl":"http://img.example.com/insecure.jpg","category":"Pool"},
              {"imageurl":"not a url","category":"Room"},
              {"imageurl":"https://img.example.com/b.jpg","category":" "}
            ]}
            """;

        var images = ResortDetailsService.ImagesOf(new TextContent(response));

        Assert.Equal([new ResortImage("https://img.example.com/a.jpg", "Primary image"), new ResortImage("https://img.example.com/b.jpg", null)], images);
        Assert.Empty(ResortDetailsService.ImagesOf(null));
        Assert.Empty(ResortDetailsService.ImagesOf("{}"));
        Assert.Empty(ResortDetailsService.ImagesOf("nope"));
    }

    [Fact]
    public async Task Images_ShouldNeedADestination()
    {
        var (controller, tools) = Create("{}");

        var result = await controller.GetImages("96822", null, CancellationToken.None);

        Assert.Equal(400, result.Status);
        Assert.Equal(0, tools.ToolInvocations);
    }

    // ---------------------------------------------------------------- Ask Shelly about this resort

    [Fact]
    public async Task Ask_ShouldAnswerFromThisResortsFactsOnly()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = "{\"response\":\"ok\",\"content\":" + Content + "}";
        var chat = new RecordingChatClient("Yes - there is a kids' pool and a mini-club for ages 4 to 12.");
        var controller = Controller(tools, chat);

        var result = await controller.Ask("96822", new ResortQuestion("  Is it good for kids?  ", "PUJ"), CancellationToken.None);

        Assert.Equal(200, result.Status);
        Assert.Equal("Yes - there is a kids' pool and a mini-club for ages 4 to 12.", Assert.IsType<ResortAnswer>(result.Data).Answer);

        var (system, user) = chat.Last!.Value;
        Assert.Equal("Is it good for kids?", user);
        Assert.Contains("Answer only from RESORT FACTS", system);
        Assert.Contains("Catalonia Punta Cana - All Inclusive", system);  // this resort's facts are in the prompt
        Assert.Contains("Children's pool", system);
        Assert.Contains("TODAY: 2026-10-14", system);
    }

    [Fact]
    public async Task Ask_ShouldReturnFollowUpsAndSources_FromTheModelsJson()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = "{\"response\":\"ok\",\"content\":" + Content + "}";
        var chat = new RecordingChatClient("""
            {"answer":"Yes - a kids club for ages 4 to 12 and a children's pool.",
             "followUps":["What ages is the kids club for?","Is there a family room?"],
             "sources":["activities","rooms"]}
            """);

        var result = await Controller(tools, chat).Ask("96822", new ResortQuestion("Is it good for kids?", "PUJ"), CancellationToken.None);

        var answer = Assert.IsType<ResortAnswer>(result.Data);
        Assert.Equal("Yes - a kids club for ages 4 to 12 and a children's pool.", answer.Answer);
        Assert.Equal(["What ages is the kids club for?", "Is there a family room?"], answer.FollowUps);
        Assert.Equal(["activities", "rooms"], answer.Sources);
        Assert.Equal(ChatResponseFormat.Json, chat.LastOptions?.ResponseFormat);
        Assert.Contains("followUps", chat.Last!.Value.System);
    }

    [Fact]
    public void ParseAnswer_ShouldCleanTheFollowUpsAndSources()
    {
        var answer = ResortQuestions.ParseAnswer("""
            {"answer":"  Yes.  ",
             "followUps":["Is it good for kids?","What ages?","what ages?","Tell me more","  Is there a spa?  ",
                          "A very long question that goes on and on far past the limit of what a chip can hold?", "Room sizes?"],
             "sources":["Dining","weather","dining","reviews"]}
            """, "Is it good for kids?")!;

        Assert.Equal("Yes.", answer.Answer);
        // The question just asked, a duplicate, a non-question and an over-long one are dropped; at most 3.
        Assert.Equal(["What ages?", "Is there a spa?", "Room sizes?"], answer.FollowUps);
        Assert.Equal(["dining", "reviews"], answer.Sources);
    }

    [Theory]
    [InlineData("Yes, there is a swim-up bar.", "Yes, there is a swim-up bar.")] // plain text: an answer without chips
    [InlineData("{\"answer\": \"\"}", null)]                                       // JSON with no answer
    [InlineData("{\"answer\": ", null)]                                              // broken JSON
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void ParseAnswer_ShouldHandleWhatTheModelGetsWrong(string? reply, string? expected)
    {
        var answer = ResortQuestions.ParseAnswer(reply, "q?");

        Assert.Equal(expected, answer?.Answer);
        if (answer is not null)
        {
            Assert.Empty(answer.FollowUps);
            Assert.Empty(answer.Sources);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Ask_ShouldNeedAQuestion(string? question)
    {
        var chat = new RecordingChatClient("unused");
        var controller = Controller(FakeMcpToolSource.WithShellyTools(), chat);

        var result = await controller.Ask("96822", new ResortQuestion(question, "PUJ"), CancellationToken.None);

        Assert.Equal(400, result.Status);
        Assert.Null(chat.Last);
    }

    [Fact]
    public void Normalise_ShouldCapALongQuestion()
    {
        Assert.Equal(ResortQuestions.MaxQuestionLength, ResortQuestions.Normalise(new string('a', 1000))!.Length);
    }

    [Fact]
    public async Task Ask_ShouldSayNotFound_ForAResortWithoutDetails()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = "{}";
        var chat = new RecordingChatClient("unused");

        var result = await Controller(tools, chat).Ask("NOPE", new ResortQuestion("Is there a spa?", "PUJ"), CancellationToken.None);

        Assert.Equal(404, result.Status);
        Assert.Null(chat.Last); // no model call without facts
    }

    [Fact]
    public async Task Ask_ShouldFallBack_WhenTheModelSaysNothing()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = "{\"response\":\"ok\",\"content\":" + Content + "}";

        var result = await Controller(tools, new RecordingChatClient("  ")).Ask("96822", new ResortQuestion("Spa?", "PUJ"), CancellationToken.None);

        Assert.Equal(ResortQuestionService.NoAnswer, Assert.IsType<ResortAnswer>(result.Data).Answer);
    }

    /// <summary>A chat client that answers with fixed text and records the last system and user messages.</summary>
    public sealed class RecordingChatClient(string reply) : IChatClient
    {
        public (string System, string User)? Last { get; private set; }

        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            var list = messages.ToList();
            Last = (list.First(m => m.Role == ChatRole.System).Text, list.Last(m => m.Role == ChatRole.User).Text);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private static (ResortController Controller, FakeMcpToolSource Tools) Create(string resortJson)
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = resortJson;

        return (Controller(tools), tools);
    }

    private static ResortController Controller(FakeMcpToolSource tools, RecordingChatClient? chat = null)
    {
        var registry = new McpToolRegistry(
            tools,
            Options.Create(StateManagerFactory.Latency()),
            TimeProvider.System,
            NullLogger<McpToolRegistry>.Instance);
        var service = new ResortDetailsService(registry, new MemoryCache(new MemoryCacheOptions()), NullLogger<ResortDetailsService>.Instance);

        var questions = new ResortQuestionService(service, chat ?? new RecordingChatClient("ok"), FixedClock.Instance);

        return new ResortController(service, questions, NullLogger<ResortController>.Instance);
    }
}
