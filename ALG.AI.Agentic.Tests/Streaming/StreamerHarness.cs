using MCPClient.API.Services.Streaming;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>Feeds text through a fresh <see cref="JsonAnswerStreamer"/> in the given chunks.</summary>
public static class StreamerHarness
{
    public static List<string> Run(IEnumerable<string> chunks)
    {
        var streamer = new JsonAnswerStreamer();
        var pieces = new List<string>();

        foreach (var chunk in chunks)
        {
            pieces.AddRange(streamer.Push(chunk));
        }

        var tail = streamer.Complete();

        if (tail.Length > 0)
        {
            pieces.Add(tail);
        }

        return pieces;
    }

    public static string Concat(IEnumerable<string> chunks) => string.Concat(Run(chunks));

    public static IEnumerable<string> SingleChars(string text) => text.Select(c => c.ToString());

    public static IEnumerable<string> RandomChunks(string text, int seed)
    {
        var random = new Random(seed);
        var position = 0;

        while (position < text.Length)
        {
            var length = Math.Min(random.Next(1, 8), text.Length - position);
            yield return text.Substring(position, length);
            position += length;
        }
    }
}
