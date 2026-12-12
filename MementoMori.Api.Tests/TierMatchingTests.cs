using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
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

    [Theory]
    [InlineData("Stella, Shining Star of Holy Darkness", ElementType.Green, "Stella Shining Star of Holy Darkness")]
    [InlineData("Stella, Star", ElementType.Green, "Winter Stella")]
    [InlineData("Stella, Star", ElementType.Blue, "Stella")]
    [InlineData("Stella, Star", ElementType.Light, null)]
    public void Tier_UsesFullNameThenElementMatchedVariantThenElementMatchedShortName(string full, ElementType element, string? expected)
    {
        TierEntry[] entries =
        [
            new("Stella", "A", "healer", "azure", ""),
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
            (44, "Rusalka", "The Witch of Torrential Sorrow", ElementType.Light),
            (49, "Ophelia", "The Witch of Fallen Crystals", ElementType.Dark),
            (60, "Fia", null, ElementType.Green),
            (107, "Soltina", "Heartwarming Memories", ElementType.Red),
            (108, "Lunalynn", "Holy Night’s Fairy", ElementType.Green),
            (131, "Merlyn", "Sage of the Deep Forest", ElementType.Blue),
            (132, "Stella", "Shining Star of Holy Darkness", ElementType.Green),
            (158, "Tillie", "Wings of Wintry Grace", ElementType.Red)
        ];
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
