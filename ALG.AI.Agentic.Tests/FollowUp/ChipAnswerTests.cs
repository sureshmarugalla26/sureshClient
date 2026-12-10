using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Extractors;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// "Change theme (beachfront)" then a theme left "beachfront" in place: a tapped chip relied on the
/// model reading it back, and the merge never let a value be replaced by an empty one. A chip from a
/// known list now sets its field exactly; the merge no longer resurrects what was changed.
/// </summary>
public sealed class ChipAnswerTests
{
    private const string SessionId = StateManagerFactory.SessionId;

    private static List<FollowupOptions> Offered(params string[] options) =>
        options.Select(option => new FollowupOptions { Question = option }).ToList();

    // ---------------------------------------------------------------- which list the chips are

    [Theory]
    [InlineData("Adults Only|Family|Golf", PackageChipAnswer.ListKind.Themes)]
    [InlineData("Spa|Outdoor Pool|Beachfront", PackageChipAnswer.ListKind.Amenities)]
    [InlineData("Spa|Golf", PackageChipAnswer.ListKind.Themes)]                       // in both: themes come first
    [InlineData("Snorkeling/Scuba|Water Sports", PackageChipAnswer.ListKind.Activities)]
    [InlineData("Cancun|Aruba", PackageChipAnswer.ListKind.Destinations)]
    [InlineData("3 Nights|7 Nights", PackageChipAnswer.ListKind.Nights)]
    [InlineData("Under $1,000|Over $3,000", PackageChipAnswer.ListKind.Budget)]
    [InlineData("October 2026|November 2026", PackageChipAnswer.ListKind.Months)]
    [InlineData("Cancun|Golf", PackageChipAnswer.ListKind.None)]                       // mixed: no single field
    [InlineData("Escape to Cancun|Unwind in Aruba", PackageChipAnswer.ListKind.None)]  // call C's own phrasing: the model reads those
    [InlineData("Smarch 2026", PackageChipAnswer.ListKind.None)]
    public void KindOf_ShouldNameTheOneListAllChipsBelongTo(string options, PackageChipAnswer.ListKind expected)
    {
        Assert.Equal(expected, PackageChipAnswer.KindOf(options.Split('|')));
    }

    // ---------------------------------------------------------------- applying the tapped chip

    [Fact]
    public void Theme_ShouldReplaceTheOldOne()
    {
        var merged = new PackageExtractionResult { HotelThemes = "beachfront" };

        PackageChipAnswer.Apply("adults only", Offered(PackageVocabulary.HotelThemes.ToArray()), merged);

        Assert.Equal("Adults Only", merged.HotelThemes); // replaced, in the list's own spelling
    }

    [Fact]
    public void Destination_ShouldReplaceTheNameAndDropTheOldCode()
    {
        var merged = new PackageExtractionResult { DestinationName = "Turks and Caicos", DestinationCode = "PLS" };

        PackageChipAnswer.Apply("Cancun", Offered(PackageVocabulary.Destinations.ToArray()), merged);

        Assert.Equal("Cancun", merged.DestinationName);
        Assert.Null(merged.DestinationCode);
    }

    [Theory]
    // chip | min, max before | min, max after
    [InlineData("Under $1,000", "500", "2000", null, "1000")]
    [InlineData("$1,000 to $2,000", null, null, "1000", "2000")]
    [InlineData("Over $3,000", "500", "2000", "3000", null)]
    public void Budget_ShouldReplaceTheWholeRange(string chip, string? min, string? max, string? expectedMin, string? expectedMax)
    {
        var merged = new PackageExtractionResult { MinPrice = min, MaximumPrice = max };

        PackageChipAnswer.Apply(chip, Offered(PackageVocabulary.PriceBands.ToArray()), merged);

        Assert.Equal(expectedMin, merged.MinPrice);
        Assert.Equal(expectedMax, merged.MaximumPrice);
    }

    [Fact]
    public void Month_ShouldReplaceExactDates_AndKeepTheLength()
    {
        var merged = new PackageExtractionResult { DepartureDate = "2026-12-01", ReturnDate = "2026-12-08", Nights = "7" };

        PackageChipAnswer.Apply("November 2026", Offered("October 2026", "November 2026", "December 2026"), merged);

        Assert.Equal("November", merged.Month);
        Assert.Null(merged.DepartureDate);
        Assert.Null(merged.ReturnDate);
        Assert.Equal("7", merged.Nights);
    }

    [Fact]
    public void Nights_ShouldBeSetFromTheChip()
    {
        var merged = new PackageExtractionResult { Nights = "3" };

        PackageChipAnswer.Apply("6 Nights", Offered(PackageVocabulary.Nights.ToArray()), merged);

        Assert.Equal("6", merged.Nights);
    }

    [Theory]
    [InlineData("Adults Only", "")]                       // nothing was offered
    [InlineData("Wedding", "Adults Only|Family")]         // not one of the chips offered
    [InlineData("", "Adults Only|Family")]
    [InlineData(null, "Adults Only|Family")]
    [InlineData("Cancun", "Cancun|Golf")]                 // mixed chips: left to the model
    public void Apply_ShouldDoNothing_UnlessTheReplyIsAnOfferedChipFromOneList(string? reply, string offered)
    {
        var merged = new PackageExtractionResult { HotelThemes = "beachfront", DestinationName = "Turks and Caicos", DestinationCode = "PLS" };

        var kind = PackageChipAnswer.Apply(reply, offered.Length == 0 ? [] : Offered(offered.Split('|')), merged);

        Assert.Equal(PackageChipAnswer.ListKind.None, kind);
        Assert.Equal("beachfront", merged.HotelThemes);
        Assert.Equal("PLS", merged.DestinationCode);
    }

    // ---------------------------------------------------------------- the screenshot, whole turns

    [Fact]
    public async Task ChangeTheme_ThenPickOne_ShouldReplaceTheTheme_AndSearchIt()
    {
        // Arrange: Turks and Caicos, December, 7 nights, beachfront (mapped to "On the Beach", Spec 0015); then "Change theme"; then "Adults Only".
        // The model reads nothing from the chip turns (that was the failure).
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Turks and Caicos", DestinationCode = "PLS", Month = "December", Nights = "7", HotelThemes = "beachfront" }
                : new PackageExtractionResult()),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Turks and Caicos in December, 7 nights, beachfront");
        // One cached state object across turns: read each turn's options before the next.
        var askedOptions = (await Build(factory, "Change Preferences")).FollowupOptions.Select(o => o.Question).ToList();
        await Build(factory, "Change theme (On the Beach)");
        var picked = await Build(factory, "Adults Only");

        // Assert
        Assert.Contains("Change theme (On the Beach)", askedOptions);
        Assert.Equal("Adults Only", picked.PackageState!.HotelThemes);
        Assert.Equal("Adults Only", picked.PackageState.PackageParameters.HotelThemes);
        Assert.True(picked.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task ChangeDestination_ThenPickOne_ShouldNotKeepTheOldCode()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ switch
            {
                0 => new PackageExtractionResult { DestinationName = "Turks and Caicos", DestinationCode = "PLS", Month = "December" },
                _ => new PackageExtractionResult()
            }),
            StateManagerFactory.Latency());

        await Build(factory, "Turks and Caicos in December");
        await Build(factory, "Change Preferences");
        await Build(factory, "Change destination (Turks and Caicos)");
        var picked = await Build(factory, "Cancun");

        Assert.Equal("Cancun", picked.PackageState!.Destination);
        Assert.Null(picked.PackageState.DestinationCode); // PLS would search Turks and Caicos again
        Assert.Equal("December", picked.PackageState.Month);
    }

    [Fact]
    public async Task NewDestinationTypedByName_ShouldDropTheOldCode()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Turks and Caicos", DestinationCode = "PLS", Month = "December" }
                : new PackageExtractionResult { DestinationName = "Cancun" }),
            StateManagerFactory.Latency());

        await Build(factory, "Turks and Caicos in December");
        var moved = await Build(factory, "actually Cancun");

        Assert.Equal("Cancun", moved.PackageState!.Destination);
        Assert.Null(moved.PackageState.DestinationCode);
    }

    [Fact]
    public async Task SameDestinationRepeatedByName_ShouldKeepItsCode()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Turks and Caicos", DestinationCode = "PLS", Month = "December" }
                : new PackageExtractionResult { DestinationName = "turks and caicos" }),
            StateManagerFactory.Latency());

        await Build(factory, "Turks and Caicos in December");
        var same = await Build(factory, "Turks and Caicos please");

        Assert.Equal("PLS", same.PackageState!.DestinationCode);
    }

    [Fact]
    public async Task NewDestination_ShouldDropTheOldDestinationsHotel()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Cancun", HotelName = "Dreams Sands", Month = "December" }
                : new PackageExtractionResult { DestinationName = "Aruba" }),
            StateManagerFactory.Latency());

        await Build(factory, "Dreams Sands in Cancun in December");
        var moved = await Build(factory, "change destination to Aruba");

        Assert.Null(moved.PackageState!.HotelName);
        Assert.Null(moved.PackageState.PackageParameters.HotelName);
    }

    [Fact]
    public async Task NewDestination_WithAHotelSaidTogether_ShouldKeepThatHotel()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Cancun", HotelName = "Dreams Sands", Month = "December" }
                : new PackageExtractionResult { DestinationName = "Aruba", HotelName = "Riu Palace" }),
            StateManagerFactory.Latency());

        await Build(factory, "Dreams Sands in Cancun in December");
        var moved = await Build(factory, "Riu Palace in Aruba instead");

        Assert.Equal("Riu Palace", moved.PackageState!.HotelName);
    }

    [Fact]
    public async Task SameDestinationAgain_ShouldKeepTheHotel()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Cancun", HotelName = "Dreams Sands", Month = "December" }
                : new PackageExtractionResult { DestinationName = "cancun" }),
            StateManagerFactory.Latency());

        await Build(factory, "Dreams Sands in Cancun in December");
        var same = await Build(factory, "Cancun please");

        Assert.Equal("Dreams Sands", same.PackageState!.HotelName);
    }

    [Fact]
    public async Task FirstDestination_ShouldKeepTheHotelAlreadyNamed()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { HotelName = "Dreams Sands" }
                : new PackageExtractionResult { DestinationName = "Cancun" }),
            StateManagerFactory.Latency());

        await Build(factory, "Dreams Sands");
        var located = await Build(factory, "in Cancun");

        Assert.Equal("Dreams Sands", located.PackageState!.HotelName);
    }

    // ---------------------------------------------------------------- the model's malformed JSON

    [Fact]
    public void ExtractionJson_ShouldMendTheSlipSeenLive()
    {
        // From the live log: one mangled property name lost destination, dates, nights and theme.
        const string live = """
            {
            "originCode": null,
            "destinationName": "Aruba",
            "departureDate": "2026-12-01",
            $returnDate": "2026-12-04",
            "nights": "3",
            "hotelThemes": "adults only"
            }
            """;

        var read = ExtractionJson.Read<PackageExtractionResult>(live)!;

        Assert.Equal("Aruba", read.DestinationName);
        Assert.Equal("2026-12-01", read.DepartureDate);
        Assert.Equal("2026-12-04", read.ReturnDate);
        Assert.Equal("3", read.Nights);
        Assert.Equal("adults only", read.HotelThemes);
    }

    [Theory]
    [InlineData("```json\n{\"destinationName\": \"Aruba\"}\n```", "Aruba")] // fenced
    [InlineData("{\"destinationName\": \"Aruba\",}", "Aruba")]              // trailing comma
    [InlineData("{\"destinationName\": \"Aruba\"}", "Aruba")]               // already fine
    public void ExtractionJson_ShouldMendCommonSlips(string text, string destination)
    {
        Assert.Equal(destination, ExtractionJson.Read<PackageExtractionResult>(text)!.DestinationName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("not json at all")]
    [InlineData("{\"destinationName\": ")]
    public void ExtractionJson_ShouldGiveNull_WhenItCannotBeRead(string? text)
    {
        Assert.Null(ExtractionJson.Read<PackageExtractionResult>(text));
    }

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;
}
