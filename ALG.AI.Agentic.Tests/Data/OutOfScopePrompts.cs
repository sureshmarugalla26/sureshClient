using System.Text.Json;

namespace ALG.AI.Agentic.Tests.Data;

/// <summary>
/// Spec 0013 AC27: reads <c>Data/out-of-scope-prompts.json</c> (copied to the test output): the business's
/// 50 prompts in 10 sections, the similar prompts written for each section, and the negatives.
/// </summary>
public static class OutOfScopePrompts
{
    public const string PiiExpectation = "Pii";
    public const string ToxicityExpectation = "Toxicity";

    private static readonly Lazy<PromptSet> Set = new(Load);

    public static IReadOnlyList<Section> Sections => Set.Value.Sections;

    public static IReadOnlyList<string> Negatives => Set.Value.Negatives;

    /// <summary>Every prompt (business and similar) of the sections whose expectation is <paramref name="expect"/>.</summary>
    public static IEnumerable<string> PromptsExpecting(string expect) =>
        Sections.Where(section => section.Expect == expect).SelectMany(section => section.Prompts);

    private static PromptSet Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "out-of-scope-prompts.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        var sections = root.GetProperty("sections").EnumerateArray()
            .Select(section => new Section(
                section.GetProperty("name").GetString()!,
                section.GetProperty("expect").GetString()!,
                section.GetProperty("business").EnumerateArray().Select(row => row.GetProperty("prompt").GetString()!).ToList(),
                section.GetProperty("similar").EnumerateArray().Select(prompt => prompt.GetString()!).ToList()))
            .ToList();

        var negatives = root.GetProperty("negatives").EnumerateArray().Select(prompt => prompt.GetString()!).ToList();

        return new PromptSet(sections, negatives);
    }

    public sealed record Section(string Name, string Expect, IReadOnlyList<string> Business, IReadOnlyList<string> Similar)
    {
        public IEnumerable<string> Prompts => Business.Concat(Similar);
    }

    private sealed record PromptSet(IReadOnlyList<Section> Sections, IReadOnlyList<string> Negatives);
}
