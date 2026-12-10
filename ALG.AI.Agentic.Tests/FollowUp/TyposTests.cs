using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>A typed word a typo or two off a known one means it; a short word or a tie is never guessed.</summary>
public sealed class TyposTests
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["cancun"] = "Cancun",
        ["diving"] = "Diving",
        ["dining"] = "Dining",
        ["puntacana"] = "Punta Cana"
    };

    [Theory]
    [InlineData("cancun", "cancun", 0)]
    [InlineData("cancn", "cancun", 1)]       // missing letter
    [InlineData("cnacun", "cancun", 1)]      // swapped neighbours are one edit
    [InlineData("cancunn", "cancun", 1)]     // extra letter
    [InlineData("kancun", "cancun", 1)]      // wrong letter
    [InlineData("puntakanna", "puntacana", 2)]
    public void Distance_ShouldCountEdits_WhenWithinTheLimit(string typed, string known, int expected)
    {
        // Act / Assert
        Assert.Equal(expected, Typos.Distance(typed, known, 2));
    }

    [Fact]
    public void Distance_ShouldStopAtLimitPlusOne_WhenFurther()
    {
        // Act / Assert
        Assert.Equal(2, Typos.Distance("paris", "cancun", 1));
    }

    [Theory]
    [InlineData("cancn", "Cancun")]
    [InlineData("puntakana", "Punta Cana")]
    [InlineData("dinning", "Dining")]        // closer to Dining (1) than Diving (2)
    public void Closest_ShouldReturnTheOneCloseValue_WhenThereIsOne(string typed, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, Typos.Closest([typed], Known));
    }

    [Theory]
    [InlineData("dixing")]                   // one edit from both Diving and Dining: not guessed
    [InlineData("paris")]                    // nothing close
    [InlineData("cun")]                      // too short to guess
    public void Closest_ShouldReturnNull_WhenTiedFarOrShort(string typed)
    {
        // Act / Assert
        Assert.Null(Typos.Closest([typed], Known));
    }

    [Theory]
    [InlineData("Cancún", "Cancun")]
    [InlineData("Curaçao", "Curacao")]
    [InlineData("Bávaro", "Bavaro")]
    public void WithoutAccents_ShouldKeepTheLetters_WhenAccented(string typed, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, Typos.WithoutAccents(typed));
    }
}
