namespace MCPClient.API.Services.Streaming;

/// <summary>
/// The step kinds and ids of the <c>step</c> event. The fixed steps use their kind as their id;
/// lookups are numbered <c>lookup-1</c>, <c>lookup-2</c>, … in order of first appearance.
/// </summary>
public static class ChatStepKinds
{
    public const string Understand = "understand";
    public const string TripDetails = "tripDetails";
    public const string Search = "search";
    public const string Lookup = "lookup";
    public const string Answer = "answer";

    public const string UnderstandId = Understand;
    public const string TripDetailsId = TripDetails;
    public const string SearchId = Search;
    public const string AnswerId = Answer;

    public const string Running = "running";
    public const string Done = "done";

    public static string LookupId(int number) => $"{Lookup}-{number}";
}
