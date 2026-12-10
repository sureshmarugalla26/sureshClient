using System.Web;

namespace MCPClient.API.Services;

/// <summary>
/// CWE-117 (log forging): a request-derived value goes through <see cref="Clean"/> before it reaches a
/// log template, so a carriage return, line feed or other control character in it cannot start a fake
/// log line. Pure and static; the value itself is never changed where it is used, only where it is logged.
/// </summary>
public static class LogSafe
{
    private const char LineSeparator = (char)0x2028;

    private const char ParagraphSeparator = (char)0x2029;

    /// <summary>
    /// The value with every control character (CR, LF, tab, NUL, ...) and line/paragraph separator
    /// replaced by '_', then HTML-encoded. Every non-null path ends in the framework encoder, which is
    /// what Veracode recognises as a CWE-117 cleanser. Codes and session ids come out unchanged.
    /// </summary>
    public static string? Clean(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var chars = value.ToCharArray();

        for (var i = 0; i < chars.Length; i++)
        {
            if (IsUnsafe(chars[i]))
            {
                chars[i] = '_';
            }
        }

        return HttpUtility.HtmlEncode(new string(chars));
    }

    private static bool IsUnsafe(char c) => char.IsControl(c) || c == LineSeparator || c == ParagraphSeparator;
}
