using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Ortega.Share.Enums.CharacterRarityFlags;

namespace MementoMori.Api.Tests;

public class SsrPathTests
{
    private const long Cordie = 27, Zara = 22, Rosalie = 23, Libra = 24, Fia = 60, Nina = 28, Merlyn = 26, Iris = 3, Natasha = 41, OtherLight = 46;

    private static readonly CharacterRankUpMaterialMB[] Rules =
    {
        new(101, null, "", ElementClassificationType.DefaultElement, RankUpType.SameName, R, R, R, RPlus),
        new(102, null, "", ElementClassificationType.DefaultElement, RankUpType.ElementType, RPlus, RPlus, RPlus, SR),
        new(103, null, "", ElementClassificationType.DefaultElement, RankUpType.SameName, SR, SR, None, SRPlus),
        new(104, null, "", ElementClassificationType.DefaultElement, RankUpType.ElementType, SRPlus, SRPlus, SRPlus, SSR),
        new(105, null, "", ElementClassificationType.DefaultElement, RankUpType.SameName, SSR, SRPlus, None, SSRPlus),
        new(202, null, "", ElementClassificationType.SpecialElement, RankUpType.SameName, SRPlus, SRPlus, None, SSR)
    };

    private static UserCharacterDtoInfo Copy(string guid, long id, CharacterRarityFlags rarity = SRPlus, long level = 1, bool locked = false)
        => new() { Guid = guid, CharacterId = id, RarityFlags = rarity, Level = level, IsLocked = locked };

    private static ElementType Element(long id) => id switch { Natasha or OtherLight => ElementType.Light, Iris => ElementType.Blue, _ => ElementType.Green };
    private static int Tier(long id) => id switch { Cordie or Fia => 5, Natasha or Nina => 4, Merlyn => 3, Zara or Rosalie or Iris => 1, _ => 0 };
    private static RankUpProtection Protect(string[] targets, params string[] other)
        => new(targets.ToHashSet(), targets.Concat(other).ToHashSet());
    private static SsrFodder Fodder(IReadOnlyList<UserCharacterDtoInfo> chars, RankUpProtection protection, bool withFodder = true)
        => new(chars, protection, Element, Tier, id => id switch { 501 => SR, 502 => SSR, 503 => None, _ => R }, withFodder);
    private static SmartRankUpHandler.Merge? Plan(IReadOnlyList<UserCharacterDtoInfo> chars, RankUpProtection protection,
        bool withFodder = true, bool canFinishChain = true)
        => SmartRankUpHandler.Plan(chars, Rules, Fodder(chars, protection, withFodder), protection, Element, Tier, RPlus, withFodder, canFinishChain);

    [Fact]
    public void AllDecksLinkAndRarityBreakBaseLevelTiesAreProtected()
    {
        var main = Copy("main", Cordie);
        var wanted = Copy("wanted", Fia);
        var sideDeck = Copy("side", Zara);
        var linked = Copy("linked", Rosalie);
        var highCap = Copy("high-cap", Libra, SSR, 100);
        var tied = Enumerable.Range(1, 5).Select(i => Copy($"t{i}", 100 + i, SR, 100)).ToList();
        var data = new UserSyncData
        {
            UserCharacterDtoInfos = tied.Concat(new[] {main, wanted, sideDeck, linked, highCap}).ToList(),
            UserDeckDtoInfos = new() { new() { DeckUseContentType = DeckUseContentType.GreenTower, UserCharacterGuid1 = sideDeck.Guid } },
            UserLevelLinkMemberDtoInfos = new() { new() { UserCharacterGuid = linked.Guid } }
        };

        var protection = RankUpProtection.Create(data, new[] {main, wanted});

        Assert.True(protection.Materials.IsSupersetOf(new[] { main.Guid, wanted.Guid, sideDeck.Guid, linked.Guid, highCap.Guid }));
        Assert.DoesNotContain("t5", protection.Materials);
        Assert.DoesNotContain(sideDeck.Guid, protection.Targets);
    }

    [Fact]
    public void RankUpProtectsAlternativeBaseCopiesWhenLevel120IsTied()
    {
        var chars = Enumerable.Range(1, 6).Select(i => Copy($"t{i}", 100 + i, SRPlus, 120)).ToList();
        var data = new UserSyncData { UserCharacterDtoInfos = chars };

        var protection = RankUpProtection.Create(data, Array.Empty<UserCharacterDtoInfo>());

        Assert.DoesNotContain("t6", protection.Targets);
        Assert.Contains("t6", protection.Materials);
    }

    [Fact]
    public void BalanceCountsSharedMaterialOnceAndRejectsProtectedAndHighCards()
    {
        var chars = new[] { Copy("cordie", Cordie), Copy("fia", Fia), Copy("zara", Zara), Copy("libra-deck", Libra),
            Copy("libra-link", Libra), Copy("libra-locked", Libra, locked: true), Copy("libra-ssr", Libra, SSR),
            Copy("rosalie", Rosalie, SR), Copy("merlyn", Merlyn), Copy("nina", Nina), Copy("iris", Iris) };
        var fodder = Fodder(chars, Protect(new[] {"cordie", "fia"}, "libra-deck", "libra-link"));

        Assert.All(fodder.Demands.Values, demand => Assert.Equal(new[] {"zara"}, demand.Available));
        Assert.Equal("SR+ fodder by element: Blue 1/0, Red 0/0, Green 1/4, Yellow 0/0, Light 0/0, Dark 0/0", fodder.Summary());
        Assert.False(fodder.CanUseOther(chars[0], chars[6]));
    }

    [Fact]
    public void FillFiltersTheActualCopyAndReleasesStockWhenDemandIsGone()
    {
        var target = Copy("cordie", Cordie, level: 120);
        var fodderCopy = Copy("reserve", Zara);
        var lowerCopy = Copy("lower", Zara, SR);
        var wanted = Copy("wanted", Fia);
        var alreadyLinked = Copy("linked-id", Rosalie);
        var otherSoul = Copy("blue", Iris);
        var chars = new[] {target, fodderCopy, lowerCopy, wanted, alreadyLinked, otherSoul};
        var protection = Protect(new[] {"cordie", "wanted"});
        var baseFive = new HashSet<string> {"cordie"};
        var linkedIds = new HashSet<long> {Rosalie};

        List<UserCharacterDtoInfo> Candidates() => AutoFillLevelLinkHandler.LinkCandidates(chars, baseFive, linkedIds,
            new HashSet<long> {Fia}, new HashSet<string>(), Fodder(chars, protection).Reserved, new Dictionary<string, int>(), 120);

        Assert.Equal(new[] {"wanted", "blue"}, Candidates().Select(c => c.Guid));
        target.RarityFlags = SSR;
        wanted.RarityFlags = SSR;
        Assert.Equal(new[] {"wanted", "reserve", "blue"}, Candidates().Select(c => c.Guid));
    }

    [Fact]
    public void FillCanSeatAnUnreservedStrongerCopyOfACharacterWithReservedFodder()
    {
        var chars = new[] { Copy("cordie", Cordie, level: 120), Copy("reserved", Zara),
            Copy("stronger", Zara, SSR), Copy("weaker", Zara, SR) };
        var protection = Protect(new[] {"cordie"});

        var candidate = Assert.Single(AutoFillLevelLinkHandler.LinkCandidates(chars, new HashSet<string> {"cordie"},
            new HashSet<long>(), new HashSet<long>(), new HashSet<string>(), Fodder(chars, protection).Reserved,
            new Dictionary<string, int>(), 120));

        Assert.Equal("stronger", candidate.Guid);
    }

    [Fact]
    public void FodderReservationUsesDistinctCopiesAndLeavesSurplusAvailable()
    {
        var chars = new[] { Copy("cordie", Cordie, level: 120), Copy("libra", Libra, level: 120), Copy("unranked1", 601),
            Copy("unranked2", 602), Copy("unranked3", 603), Copy("zara", Zara), Copy("rosalie", Rosalie), Copy("unranked4", 604) };
        var protection = Protect(new[] {"cordie", "libra"});
        var fodder = Fodder(chars, protection);

        Assert.Equal(4, fodder.Reserved.Count);
        Assert.Equal(2, chars.Count(c => fodder.IsReservedFor(c.Guid, "libra")));
        Assert.Equal(2, chars.Count(c => fodder.IsReservedFor(c.Guid, "cordie")));
        Assert.False(fodder.IsReservedFor("zara", "libra"));
        Assert.Empty(Fodder(chars, protection, withFodder: false).Reserved);
    }

    [Theory]
    [InlineData(501)]
    [InlineData(502)]
    [InlineData(503)]
    public void UnrankedBaseSrHigherOrUnknownCopiesCannotBeFodder(long characterId)
    {
        var target = Copy("cordie", Cordie);
        var donor = Copy("unrated", characterId);
        var low = Copy("zara", Zara);
        var chars = new[] {target, donor, low};
        var protection = Protect(new[] {"cordie"});
        var fodder = Fodder(chars, protection);

        Assert.DoesNotContain(donor.Guid, fodder.Demands[target.Guid].Available);
        Assert.False(fodder.CanUseOther(target, donor));
        Assert.Null(Plan(chars, protection));
    }

    [Fact]
    public void ProtectedBaseGetsItsSsrBeforeUnrelatedMergesAndUsesDistinctDonors()
    {
        var chars = new[] { Copy("libra", Libra), Copy("zara", Zara), Copy("r1", Zara, R), Copy("r2", Zara, R),
            Copy("r3", Zara, R), Copy("cordie", Cordie, level: 120), Copy("deck", Rosalie), Copy("nina", Nina) };
        var protection = Protect(new[] {"cordie"}, "deck");

        var merge = Assert.IsType<SmartRankUpHandler.Merge>(Plan(chars, protection));

        Assert.Equal("cordie", merge.Target.Guid);
        Assert.Equal(SSR, merge.Rule.RankUpResultRarityFlags);
        Assert.Equal(new[] {"libra", "zara"}, new[] {merge.First.Guid, merge.Second?.Guid}.OrderBy(x => x));
        Assert.NotEqual("cordie", Plan(chars, protection, withFodder: false)?.Target.Guid);
    }

    [Fact]
    public void OneSharedDonorCannotBeSpentUpgradingAnUnprotectedSsr()
    {
        var chars = new[] { Copy("cordie", Cordie), Copy("spare", Zara), Copy("other-ssr", Zara, SSR) };
        var protection = Protect(new[] {"cordie"});

        Assert.Null(Plan(chars, protection));
        Assert.Equal("other-ssr", Plan(chars, Protect(Array.Empty<string>()))?.Target.Guid);
    }

    [Fact]
    public void LowerTierTargetCannotTakeHigherTierFodder()
    {
        var chars = new[] { Copy("libra", Libra), Copy("zara", Zara), Copy("rosalie", Rosalie) };

        Assert.Null(Plan(chars, Protect(new[] {"libra"})));
    }

    [Fact]
    public void HigherRarityDeckAndLockedCopiesAreNeverCrossCharacterFodder()
    {
        var target = Copy("cordie", Cordie);
        var chars = new[] { target, Copy("zara", Zara), Copy("rosalie", Rosalie, locked: true),
            Copy("deck", Libra), Copy("ssr", Libra, SSR), Copy("nina", Nina) };

        Assert.Null(Plan(chars, Protect(new[] {"cordie"}, "deck")));
    }

    [Fact]
    public void LightUpgradeUsesOnlyAFreeSameNameSrPlusAndKeepsStrongerCopy()
    {
        var target = Copy("natasha", Natasha, level: 120);
        var donor = Copy("natasha-spare", Natasha);
        var protection = Protect(new[] {"natasha"});

        var merge = Assert.IsType<SmartRankUpHandler.Merge>(Plan(new[] {donor, target}, protection, withFodder: false));
        Assert.Same(target, merge.Target);
        Assert.Same(donor, merge.First);
        Assert.Null(merge.Second);
        Assert.Null(Plan(new[] {donor, target}, Protect(new[] {"natasha"}, donor.Guid)));
        Assert.Null(Plan(new[] {Copy("different", OtherLight), target}, protection));
        donor.Level = 121;
        Assert.Null(Plan(new[] {donor, target}, protection));
    }

    [Fact]
    public void SameNameSrsForSsCharactersStillMergeWhenTheDonorIsFree()
    {
        var target = Copy("fia", Fia, SR, 100);
        var donor = Copy("duplicate", Fia, SR);
        var chars = new[] {donor, target};

        Assert.Same(target, Plan(chars, Protect(new[] {"fia"}))?.Target);
        Assert.Null(Plan(chars, Protect(new[] {"fia"}, donor.Guid)));
    }

    [Fact]
    public void TargetedChainCompletesReplansAndConsumesTheFinishedSrPlusOnlyForItsDemand()
    {
        var cordie = Copy("cordie", Cordie, level: 120);
        var rosalie = Copy("rosalie-plus", Rosalie, RPlus);
        var chars = new List<UserCharacterDtoInfo> { cordie, Copy("rosalie-sr", Rosalie, SR),
            rosalie, Copy("libra1", Libra, RPlus), Copy("libra2", Libra, RPlus), Copy("zara", Zara) };
        var protection = Protect(new[] {"cordie"});

        var start = Assert.IsType<SmartRankUpHandler.Merge>(Plan(chars, protection));
        Assert.Same(cordie, start.ChainFor);
        Assert.Same(rosalie, start.Target);
        Assert.Equal(new[] {"libra1", "libra2"}, new[] {start.First.Guid, start.Second?.Guid});

        chars.Remove(start.First);
        chars.Remove(start.Second!);
        rosalie.RarityFlags = SR;
        var finish = Assert.IsType<SmartRankUpHandler.Merge>(Plan(chars, protection));
        Assert.Equal(SRPlus, finish.Rule.RankUpResultRarityFlags);
        Assert.Null(finish.ChainFor);

        chars.Remove(finish.First);
        finish.Target.RarityFlags = SRPlus;
        Assert.Contains(finish.Target.Guid, Fodder(chars, protection).Reserved);
        var final = Assert.IsType<SmartRankUpHandler.Merge>(Plan(chars, protection));
        Assert.Same(cordie, final.Target);
        Assert.Equal(SSR, final.Rule.RankUpResultRarityFlags);

        cordie.RarityFlags = SSR;
        chars.Remove(final.First);
        chars.Remove(final.Second!);
        Assert.Null(Plan(chars, protection));
    }

    [Fact]
    public void LiveGreenStockNeedsOneMoreZaraRToReachCordiesSsr()
    {
        var cordie = Copy("cordie", Cordie, level: 120);
        var fia = Copy("fia", Fia);
        var chars = new List<UserCharacterDtoInfo> { cordie, fia, Copy("zara-sr", Zara, SR), Copy("zara-rplus", Zara, RPlus),
            Copy("zara-r1", Zara, R), Copy("zara-r2", Zara, R), Copy("rosalie-sr", Rosalie, SR),
            Copy("rosalie-rplus1", Rosalie, RPlus), Copy("rosalie-rplus2", Rosalie, RPlus),
            Copy("libra1", Libra, RPlus), Copy("libra2", Libra, RPlus) };
        var protection = Protect(new[] {"cordie", "fia"});

        SmartRankUpHandler.Merge ApplyNext()
        {
            var merge = Assert.IsType<SmartRankUpHandler.Merge>(Plan(chars, protection));
            chars.Remove(merge.First);
            if (merge.Second != null) chars.Remove(merge.Second);
            merge.Target.RarityFlags = merge.Rule.RankUpResultRarityFlags;
            return merge;
        }

        var firstPair = ApplyNext();
        Assert.Same(cordie, firstPair.ChainFor);
        Assert.Equal(Zara, firstPair.Target.CharacterId);
        Assert.Equal(Zara, ApplyNext().Target.CharacterId);
        Assert.Equal(SRPlus, chars.Single(c => c.CharacterId == Zara && c.RarityFlags != R).RarityFlags);
        Assert.Null(Plan(chars, protection));

        chars.Add(Copy("zara-r3", Zara, R));
        Assert.Equal(RPlus, ApplyNext().Rule.RankUpResultRarityFlags);
        Assert.Equal(Rosalie, ApplyNext().Target.CharacterId);
        Assert.Equal(SRPlus, ApplyNext().Rule.RankUpResultRarityFlags);
        Assert.Same(cordie, ApplyNext().Target);
        Assert.Equal(SSR, cordie.RarityFlags);
    }

    [Theory]
    [InlineData(false, true, false, false, Cordie)]
    [InlineData(true, false, false, false, Cordie)]
    [InlineData(true, true, true, false, Cordie)]
    [InlineData(true, true, false, true, Cordie)]
    [InlineData(true, true, false, false, Iris)]
    public void TargetedChainRequiresFodderBudgetFreeSrAndFreeMaterials(bool enabled, bool budget, bool protectSr, bool lockDonor, long targetId)
    {
        var chars = new[] { Copy("target", targetId), Copy("rosalie-rplus", Rosalie, RPlus), Copy("rosalie-sr", Rosalie, SR),
            Copy("libra1", Libra, RPlus), Copy("libra2", Libra, RPlus, locked: lockDonor) };
        var protection = Protect(new[] {"target"}, protectSr ? new[] {"rosalie-sr"} : Array.Empty<string>());

        Assert.Null(Plan(chars, protection, enabled, budget));
    }

    [Fact]
    public void BasePrefersKeepingTheReachableSrPlusAndRequiresFiveBeforeUnlinking()
    {
        var natasha = Copy("natasha", Natasha, level: 120);
        var cordie = Copy("cordie", Cordie, level: 120);
        var first = Copy("first-ssr", 101, SSR, 120);
        var second = Copy("second-ssr", 102, SSR, 120);
        var third = Copy("third-ssr", 103, SSR, 120);
        var fourth = Copy("fourth-ssr", 104, SSR);
        var fifth = Copy("fifth-ssr", 105, SSR);
        var chars = new[] { cordie, natasha, first, second, third, fourth, fifth, Copy("zara", Zara) };
        var fodder = Fodder(chars, Protect(new[] {"cordie", "natasha"}));
        var linked = new HashSet<string> {"fourth-ssr", "fifth-ssr"};

        Assert.Empty(AutoPromoteBaseHandler.Plan(chars[..6], linked, 120, c => fodder.Promotability(c, true)));
        var swaps = AutoPromoteBaseHandler.Plan(chars, linked, 120, c => fodder.Promotability(c, true));
        Assert.Equal(new[] {"natasha", "cordie"}, swaps.Select(s => s.Out.Guid));
        Assert.Equal(new[] {"fourth-ssr", "fifth-ssr"}, swaps.Select(s => s.In.Guid));
    }

    [Fact]
    public void FreshBasePrefersTheReachableSrPlusEvenWhenNatashaAppearsFirst()
    {
        var natasha = Copy("natasha", Natasha, level: 120);
        var cordie = Copy("cordie", Cordie, level: 120);
        var chars = new[] { natasha, cordie, Copy("ssr1", 101, SSR, 120), Copy("ssr2", 102, SSR, 120),
            Copy("ssr3", 103, SSR, 120), Copy("ssr4", 104, SSR, 120), Copy("zara", Zara) };
        var fodder = Fodder(chars, Protect(new[] {"natasha", "cordie"}));
        int Promotability(UserCharacterDtoInfo copy) => fodder.Promotability(copy, true);

        Assert.Contains(cordie, LevelCaps.BaseFive(chars, Promotability));
        Assert.DoesNotContain(natasha, LevelCaps.BaseFive(chars, Promotability));
        Assert.False(AutoPromoteBaseHandler.CanReset(chars, cordie.Guid, 120, Promotability));
        Assert.True(AutoPromoteBaseHandler.CanReset(chars, natasha.Guid, 120, Promotability));
    }

    [Fact]
    public void ResetChecksActualBaseEvenWhenFiveOtherCharactersHaveTheSameLevel()
    {
        var chars = Enumerable.Range(1, 6).Select(i => Copy($"c{i}", 200 + i, SRPlus, 120)).ToList();

        Assert.False(AutoPromoteBaseHandler.CanReset(chars, "c1", 120));
        Assert.True(AutoPromoteBaseHandler.CanReset(chars, "c6", 120));
        Assert.False(AutoPromoteBaseHandler.CanReset(chars, "c6", 121));

        chars[^1].RarityFlags = SSR;
        Assert.True(AutoPromoteBaseHandler.CanReset(chars, "c5", 120));
        Assert.False(AutoPromoteBaseHandler.CanReset(chars, "c6", 120));
    }
}
