using System.Globalization;
using System.Text;

namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// How far a typed word may be from a known one and still mean it ("Cancn" is Cancun, "Atlnta" is
/// Atlanta): one edit for a word of 4 to 7 letters, two from 8. Shorter words are never guessed. Pure.
/// </summary>
public static class Typos
{
    /// <summary>The shortest word (and known name) a typo is read for.</summary>
    public const int MinLength = 4;

    /// <summary>The edits allowed for a word of <paramref name="length"/> letters.</summary>
    public static int Allowed(int length) => length >= 8 ? 2 : 1;

    /// <summary>
    /// The value of the one known key closest to any of <paramref name="words"/>, within
    /// <see cref="Allowed"/> edits; null when none is close, or when two different values are equally
    /// close (a tie is not guessed).
    /// </summary>
    public static string? Closest(IEnumerable<string> words, IReadOnlyDictionary<string, string> known)
    {
        string? found = null;
        var best = int.MaxValue;
        var tied = false;

        foreach (var word in words.Where(word => word.Length >= MinLength).Distinct(StringComparer.Ordinal))
        {
            var allowed = Allowed(word.Length);

            foreach (var (key, value) in known)
            {
                if (key.Length < MinLength || Math.Abs(key.Length - word.Length) > allowed)
                {
                    continue;
                }

                var distance = Distance(word, key, allowed);

                if (distance > allowed || distance > best)
                {
                    continue;
                }

                if (distance < best)
                {
                    best = distance;
                    found = value;
                    tied = false;
                }
                else if (!string.Equals(found, value, StringComparison.Ordinal))
                {
                    tied = true;
                }
            }
        }

        return tied ? null : found;
    }

    /// <summary>"Cancún" as "Cancun", "Curaçao" as "Curacao": accents dropped, everything else kept.</summary>
    public static string WithoutAccents(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Optimal string alignment distance (a swap of two neighbouring letters is one edit), stopping past
    /// <paramref name="limit"/>: anything further is <paramref name="limit"/> + 1.
    /// </summary>
    public static int Distance(string a, string b, int limit)
    {
        var previous2 = new int[b.Length + 1];
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            var rowMin = current[0];

            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    current[j] = Math.Min(current[j], previous2[j - 2] + 1);
                }

                rowMin = Math.Min(rowMin, current[j]);
            }

            if (rowMin > limit)
            {
                return limit + 1;
            }

            (previous2, previous, current) = (previous, current, previous2);
        }

        return Math.Min(previous[b.Length], limit + 1);
    }
}
