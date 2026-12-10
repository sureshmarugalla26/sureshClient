namespace MCPClient.API.Services.Diagnostics;

/// <summary>The step names and mark keys of the "Shelly turn timing" line (spec 0003 §4.3).</summary>
public static class TurnSteps
{
    public const string Intent = "intent";
    public const string PackageExtract = "packageExtract";
    public const string PackageFollowUp = "packageFollowUp";
    public const string ResortExtract = "resortExtract";
    public const string MenuExtract = "menuExtract";
    public const string ToolCatalog = "toolCatalog";
    public const string PackageSearch = "packageSearch";
    public const string AnswerModel = "answerModel";
    public const string DeferredWait = "deferredWait";
    public const string PartyRead = "partyRead";
    public const string Advise = "advise";
    public const string DestinationAdvise = "destinationAdvise";

    public const string SpeculationMark = "speculation";
    public const string FollowUpMark = "followUp";
    public const string CatalogMark = "catalog";

    public const string Hit = "hit";
    public const string Miss = "miss";
    public const string Off = "off";
    public const string Generated = "generated";
    public const string Skipped = "skipped";
    public const string DestinationAdvisor = "destinationAdvisor";
}
