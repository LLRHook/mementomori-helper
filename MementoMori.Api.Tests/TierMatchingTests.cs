using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(49, "Ophelia", "B")]
    [InlineData(26, "Merlyn", "SS")]
    [InlineData(131, "Sage Merlyn", "B")]
    [InlineData(132, "Winter Stella", "B")]
    [InlineData(158, null, null)]
    [InlineData(60, "Fia", "SS")]
    public void Tier_BuiltinMatchesTheActualVariant(long id, string? name, string? tier)
    {
        LoadCharacterMasters();
        var entry = new TierListService(null!).GetBuiltinEntry(id);
        Assert.Equal(name, entry?.Name);
        Assert.Equal(tier, entry?.Tier);
    }

    [Fact]
    public void Tier_SeparatesStandardFortinaFromTwilightFortina()
    {
        LoadCharacterMasters();
        var tiers = new TierListService(null!);
        var standard = Assert.IsType<TierEntry>(tiers.GetBuiltinEntry(42));
        var twilight = Assert.IsType<TierEntry>(tiers.GetBuiltinEntry(151));
        Assert.Equal(("Fortina", "B"), (standard.Name, standard.Tier));
        Assert.Equal(("Twilight Fortina", "A"), (twilight.Name, twilight.Tier));
    }

    [Theory]
    [InlineData(999)] // Emerald Tillie must not collide with Mertillier.
    [InlineData(1001)] // A non-Qlipha witch title cannot inherit a base tier.
    [InlineData(1002)] // A strict title superset must not match an official variant.
    [InlineData(1000)] // A new emerald Merlyn must not inherit the base SS tier.
    public void Tier_LeavesUnlistedTitledCharactersUnranked(long id)
    {
        LoadCharacterMasters();
        Assert.Null(new TierListService(null!).GetBuiltinEntry(id));
    }

    [Theory]
    [InlineData(73, "Winter Amour", "A")]
    [InlineData(74, "Winter Tropon", "A")]
    [InlineData(95, "Summer Nina", "A")]
    [InlineData(96, "Summer Amleth", "S")]
    [InlineData(107, "Winter Soltina", "A")]
    [InlineData(108, "Winter Lunalynn", "A")]
    [InlineData(112, "Spring Shizu", "C")]
    [InlineData(117, "Uniform A.A.", "A")]
    [InlineData(132, "Winter Stella", "B")]
    [InlineData(134, "Traces Fia", "B")]
    [InlineData(149, "Summer Primavera", "C")]
    public void Tier_CommunityLabelsMatchOnlyTheirRegisteredOfficialName(long id, string name, string tier)
    {
        LoadCharacterMasters();
        var tiers = new TierListService(null!);
        var entry = Assert.IsType<TierEntry>(tiers.GetBuiltinEntry(id));
        Assert.Equal((name, tier), (entry.Name, entry.Tier));
        Assert.Null(tiers.GetBuiltinEntry(id + 2000)); // Same name and element, different title.
        Assert.Null(tiers.GetBuiltinEntry(id + 3000)); // Same official name, different element.
    }

    [Theory]
    [InlineData("Stella, Shining Star of Holy Darkness", ElementType.Green, "Stella Shining Star of Holy Darkness")]
    [InlineData("Stella, Winter Star", ElementType.Green, "Winter Stella")]
    [InlineData("Stella, The Witch of Stars", ElementType.Light, "Stella")]
    [InlineData("Stella, Star", ElementType.Dark, null)]
    public void Tier_UsesFullNameThenElementMatchedVariantThenElementMatchedShortName(string full, ElementType element, string? expected)
    {
        TierEntry[] entries =
        [
            new("Stella", "A", "healer", "radiance", ""),
            new("Winter Stella", "B", "support", "emerald", ""),
            new("Stella Shining Star of Holy Darkness", "B", "support", "emerald", "")
        ];
        Assert.Equal(expected, TierListService.MatchBuiltin(entries, "Stella", full, element)?.Name);
    }

    private static void LoadCharacterMasters()
    {
        // Character IDs, names, titles and elements from the 2026-12-12 master data.
        (long Id, string Name, string? Title, ElementType Element)[] characters =
        [
            (26, "Merlyn", null, ElementType.Green),
            (42, "Fortina", "The Witch of Sacred Swords", ElementType.Light),
            (44, "Rusalka", "The Witch of Torrential Sorrow", ElementType.Light),
            (49, "Ophelia", "The Witch of Fallen Crystals", ElementType.Dark),
            (60, "Fia", null, ElementType.Green),
            (131, "Merlyn", "Sage of the Deep Forest", ElementType.Blue),
            (151, "Fortina", "Twilight’s Promise", ElementType.Light),
            (158, "Tillie", "Wings of Wintry Grace", ElementType.Red),
            (999, "Tillie", "Gardener of the Dale", ElementType.Green),
            (1000, "Merlyn", "Guardian of the Dale", ElementType.Green),
            (1001, "Merlyn", "The Witch of Verdant Mist", ElementType.Green),
            (1002, "Fia", "A Trace of Days Gone By Forever", ElementType.Blue)
        ];
        (long Id, string Name, string? Title, ElementType Element)[] namedVariants =
        [
            (73, "Amour", "Holy Night’s Gift", ElementType.Yellow),
            (74, "Tropon", "Holy Night’s Prayer", ElementType.Blue),
            (95, "Nina", "Little Big Adventure", ElementType.Blue),
            (96, "Amleth", "A Midsummer Day’s Dream", ElementType.Yellow),
            (107, "Soltina", "Heartwarming Memories", ElementType.Red),
            (108, "Lunalynn", "Holy Night’s Fairy", ElementType.Green),
            (112, "Shizu", "Snow Flower’s Vow", ElementType.Red),
            (117, "A.A.", "Sky of Rust", ElementType.Light),
            (132, "Stella", "Shining Star of Holy Darkness", ElementType.Green),
            (134, "Fia", "A Trace of Days Gone By", ElementType.Blue),
            (149, "Primavera", "Songstress of the Lake", ElementType.Blue)
        ];
        characters = [.. characters, .. namedVariants,
            .. namedVariants.Select(c => (c.Id + 2000, c.Name, (string?) "A Future Adventure", c.Element)),
            .. namedVariants.Select(c => (c.Id + 3000, c.Name, c.Title, ElementType.Dark))];
        Masters.CharacterTable.Load(MessagePackSerializer.ConvertFromJson(System.Text.Json.JsonSerializer.Serialize(
            characters.Select(c => new {c.Id, NameKey = $"name-{c.Id}", Name2Key = c.Title == null ? null : $"title-{c.Id}", ElementType = c.Element}))));
        var text = new List<TextResourceEnUsMB>();
        foreach (var (id, name, title, _) in characters)
        {
            text.Add(new(id, null, "", $"name-{id}", name));
            if (title != null) text.Add(new(id + 1000, null, "", $"title-{id}", title));
        }

        Masters.TextResourceTable.SetLanguageType(LanguageType.enUS);
        Masters.TextResourceTable.Load(MessagePackSerializer.Serialize(text.ToArray()));
    }
}
