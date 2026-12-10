using System.Globalization;
using System.Text;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Turns model output, chunk by chunk, into the reply text the guest should see while it is written.
/// Mirrors <see cref="LlmAnswerParser"/>: a leading code fence is skipped, a JSON object yields only
/// its first top-level string <c>answer</c>, and plain text is passed through without trailing
/// whitespace (and, when fenced, without the closing fence). Use one instance per assistant message.
/// </summary>
public sealed class JsonAnswerStreamer
{
    private const string Fence = "```";
    private const char ReplacementChar = '\uFFFD';

    private enum Mode
    {
        Start,
        FenceHeader,
        AfterFence,
        Plain,
        Json,
        Done
    }

    private enum JsonPhase
    {
        ExpectKey,
        InKey,
        ExpectColon,
        ExpectValue,
        SkipValue,
        AfterValue,
        InAnswer
    }

    private Mode _mode = Mode.Start;
    private bool _fenced;

    // Start: possible opening fence. Plain: text not yet emitted.
    private readonly StringBuilder _pending = new();

    private JsonPhase _phase = JsonPhase.ExpectKey;
    private readonly StringBuilder _key = new();
    private bool _isAnswerKey;

    // String decoding (keys and the answer value).
    private bool _escape;
    private readonly StringBuilder _hex = new();
    private bool _inUnicodeEscape;

    // Skipping a non-answer value.
    private int _nesting;
    private bool _skipInString;
    private bool _skipEscape;

    // A high surrogate decoded in the answer, waiting for its pair.
    private char? _heldHighSurrogate;

    public IEnumerable<string> Push(string chunk)
    {
        if (string.IsNullOrEmpty(chunk) || _mode == Mode.Done)
        {
            return Array.Empty<string>();
        }

        var output = new StringBuilder();

        foreach (var c in chunk)
        {
            ProcessChar(c, output);
        }

        if (_mode == Mode.Plain)
        {
            EmitSafePlainText(output);
        }

        return output.Length == 0 ? Array.Empty<string>() : new[] { output.ToString() };
    }

    public string Complete()
    {
        var result = string.Empty;

        switch (_mode)
        {
            case Mode.Start:
                // An unresolved partial fence ("`", "``") is ordinary text.
                result = _pending.ToString().TrimEnd();
                break;

            case Mode.Plain:
                var text = _pending.ToString();

                if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
                {
                    // A high surrogate that is literally the last character is dropped; done carries
                    // the parser's text. One followed by anything else becomes U+FFFD below.
                    text = text[..^1];
                }

                if (_fenced)
                {
                    var lastFence = text.LastIndexOf(Fence, StringComparison.Ordinal);

                    if (lastFence >= 0)
                    {
                        text = text[..lastFence];
                    }
                }

                result = ReplaceUnpairedSurrogates(text.TrimEnd());
                break;
        }

        _pending.Clear();
        _heldHighSurrogate = null;
        _mode = Mode.Done;

        return result;
    }

    private void ProcessChar(char c, StringBuilder output)
    {
        switch (_mode)
        {
            case Mode.Start:
                ProcessStart(c);
                break;

            case Mode.FenceHeader:
                if (c == '\n')
                {
                    _mode = Mode.AfterFence;
                }

                break;

            case Mode.AfterFence:
                if (char.IsWhiteSpace(c))
                {
                    break;
                }

                if (c == '{')
                {
                    _mode = Mode.Json;
                }
                else
                {
                    _mode = Mode.Plain;
                    _pending.Append(c);
                }

                break;

            case Mode.Plain:
                _pending.Append(c);
                break;

            case Mode.Json:
                ProcessJson(c, output);
                break;
        }
    }

    private void ProcessStart(char c)
    {
        if (_pending.Length == 0)
        {
            if (char.IsWhiteSpace(c))
            {
                return;
            }

            if (c == '{')
            {
                _mode = Mode.Json;
                return;
            }

            if (c != '`')
            {
                _mode = Mode.Plain;
                _pending.Append(c);
                return;
            }
        }

        _pending.Append(c);

        var candidate = _pending.ToString();

        if (candidate == Fence)
        {
            _pending.Clear();
            _fenced = true;
            _mode = Mode.FenceHeader;
        }
        else if (!Fence.StartsWith(candidate, StringComparison.Ordinal))
        {
            // Not a fence after all: what we held is plain text.
            _mode = Mode.Plain;
        }
    }

    private void EmitSafePlainText(StringBuilder output)
    {
        var text = _pending.ToString();
        var end = text.Length;

        if (_fenced)
        {
            var lastFence = text.LastIndexOf(Fence, StringComparison.Ordinal);

            if (lastFence >= 0)
            {
                end = lastFence;
            }
            else if (text.EndsWith("``", StringComparison.Ordinal))
            {
                end -= 2;
            }
            else if (text.EndsWith('`'))
            {
                end -= 1;
            }
        }

        end = TrimEndIndex(text, end);

        if (end > 0 && char.IsHighSurrogate(text[end - 1]))
        {
            // Hold the surrogate until its pair arrives, and the whitespace before it with it.
            end = TrimEndIndex(text, end - 1);
        }

        if (end <= 0)
        {
            return;
        }

        output.Append(ReplaceUnpairedSurrogates(text[..end]));
        _pending.Remove(0, end);
    }

    /// <summary>
    /// Replaces every unpaired surrogate with U+FFFD. Callers never pass a trailing high surrogate
    /// that could still be paired: it is held back in <c>_pending</c> until the next character.
    /// </summary>
    private static string ReplaceUnpairedSurrogates(string text)
    {
        StringBuilder? result = null;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                result?.Append(c).Append(text[i + 1]);
                i++;
                continue;
            }

            if (char.IsSurrogate(c))
            {
                result ??= new StringBuilder(text, 0, i, text.Length);
                result.Append(ReplacementChar);
                continue;
            }

            result?.Append(c);
        }

        return result?.ToString() ?? text;
    }

    private static int TrimEndIndex(string text, int end)
    {
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return end;
    }

    private void ProcessJson(char c, StringBuilder output)
    {
        switch (_phase)
        {
            case JsonPhase.ExpectKey:
                if (c == '"')
                {
                    _key.Clear();
                    _phase = JsonPhase.InKey;
                }
                else if (c == '}')
                {
                    _mode = Mode.Done;
                }

                break;

            case JsonPhase.InKey:
                if (DecodeStringChar(c, out var keyChar))
                {
                    _isAnswerKey = _key.ToString() == "answer";
                    _phase = JsonPhase.ExpectColon;
                }
                else if (keyChar.HasValue)
                {
                    _key.Append(keyChar.Value);
                }

                break;

            case JsonPhase.ExpectColon:
                if (c == ':')
                {
                    _phase = JsonPhase.ExpectValue;
                }

                break;

            case JsonPhase.ExpectValue:
                if (char.IsWhiteSpace(c))
                {
                    break;
                }

                if (_isAnswerKey)
                {
                    if (c == '"')
                    {
                        _phase = JsonPhase.InAnswer;
                    }
                    else
                    {
                        // The first "answer" is not a string: nothing is streamed.
                        _mode = Mode.Done;
                    }

                    break;
                }

                _phase = JsonPhase.SkipValue;
                _nesting = 0;
                _skipInString = false;
                _skipEscape = false;
                SkipValueChar(c);
                break;

            case JsonPhase.SkipValue:
                SkipValueChar(c);
                break;

            case JsonPhase.AfterValue:
                if (c == ',')
                {
                    _phase = JsonPhase.ExpectKey;
                }
                else if (c == '}')
                {
                    _mode = Mode.Done;
                }

                break;

            case JsonPhase.InAnswer:
                if (DecodeStringChar(c, out var answerChar))
                {
                    // Only the first "answer" is streamed; the rest of the object is ignored.
                    // A high surrogate still held at the closing quote has no pair: U+FFFD.
                    if (_heldHighSurrogate.HasValue)
                    {
                        output.Append(ReplacementChar);
                        _heldHighSurrogate = null;
                    }
                    _mode = Mode.Done;
                }
                else if (answerChar.HasValue)
                {
                    AppendAnswerChar(answerChar.Value, output);
                }

                break;
        }
    }

    private void SkipValueChar(char c)
    {
        if (_skipInString)
        {
            if (_skipEscape)
            {
                _skipEscape = false;
            }
            else if (c == '\\')
            {
                _skipEscape = true;
            }
            else if (c == '"')
            {
                _skipInString = false;

                if (_nesting == 0)
                {
                    _phase = JsonPhase.AfterValue;
                }
            }

            return;
        }

        switch (c)
        {
            case '"':
                _skipInString = true;
                break;

            case '{':
            case '[':
                _nesting++;
                break;

            case '}':
            case ']':
                if (_nesting == 0)
                {
                    // The top-level object closed straight after a scalar value.
                    _mode = Mode.Done;
                    return;
                }

                _nesting--;

                if (_nesting == 0)
                {
                    _phase = JsonPhase.AfterValue;
                }

                break;

            case ',':
                if (_nesting == 0)
                {
                    _phase = JsonPhase.ExpectKey;
                }

                break;
        }
    }

    /// <summary>
    /// Decodes one character of a JSON string body. Returns true at the closing quote; otherwise
    /// <paramref name="decoded"/> holds the decoded character, or null while an escape is incomplete.
    /// </summary>
    private bool DecodeStringChar(char c, out char? decoded)
    {
        decoded = null;

        if (_inUnicodeEscape)
        {
            _hex.Append(c);

            if (_hex.Length == 4)
            {
                _inUnicodeEscape = false;

                if (int.TryParse(_hex.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                {
                    decoded = (char)code;
                }

                _hex.Clear();
            }

            return false;
        }

        if (_escape)
        {
            _escape = false;

            switch (c)
            {
                case 'u':
                    _inUnicodeEscape = true;
                    _hex.Clear();
                    return false;
                case 'b':
                    decoded = '\b';
                    break;
                case 'f':
                    decoded = '\f';
                    break;
                case 'n':
                    decoded = '\n';
                    break;
                case 'r':
                    decoded = '\r';
                    break;
                case 't':
                    decoded = '\t';
                    break;
                default:
                    // \" \\ \/ (and anything invalid) decode to the character itself.
                    decoded = c;
                    break;
            }

            return false;
        }

        if (c == '\\')
        {
            _escape = true;
            return false;
        }

        if (c == '"')
        {
            return true;
        }

        decoded = c;
        return false;
    }

    private void AppendAnswerChar(char c, StringBuilder output)
    {
        if (_heldHighSurrogate.HasValue)
        {
            var high = _heldHighSurrogate.Value;
            _heldHighSurrogate = null;

            if (char.IsLowSurrogate(c))
            {
                output.Append(high).Append(c);
                return;
            }

            // A high surrogate with no pair is never emitted as-is.
            output.Append(ReplacementChar);
        }

        if (char.IsHighSurrogate(c))
        {
            _heldHighSurrogate = c;
            return;
        }

        if (char.IsLowSurrogate(c))
        {
            // A low surrogate with no preceding high surrogate.
            output.Append(ReplacementChar);
            return;
        }

        output.Append(c);
    }
}
