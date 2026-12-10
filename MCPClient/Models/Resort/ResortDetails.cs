namespace MCPClient.API.Models.Resort;

/// <summary>
/// One resort, ready to render: the packed text of the resort content (rooms as
/// "roomType:…,description:…", HTML policies) unpacked into plain entries (spec 0006 §4.1). Empty
/// sections are empty lists or null, never missing.
/// </summary>
public sealed record ResortDetails
{
    public string HotelCode { get; init; } = string.Empty;
    public string? DestinationCode { get; init; }
    public string? Name { get; init; }
    public string? Address { get; init; }
    public string? Rating { get; init; }
    public ResortOverview Overview { get; init; } = new();
    public IReadOnlyList<ResortEntry> Rooms { get; init; } = [];
    public ResortDining Dining { get; init; } = new();
    public IReadOnlyList<string> Amenities { get; init; } = [];
    public IReadOnlyList<ResortEntry> Activities { get; init; } = [];
    public string? PetPolicy { get; init; }
    public ResortReviews? Reviews { get; init; }

    /// <summary>Questions this resort's own content can answer, for "Ask Shelly" in the panel.</summary>
    public IReadOnlyList<string> SuggestedQuestions { get; init; } = [];
}

public sealed record ResortOverview
{
    public string? About { get; init; }
    public IReadOnlyList<string> Themes { get; init; } = [];
    public string? CheckIn { get; init; }
    public string? CheckOut { get; init; }
    public IReadOnlyList<string> Nearby { get; init; } = [];
}

public sealed record ResortEntry(string Name, string? Description);

public sealed record ResortDining
{
    /// <summary>"Restaurants: 8", "Bars & Lounges: 5", …</summary>
    public IReadOnlyList<string> Summary { get; init; } = [];
    public IReadOnlyList<ResortDiningVenue> Venues { get; init; } = [];
}

public sealed record ResortDiningVenue(string Name, string? Description, string? Cuisine);

public sealed record ResortReviews
{
    public decimal AverageRating { get; init; }
    public int ReviewCount { get; init; }
    public int RecommendedPercent { get; init; }
    public IReadOnlyList<ResortReviewCategory> Categories { get; init; } = [];
    public IReadOnlyList<ResortReview> Recent { get; init; } = [];
}

public sealed record ResortReviewCategory(string Name, decimal Rating);

public sealed record ResortReview(string? Title, string? Comment, int Rating);

/// <summary>One photo of the resort, with what it shows ("Pool", "Room").</summary>
public sealed record ResortImage(string Url, string? Category);

/// <summary>A question about one resort and the answer drawn from its details only.</summary>
public sealed record ResortQuestion(string? Question, string? DestinationCode);

/// <param name="FollowUps">Questions that follow from this answer, offered as the next chips.</param>
/// <param name="Sources">The panel sections the answer came from: overview, rooms, dining, amenities, activities, reviews, policies.</param>
public sealed record ResortAnswer(string Answer, IReadOnlyList<string> FollowUps, IReadOnlyList<string> Sources)
{
    public ResortAnswer(string answer)
        : this(answer, [], [])
    {
    }
}
