using MementoMori.Api.Handlers;
using MementoMori.Api.Models;
using MementoMori.Ortega.Share.Data.ApiInterface.DungeonBattle;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.DungeonBattle;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;

namespace MementoMori.Api.Tests;

/// <summary>
/// Cave of Space-Time path choice. Layers here are 3 rows (start, two choices, boss) instead of the game's 11;
/// adjacency is the same rule. Team strength 800k puts the danger line (1.3x) at 1.04M.
/// </summary>
public class CaveTests
{
    private const long Strength = 800_000;
    private const long EventItemId = 48;

    private sealed class Layer
    {
        public readonly DungeonBattleLayer Data = new() {LayerCount = 1, DungeonGrids = new()};
        public readonly Dictionary<string, DungeonBattleGridMB> Types = new();
        public readonly Dictionary<string, GetBattleGridDataResponse> Rewards = new();
        public readonly GetDungeonBattleInfoResponse Info = new()
        {
            EventItemType = ItemType.ExchangePlaceItem, EventItemId = EventItemId,
            GridBattlePowerDict = new(), UserDungeonBattleShopDtoInfos = new(),
        };

        public DungeonBattleGrid Add(string guid, int y, int x, DungeonBattleGridType type, long power = 0, long eventItems = 0)
        {
            var grid = new DungeonBattleGrid {DungeonGridGuid = guid, X = x, Y = y};
            Data.DungeonGrids.Add(grid);
            Types[guid] = new DungeonBattleGridMB(Types.Count + 1, false, "", "", type);
            if (power > 0) Info.GridBattlePowerDict[guid] = power;
            if (eventItems > 0)
                Rewards[guid] = new GetBattleGridDataResponse
                    {NormalRewardItemList = new() {new UserItem {ItemType = ItemType.ExchangePlaceItem, ItemId = EventItemId, ItemCount = eventItems}}};
            return grid;
        }

        public string? Next(DungeonBattleGrid current, long strength = Strength, Dictionary<int, List<DungeonBattleGrid>>? cache = null) =>
            DungeonBattleHandler.NextOnBestPath(Info, Data, current, Types, Rewards, cache ?? new(), new GameConfig.DungeonBattleConfig(), strength)
                ?.DungeonGridGuid;
    }

    /// <summary>Start -> (left | right) -> boss.</summary>
    private static (Layer layer, DungeonBattleGrid start) Fork(DungeonBattleGridType leftType, long leftPower, long leftItems,
        DungeonBattleGridType rightType, long rightPower)
    {
        var layer = new Layer();
        var start = layer.Add("start", 0, 0, DungeonBattleGridType.Start);
        layer.Add("left", 1, 0, leftType, leftPower, leftItems);
        layer.Add("right", 1, 1, rightType, rightPower);
        layer.Add("boss", 2, 0, DungeonBattleGridType.BattleBoss, 600_000);
        return (layer, start);
    }

    [Fact]
    public void AvoidsFightAboveDangerLine_EvenForEventItems()
    {
        // Term 37: the 1.76M special event fight wiped out the whole roster.
        var (layer, start) = Fork(DungeonBattleGridType.EventBattleSpecial, 1_800_000, 50, DungeonBattleGridType.BattleNormal, 500_000);
        Assert.Equal("right", layer.Next(start));
    }

    [Fact]
    public void TakesEventItems_WhenTheFightIsWinnable()
    {
        var (layer, start) = Fork(DungeonBattleGridType.EventBattleSpecial, 900_000, 50, DungeonBattleGridType.BattleNormal, 500_000);
        Assert.Equal("left", layer.Next(start));
    }

    [Fact]
    public void EveryPathDangerous_PicksTheWeakestStrongestFight()
    {
        var (layer, start) = Fork(DungeonBattleGridType.EventBattleSpecial, 1_800_000, 50, DungeonBattleGridType.BattleElite, 1_200_000);
        Assert.Equal("right", layer.Next(start));
    }

    [Fact]
    public void UnknownStrength_IgnoresDanger()
    {
        var (layer, start) = Fork(DungeonBattleGridType.EventBattleSpecial, 1_800_000, 50, DungeonBattleGridType.BattleNormal, 500_000);
        Assert.Equal("left", layer.Next(start, strength: 0));
    }

    [Fact]
    public void CurrentGrid_DoesNotCountAsDanger()
    {
        // Standing on a cleared 2M fight: without the exemption both paths tie on danger and the extra battle wins.
        var layer = new Layer();
        var current = layer.Add("current", 0, 0, DungeonBattleGridType.BattleElite, 2_000_000);
        layer.Add("elite", 1, 0, DungeonBattleGridType.BattleElite, 1_200_000);
        layer.Add("shop", 1, 1, DungeonBattleGridType.Shop);
        layer.Add("boss", 2, 0, DungeonBattleGridType.BattleBoss, 600_000);
        Assert.Equal("shop", layer.Next(current));
    }

    [Fact]
    public void FollowsTheChosenPath_ToTheEndOfTheLayer()
    {
        var (layer, start) = Fork(DungeonBattleGridType.EventBattleSpecial, 1_800_000, 50, DungeonBattleGridType.BattleNormal, 500_000);
        var cache = new Dictionary<int, List<DungeonBattleGrid>>();
        Assert.Equal("right", layer.Next(start, cache: cache));
        var right = layer.Data.DungeonGrids.Single(g => g.DungeonGridGuid == "right");
        Assert.Equal("boss", layer.Next(right, cache: cache));
        var boss = layer.Data.DungeonGrids.Single(g => g.DungeonGridGuid == "boss");
        Assert.Null(layer.Next(boss, cache: cache));
    }

    [Theory]
    [InlineData(0, 2, 0, false)] // none held: term 37 hit ItemEditorNotEnoughItem every hour
    [InlineData(0, 2, 1, true)]
    [InlineData(2, 2, 5, false)] // per-term limit reached
    [InlineData(0, 0, 5, false)] // recovery items turned off
    public void RecoveryItem_NeedsOneHeldAndRoomInTheLimit(int used, int max, long held, bool expected) =>
        Assert.Equal(expected, DungeonBattleHandler.CanUseRecoveryItem(used, max, held));

    [Fact]
    public void TermEnd_IsServerWallClock()
    {
        // Term 37: 1796616000000 reads as 2026-12-07 04:00 UTC; the server (UTC-7) kept it open until 11:00 UTC.
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            DungeonBattleHandler.TermEndUtcMs(1796616000000, TimeSpan.FromHours(-7)));
    }

    [Fact]
    public void Guests_StrongestFirst_UnknownLast()
    {
        // Guest master ids 101..103 map to characters 1..3; the server offers master ids, not character ids.
        var guests = new List<UserDungeonBattleGuestCharacterDtoInfo>
        {
            new() {CharacterId = 1, BattlePower = 90_000},
            new() {CharacterId = 2, BattlePower = 150_000},
        };
        var order = DungeonBattleHandler.GuestsByPower(new long[] {103, 101, 102}, id => id - 100, guests);
        Assert.Equal(new long[] {102, 101, 103}, order);
    }
}
