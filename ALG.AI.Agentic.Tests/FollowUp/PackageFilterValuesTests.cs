using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0015: only <see cref="PackageVocabulary"/> entries are used for themes, amenities and activities.</summary>
public sealed class PackageFilterValuesTests
{
    // ================================================================
    // AC7
    // ================================================================

    [Theory]
    [InlineData(PackageFilterValues.Field.Themes, "beachfront, adults-only", "On the Beach, Adults Only")]
    [InlineData(PackageFilterValues.Field.Activities, "snorkeling, Children Activites, minature golf", "Snorkeling/Scuba, Children's Activities, Miniature Golf")]
    [InlineData(PackageFilterValues.Field.Amenities, "swimming pool, kids club, gym, Pet's Allowed", "Pool, Children's Programs, Exercise Gym, Pets Allowed")]
    [InlineData(PackageFilterValues.Field.Themes, "Spa, spa", "Spa")]
    [InlineData(PackageFilterValues.Field.Amenities, "pools", "Pool")]
    [InlineData(PackageFilterValues.Field.Themes, "all inclusive, scuba, casino", "All-Inclusive, Diving, Gaming")]
    [InlineData(PackageFilterValues.Field.Themes, "Family, Romance", "Family, Romance")]
    public void ToList_ShouldMapToListEntries(PackageFilterValues.Field field, string typed, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, PackageFilterValues.ToList(typed, field));
    }

    [Theory]
    [InlineData(PackageFilterValues.Field.Amenities, "swiming pool", "Pool")]
    [InlineData(PackageFilterValues.Field.Amenities, "outdor pool, room servise", "Outdoor Pool, Room Service")]
    [InlineData(PackageFilterValues.Field.Themes, "all inclusve, adluts only", "All-Inclusive, Adults Only")]
    [InlineData(PackageFilterValues.Field.Themes, "Snorkling, nightlfe", "Snorkeling, Nightlife")]
    [InlineData(PackageFilterValues.Field.Activities, "horseback ridng, hikking", "Horseback Riding, Hiking")]
    public void ToList_ShouldMapToListEntries_WhenTypedWithATypo(PackageFilterValues.Field field, string typed, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, PackageFilterValues.ToList(typed, field));
    }

    [Fact]
    public void ToList_ShouldDropAWord_WhenEquallyCloseToTwoEntries()
    {
        // Act: one edit from both Diving and Dining.
        var list = PackageFilterValues.ToList("dixing", PackageFilterValues.Field.Themes, out var dropped);

        // Assert
        Assert.Null(list);
        Assert.Equal(1, dropped);
    }

    // Spec 0015 rev 6 (AC21): the ways a model words "adults only".
    [Theory]
    [InlineData("adult only")]
    [InlineData("adult-only")]
    [InlineData("Adults only resort")]
    [InlineData("adults only hotels")]
    [InlineData("no kids")]
    [InlineData("kid free")]
    [InlineData("child free")]
    public void ToList_ShouldMapAdultsOnlyVariants(string typed)
    {
        // Act / Assert
        Assert.Equal("Adults Only", PackageFilterValues.ToList(typed, PackageFilterValues.Field.Themes));
    }

    [Theory]
    [InlineData(PackageFilterValues.Field.Themes, "adults")]
    [InlineData(PackageFilterValues.Field.Themes, "waterslide")]
    [InlineData(PackageFilterValues.Field.Themes, "honeymoon, romantic, kids")]
    [InlineData(PackageFilterValues.Field.Amenities, "water activities")]
    [InlineData(PackageFilterValues.Field.Activities, "")]
    [InlineData(PackageFilterValues.Field.Activities, null)]
    public void ToList_ShouldReturnNull_WhenNothingMatches(PackageFilterValues.Field field, string? typed)
    {
        // Act / Assert
        Assert.Null(PackageFilterValues.ToList(typed, field));
    }

    [Fact]
    public void ToList_ShouldCountDrops_WhenSomePartsDoNotMatch()
    {
        // Act
        var list = PackageFilterValues.ToList("beachfront, waterslide, slide", PackageFilterValues.Field.Themes, out var dropped);

        // Assert: a repeat of a kept entry is not a drop.
        Assert.Equal("On the Beach", list);
        Assert.Equal(2, dropped);
    }

    [Fact]
    public void SynonymTargets_ShouldBeEntriesOfTheirVocabularyList()
    {
        // Arrange
        var lists = new Dictionary<PackageFilterValues.Field, IReadOnlyList<string>>
        {
            [PackageFilterValues.Field.Themes] = PackageVocabulary.HotelThemes,
            [PackageFilterValues.Field.Amenities] = PackageVocabulary.Amenities,
            [PackageFilterValues.Field.Activities] = PackageVocabulary.Activities
        };

        // Act / Assert: a synonym can only ever produce a list entry, exactly as spelled there.
        Assert.Equal(lists.Keys.Order(), PackageFilterValues.SynonymTargets.Keys.Order());

        foreach (var (field, targets) in PackageFilterValues.SynonymTargets)
        {
            Assert.NotEmpty(targets);

            foreach (var target in targets)
            {
                Assert.Contains(target, lists[field]);
            }
        }
    }
}
