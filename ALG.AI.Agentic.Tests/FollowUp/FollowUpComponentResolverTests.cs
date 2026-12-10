using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0005 AC10: one case per state-fallback row (askedField null), the global rule and a null
/// state. AC18: one case per field-first row, trim/case, a null state and an unknown field.
/// </summary>
public sealed class FollowUpComponentResolverTests
{
    private const string Question = "Pick one?";

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", "\t")]
    public void Resolve_ShouldReturnTds_WhenDestinationBlank(string? destinationCode, string? destination)
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = destinationCode, Destination = destination };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("Cancun", "Aruba"), null);

        // Assert
        AssertComponent(component, "TDS", "List", 1);
    }

    [Fact]
    public void Resolve_ShouldReturnNull_WhenTdsListHasNoOptions()
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options(), null);

        // Assert
        Assert.Null(component);
    }

    [Theory]
    [InlineData("CUN", null)]
    [InlineData(null, "Cancun")]
    public void Resolve_ShouldReturnTd_WhenDestinationSetAndDatesBlank(string? destinationCode, string? destination)
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = destinationCode, Destination = destination, Month = " " };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("December 2026"), null);

        // Assert
        AssertComponent(component, "TD", "TravelDate", 0);
    }

    [Fact]
    public void Resolve_ShouldReturnTd_WhenDatesBlankAndNoOptions()
    {
        // Arrange (E15)
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = "CUN" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, "When are you planning to travel?", Options(), null);

        // Assert
        AssertComponent(component, "TD", "TravelDate", 0);
    }

    [Theory]
    [InlineData("December", null)]
    [InlineData(null, "2026-12-14")]
    public void Resolve_ShouldReturnPd_WhenDestinationAndDateSetAndNightsBlank(string? month, string? departureDate)
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK", Destination = "Cancun", Month = month, DepartureDate = departureDate };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("4 Nights", "7 Nights"), null);

        // Assert
        AssertComponent(component, "PD", "List", 1);
    }

    [Fact]
    public void Resolve_ShouldReturnNull_WhenPdListHasNoOptions()
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK", Destination = "Cancun", Month = "December" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, "How many nights?", Options(), null);

        // Assert
        Assert.Null(component);
    }

    [Fact]
    public void Resolve_ShouldReturnNull_WhenNoneMissing()
    {
        // Arrange
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = "CUN", Month = "December", Nights = "7" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("Yes"), null);

        // Assert
        Assert.Null(component);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_ShouldReturnNull_WhenQuestionEmptyAndNoOptions(string? question)
    {
        // Arrange: the global rule, on a state that would otherwise give TD (which ignores options).
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = "CUN" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, question!, Options(), null);

        // Assert
        Assert.Null(component);
    }

    [Fact]
    public void Resolve_ShouldApplyTable_WhenQuestionEmptyButOptionsPresent()
    {
        // Arrange: the followups event fires on options alone, so the global rule lets it through.
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, string.Empty, Options("Cancun"), null);

        // Assert
        AssertComponent(component, "TDS", "List", 1);
    }

    [Fact]
    public void Resolve_ShouldReturnNull_WhenPackageStateNull()
    {
        // Act
        var component = FollowUpComponentResolver.Resolve(null, Question, Options("Cancun"), null);

        // Assert
        Assert.Null(component);
    }

    [Fact]
    public void Resolve_Field_Destination_ShouldReturnTds_WithOptions()
    {
        // Arrange (AC18): a state the fallback would turn into TD.
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = "CUN" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("Cancun", "Aruba"), "destination");

        // Assert
        AssertComponent(component, "TDS", "List", 1);
    }

    [Fact]
    public void Resolve_Field_Destination_ShouldReturnNull_WithoutOptions()
    {
        // Arrange (AC18)
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options(), "destination");

        // Assert
        Assert.Null(component);
    }

    [Fact]
    public void Resolve_Field_TravelDate_ShouldReturnTd_WithoutOptions()
    {
        // Arrange (AC18, E15): a state the fallback would turn into TDS.
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, "When are you planning to travel?", Options(), "travelDate");

        // Assert
        AssertComponent(component, "TD", "TravelDate", 0);
    }

    [Fact]
    public void Resolve_Field_Nights_ShouldReturnPd_WithOptions()
    {
        // Arrange (AC18): a state the fallback would turn into TD.
        var state = new PackageConversationState { OriginCode = "JFK", Destination = "Barbados" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("3 Nights", "7 Nights"), "nights");

        // Assert
        AssertComponent(component, "PD", "List", 1);
    }

    [Fact]
    public void Resolve_Field_Nights_ShouldReturnNull_WithoutOptions()
    {
        // Arrange (AC18)
        var state = new PackageConversationState { OriginCode = "JFK", Destination = "Barbados" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, "How many nights?", Options(), "nights");

        // Assert
        Assert.Null(component);
    }

    [Theory]
    [InlineData(" Nights ", "PD", "List", 1)]
    [InlineData("TRAVELDATE", "TD", "TravelDate", 0)]
    public void Resolve_Field_ShouldTrimAndIgnoreCase(string askedField, string suggestionCd, string componentType, int numberOfSelection)
    {
        // Arrange (AC18): a state the fallback would turn into TDS.
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("A", "B"), askedField);

        // Assert
        AssertComponent(component, suggestionCd, componentType, numberOfSelection);
    }

    [Theory]
    [InlineData("destination", "TDS", "List", 1)]
    [InlineData("travelDate", "TD", "TravelDate", 0)]
    [InlineData("nights", "PD", "List", 1)]
    public void Resolve_RecognisedFieldWithNullState_ShouldResolve(string askedField, string suggestionCd, string componentType, int numberOfSelection)
    {
        // Act (AC18): the state is not consulted for a recognised field.
        var component = FollowUpComponentResolver.Resolve(null, Question, Options("A", "B"), askedField);

        // Assert
        AssertComponent(component, suggestionCd, componentType, numberOfSelection);
    }

    [Fact]
    public void Resolve_FieldOther_ShouldReturnNull()
    {
        // Arrange (AC18): a state the fallback would turn into TDS.
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, Question, Options("Beach", "Spa", "Golf"), "other");

        // Assert
        Assert.Null(component);
    }

    [Fact]
    public void Resolve_Field_ShouldStillApplyGlobalRule()
    {
        // Arrange: travelDate ignores options, but an empty question with no options is no follow-up.
        var state = new PackageConversationState { OriginCode = "JFK" };

        // Act
        var component = FollowUpComponentResolver.Resolve(state, string.Empty, Options(), "travelDate");

        // Assert
        Assert.Null(component);
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("")]
    [InlineData("  ")]
    public void Resolve_UnknownField_ShouldUseStateFallback(string askedField)
    {
        // Arrange (AC18): the fallback gives TD for this state.
        var state = new PackageConversationState { OriginCode = "JFK", DestinationCode = "CUN" };

        // Act
        var withField = FollowUpComponentResolver.Resolve(state, Question, Options("December 2026"), askedField);
        var fallback = FollowUpComponentResolver.Resolve(state, Question, Options("December 2026"), null);

        // Assert
        AssertComponent(withField, "TD", "TravelDate", 0);
        AssertComponent(fallback, "TD", "TravelDate", 0);
    }

    [Fact]
    public void Resolve_UnknownFieldWithNullState_ShouldReturnNull()
    {
        // Act: the fallback still returns null for a null state.
        var component = FollowUpComponentResolver.Resolve(null, Question, Options("Cancun"), "bogus");

        // Assert
        Assert.Null(component);
    }

    private static List<FollowupOptions> Options(params string[] texts) =>
        texts.Select(t => new FollowupOptions { Question = t }).ToList();

    private static void AssertComponent(FollowUpComponent? component, string suggestionCd, string componentType, int numberOfSelection)
    {
        Assert.NotNull(component);
        Assert.Equal(suggestionCd, component.SuggestionCd);
        Assert.Equal(componentType, component.ComponentType);
        Assert.Equal(numberOfSelection, component.NumberOfSelection);
    }
}
