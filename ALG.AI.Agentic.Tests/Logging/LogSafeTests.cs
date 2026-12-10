using MCPClient.API.Services;

namespace ALG.AI.Agentic.Tests.Logging;

/// <summary>CWE-117: a logged request value can never carry a line break or other control character.</summary>
public sealed class LogSafeTests
{
    [Theory]
    [InlineData("abc\r\nINFO forged entry", "abc__INFO forged entry")]
    [InlineData("a\nb", "a_b")]
    [InlineData("a\rb", "a_b")]
    [InlineData("tab\there", "tab_here")]
    [InlineData("nul\0end", "nul_end")]
    public void Clean_ShouldReplaceControlCharacters_WhenPresent(string value, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, LogSafe.Clean(value));
    }

    [Fact]
    public void Clean_ShouldReplaceUnicodeLineSeparators_WhenPresent()
    {
        // Arrange
        var value = "line" + (char)0x2028 + "sep" + (char)0x2029 + "para";

        // Act / Assert
        Assert.Equal("line_sep_para", LogSafe.Clean(value));
    }

    [Theory]
    [InlineData("3f2b8c1e-session")]
    [InlineData("JFK")]
    [InlineData("AUA-12345")]
    [InlineData("San Jose, CA")]
    [InlineData("")]
    [InlineData(null)]
    public void Clean_ShouldReturnValueUnchanged_WhenNothingUnsafe(string? value)
    {
        // Act / Assert
        Assert.Equal(value, LogSafe.Clean(value));
    }

    [Fact]
    public void Clean_ShouldHtmlEncodeMarkup_WhenPresent()
    {
        // Act / Assert: a log viewer can never render injected markup.
        Assert.Equal("&lt;script&gt;x&lt;/script&gt;", LogSafe.Clean("<script>x</script>"));
    }
}
