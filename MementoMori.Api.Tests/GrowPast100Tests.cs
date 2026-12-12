using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Ortega.Share.Enums.CharacterRarityFlags;

namespace MementoMori.Api.Tests;

/// <summary>
/// The account on 2026-12-09: Level Link stuck at 100 because its base five were two N Monicas and R+ Illya, Iris and Rosalie,
/// all capped at 100. Only Cordie and Natasha (both in the link) and one Iris copy were SR+ (cap 120).
/// </summary>
public class GrowPast100Tests
{
    private const long Monica = 1, Illya = 2, Iris = 3, Rosalie = 23, Cordie = 27, Natasha = 41, Cherna = 33, Soteira = 34, Skuld = 32;

    private static UserCharacterDtoInfo C(string guid, long id, long level, CharacterRarityFlags rarity) =>
        new() {Guid = guid, CharacterId = id, Level = level, RarityFlags = rarity};

    private static List<UserCharacterDtoInfo> Stuck() => new()
    {
        C("monica1", Monica, 100, N), C("monica2", Monica, 100, N), C("illya", Illya, 100, RPlus), C("iris", Iris, 100, RPlus),
        C("rosalie", Rosalie, 100, RPlus), C("irisSR+", Iris, 1, SRPlus), C("cordie", Cordie, 1, SRPlus), C("natasha", Natasha, 1, SRPlus),
    };

    private static readonly HashSet<string> Linked = new() {"cordie", "natasha"};

    [Theory]
    [InlineData(N, 100)]
    [InlineData(RPlus, 100)]
    [InlineData(SR, 100)]
    [InlineData(SRPlus, 120)]
    [InlineData(SSR, 140)]
    public void LevelCap_ByRarity(CharacterRarityFlags rarity, long cap) => Assert.Equal(cap, LevelCaps.Of(rarity));

    [Fact]
    public void LevelUp_StopsWhenFewerThanFiveCanPassTheLinkLevel()
    {
        // The old step kept trying to level the R+ base characters past 100 and failed every hour with CharacterLevelInvalid
        var outside = Stuck().Where(c => !Linked.Contains(c.Guid));
        Assert.Equal(new[] {"irisSR+"}, AutoLevelUpHandler.LevelUpBase(outside, 100).Select(c => c.Guid));
    }

    [Fact]
    public void LevelUp_LevelsTheFiveThatCanPass()
    {
        var chars = Stuck().Concat(new[] {C("a", 90, 100, SRPlus), C("b", 91, 100, SRPlus), C("c", 92, 100, SRPlus), C("d", 93, 100, SRPlus)});
        var able = AutoLevelUpHandler.LevelUpBase(chars.Where(c => !Linked.Contains(c.Guid)), 100);
        Assert.Equal(new[] {"a", "b", "c", "d", "irisSR+"}, able.Select(c => c.Guid).OrderBy(g => g));
    }

    [Fact]
    public void Promote_OnlyOutsideTheLink_WhileFiveCannotBeReached()
    {
        // 3 SR+ in all: pulling Cordie or Natasha out of the link would gain nothing yet
        var plan = AutoPromoteBaseHandler.Plan(Stuck(), Linked, 100);
        var swap = Assert.Single(plan);
        Assert.Equal("irisSR+", swap.In.Guid);
        Assert.Equal("rosalie", swap.Out.Guid);
    }

    [Fact]
    public void Promote_PullsFromTheLink_WhenThatCompletesFive()
    {
        var chars = Stuck().Concat(new[] {C("cherna", Cherna, 1, SRPlus), C("soteira", Soteira, 1, SRPlus)}).ToList();
        var plan = AutoPromoteBaseHandler.Plan(chars, Linked, 100);
        Assert.Equal(5, plan.Count);
        // Characters outside the link go first, the base tie order determines which copies leave first
        Assert.Equal(new[] {"cherna", "irisSR+", "soteira"}, plan.Take(3).Select(s => s.In.Guid).OrderBy(g => g));
        Assert.Equal(new[] {"cordie", "natasha"}, plan.Skip(3).Select(s => s.In.Guid).OrderBy(g => g));
        Assert.Equal(new[] {"rosalie", "iris", "illya", "monica2", "monica1"}, plan.Select(s => s.Out.Guid));
    }

    [Fact]
    public void Promote_SkipsCharactersAlreadyStrongInTheBase()
    {
        // After the first swap the Iris SR+ is in the base at 100; the old R+ Iris was reset
        var chars = Stuck();
        chars.Single(c => c.Guid == "irisSR+").Level = 100;
        chars.Single(c => c.Guid == "monica1").Level = 1;
        chars.Add(C("iris2SR+", Iris, 1, SRPlus));
        var plan = AutoPromoteBaseHandler.Plan(chars, Linked, 100);
        Assert.DoesNotContain(plan, s => s.In.CharacterId == Iris);
    }

    [Fact]
    public void Promote_NothingWhenTheBaseCanPass()
    {
        var chars = Enumerable.Range(0, 6).Select(i => C($"s{i}", 100 + i, 110, SRPlus)).ToList();
        Assert.Empty(AutoPromoteBaseHandler.Plan(chars, new HashSet<string>(), 110));
    }

    [Fact]
    public void Stranded_CappedLevelsOutsideTheBase()
    {
        // Five SR+ at 101 took over the base by level-ups alone: the capped Monica at 100 is left out with its materials
        var chars = Enumerable.Range(0, 5).Select(i => C($"s{i}", 100 + i, 101, SRPlus)).ToList();
        chars.AddRange(new[] {C("monica", Monica, 100, N), C("teamSR", 28, 100, SR), C("spareSR+", 110, 50, SRPlus), C("fresh", 111, 1, N)});
        var stranded = AutoPromoteBaseHandler.Stranded(chars, 101);
        Assert.Equal(new[] {"monica", "teamSR"}, stranded.Select(c => c.Guid)); // the request guard checks team membership against fresh data
    }

    [Fact]
    public void Fragments_SixtyMakeAnSrCopy()
    {
        // 60 fragments of regular Merlyn (26, SR) sat unused on 2026-12-09; R fragments and short stacks wait
        var copies = AutoUnlockCharacterHandler.Unlockable(new[] {(26L, 60L, SR), (27L, 130L, SR), (40L, 59L, SR), (3L, 120L, R)});
        Assert.Equal(new[] {(26L, 1), (27L, 2)}, copies);
    }

    [Fact]
    public void SellN_OnlyUnusedUnlockedLevelOneN()
    {
        var chars = new List<UserCharacterDtoInfo>
        {
            C("m1", Monica, 1, N), C("m2", Monica, 100, N), C("m3", Monica, 1, N), C("deck", Monica, 1, N), C("r", Iris, 1, R),
        };
        chars.Single(c => c.Guid == "m3").IsLocked = true;
        var sell = SellNCharactersHandler.Sellable(chars, new HashSet<string> {"deck"});
        Assert.Equal(new[] {"m1"}, sell.Select(c => c.Guid));
    }

    [Fact]
    public void RankUp_PairScore_FinishesSrPairsFirst()
    {
        var chars = new List<UserCharacterDtoInfo>
        {
            C("chernaSR", Cherna, 1, SR), C("chernaR+", Cherna, 1, RPlus), C("chernaR+2", Cherna, 1, RPlus),
            C("illyaR+", Illya, 100, RPlus), C("illyaR+2", Illya, 1, RPlus),
            C("irisSR+", Iris, 1, SRPlus), C("irisR+", Iris, 1, RPlus),
            C("skuldSR", Skuld, 1, SR), C("skuldSR2", Skuld, 1, SR),
            C("loki", 4, 1, RPlus),
        };
        int Score(string g) => SmartRankUpHandler.PairScore(chars.Single(c => c.Guid == g), chars);
        Assert.Equal(3, Score("skuldSR")); // SR + SR → SR+ now
        Assert.Equal(2, Score("chernaR+")); // completes Cherna's pair of SRs
        Assert.Equal(1, Score("illyaR+")); // two R+ copies: can start a pair
        Assert.Equal(0, Score("irisR+")); // Iris already has an SR+
        Assert.Equal(0, Score("loki")); // a single copy goes nowhere
    }

    [Fact]
    public void RankUp_Spare_KeepsTheCopiesACharacterNeeds()
    {
        var chars = new List<UserCharacterDtoInfo>
        {
            C("c1", Cherna, 1, RPlus), C("c2", Cherna, 1, RPlus), C("c3", Cherna, 1, RPlus), C("c4", Cherna, 1, RPlus), C("cSR", Cherna, 1, SR),
            C("s1", Skuld, 1, RPlus), C("sSR", Skuld, 1, SR),
            C("i1", Iris, 1, RPlus), C("iSR+", Iris, 1, SRPlus),
        };
        var used = new HashSet<string>();
        Assert.Equal(3, SmartRankUpHandler.Spare(Cherna, RPlus, chars, used)); // keeps 1 for its second SR
        Assert.Equal(0, SmartRankUpHandler.Spare(Skuld, RPlus, chars, used)); // its only R+ is its second SR
        Assert.Equal(1, SmartRankUpHandler.Spare(Iris, RPlus, chars, used)); // already SR+: every R+ is spare
        used.Add("c1");
        Assert.Equal(2, SmartRankUpHandler.Spare(Cherna, RPlus, chars, used));
    }

    [Theory]
    [InlineData(RPlus, RPlus, RPlus, true)] // R+ → SR with two R+ of the same element
    [InlineData(SRPlus, SRPlus, RPlus, false)] // SR+ → SSR feeds two SR+: still needs RankUpWithFodder
    [InlineData(RPlus, RPlus, None, false)] // None = duplicates only
    public void RankUp_LowFodder(CharacterRarityFlags m1, CharacterRarityFlags m2, CharacterRarityFlags max, bool allowed)
    {
        var rule = new CharacterRankUpMaterialMB(1, null, "", ElementClassificationType.DefaultElement, RankUpType.ElementType, RPlus, m1, m2, SR);
        Assert.Equal(allowed, SmartRankUpHandler.LowFodder(rule, max));
    }

    [Fact]
    public void Arcana_ClaimsTheNextLevelOnceEveryCharacterHasTheRarity()
    {
        // Arcana 6 (Tropon, Olivia, Primavera, Natasha) Lv 1 needs SR: claimable on the account on 2026-12-09
        var cols = new[]
        {
            new CharacterCollectionMB(6, null, "", "", new long[] {36, 38, 39, 41}, 0, "2020-01-01 00:00:00", "2100-01-01 00:00:00"),
            new CharacterCollectionMB(58, null, "", "", new long[] {2, 12, 22, 32}, 0, "2020-01-01 00:00:00", "2100-01-01 00:00:00"),
            new CharacterCollectionMB(7, null, "", "", new long[] {36}, 120, "2020-01-01 00:00:00", "2100-01-01 00:00:00"),
        };
        CharacterCollectionLevelMB Level(int col, int lv, CharacterRarityFlags r) => new(col * 100 + lv, null, "", null, null, 0, r, col, lv, 0);
        var levels = new[] {Level(6, 1, SR), Level(6, 2, UR), Level(58, 1, SR), Level(7, 1, SR)};
        var best = new Dictionary<long, CharacterRarityFlags> {[36] = SR, [38] = SR, [39] = SR, [41] = SRPlus, [2] = RPlus, [12] = RPlus, [22] = RPlus, [32] = SR};
        Assert.Equal(new long[] {6}, AutoArcanaHandler.Claimable(cols, levels, new Dictionary<long, int>(), best, 100));
        // Level 2 needs UR
        Assert.Empty(AutoArcanaHandler.Claimable(cols.Take(1), levels, new Dictionary<long, int> {[6] = 1}, best, 100));
    }
}
