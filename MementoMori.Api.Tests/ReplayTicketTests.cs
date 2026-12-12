using MementoMori.Api.Handlers;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.TowerBattle;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Master.Data;
using MementoMori.Ortega.Share.Utils;
using MementoMori.Ortega.Share.Data.Battle.Result;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(false, 0, true, false)]
    [InlineData(false, 1, true, false)]
    [InlineData(false, 2, false, false)]
    [InlineData(false, 2, true, true)]
    [InlineData(true, 0, true, false)]
    [InlineData(true, 1, true, false)]
    [InlineData(true, 2, false, false)]
    [InlineData(true, 2, true, true)]
    [InlineData(false, 2, true, false, true, false)]
    [InlineData(true, 2, true, false, true, false)]
    [InlineData(false, 2, true, false, false, true)]
    [InlineData(true, 2, true, false, false, true)]
    [InlineData(false, 0, true, false, true, false, true)]
    [InlineData(false, 1, true, false, true, false, true)]
    [InlineData(true, 0, true, false, false, false, true)]
    [InlineData(true, 1, true, false, false, false, true)]
    public async Task Replay_UsesFreeAttemptsBeforeTicketOnlyPurchases(bool tower, int startingTickets, bool debit,
        bool failFight, bool quick = false, bool failPurchase = false, bool crossedReset = false)
    {
        Masters.VipTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":1,"Lv":0,"IsQuickBossBattleAvailable":false}]"""));
        Masters.OpenContentTable.Load(MessagePackSerializer.ConvertFromJson(
            JsonSerializer.Serialize(new[] {new {Id = 1, OpenCommandType = OpenCommandType.BossBattleQuick, OpenContentValue = quick ? 100 : 200}})));

        var itemType = tower ? ItemType.TowerBattleTicket : ItemType.BossChallengeTicket;
        var tickets = startingTickets;
        var wins = crossedReset ? 3 : 2;
        var bought = 0;
        var paths = new List<string>();
        var purchase = tower ? "/towerBattle/buy" : "/battle/buyBossChallenge";
        var fight = tower
            ? quick ? "/towerBattle/quick" : "/towerBattle/start"
            : quick ? "/battle/bossQuick" : "/battle/boss";
        var time = new MementoMori.Api.Utils.TimeManager();
        time.SetTimeServerMb(new TimeServerMB(1, null, "", "", default, "-07:00:00", default, default, "", []));
        var reset = (time.ServerNow - TimeUtil.ChangeDayTime).Date + TimeUtil.ChangeDayTime;
        var currentStamp = new DateTimeOffset(reset, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var challengeStamp = crossedReset ? currentStamp - 60_000 : currentStamp;
        var totalBattles = 0;
        UserSyncData Sync() => new()
        {
            UserStatusDtoInfo = new() {Vip = 0},
            UserItemDtoInfo =
            [
                new() {ItemType = itemType, ItemId = 1, ItemCount = tickets},
                new() {ItemType = tower ? ItemType.BossChallengeTicket : ItemType.TowerBattleTicket, ItemId = 1, ItemCount = 99},
                new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 1000}
            ],
            UserBattleBossDtoInfo = new() {BossClearMaxQuestId = 100, BossTodayWinCount = wins, BossTodayUseTicketCount = bought, BossLastChallengeTime = challengeStamp},
            UserTowerBattleDtoInfos = [new() {TowerType = TowerType.Infinite, MaxTowerBattleId = 50, TodayBattleCount = wins, BoughtCount = bought, LastUpdateTime = challengeStamp}]
        };

        using var network = OfflineNetwork((path, body) =>
        {
            paths.Add(path);
            if (path == "/user/getUserData") return Reply(new GetUserDataResponse {UserSyncData = Sync()});
            using var request = JsonDocument.Parse(MessagePackSerializer.ConvertToJson(body));
            var fields = request.RootElement;
            if (path == purchase)
            {
                if (crossedReset) Assert.True(totalBattles >= 3);
                Assert.Equal(3 + bought, wins);
                Assert.True(tickets > 0);
                Assert.Equal(1, fields.GetProperty("BuyCount").GetInt64());
                Assert.False(fields.GetProperty(tower ? "IsCurrency" : "IsUseCurrency").GetBoolean());
                if (tower) Assert.Equal((int)TowerType.Infinite, fields.GetProperty("TargetTowerType").GetInt32());
                if (failPurchase) return Error(tower ? ErrorCode.TowerBattleNotEnoughChallengeCount
                    : ErrorCode.BattleBossNotEnoughBossChallengeCount);
                bought++;
                if (debit) tickets--;
                return Reply(new TicketPurchaseReply {UserSyncData = Sync()});
            }

            Assert.Equal(fight, path);
            Assert.Equal(tower ? 50 : 100, fields.GetProperty(tower ? "TowerBattleQuestId" : "QuestId").GetInt64());
            if (tower) Assert.Equal((int)TowerType.Infinite, fields.GetProperty("TargetTowerType").GetInt32());
            var count = quick ? fields.GetProperty("QuickCount").GetInt32() : 1;
            Assert.Equal(quick && crossedReset && totalBattles == 0 ? 3 : 1, count);
            if (challengeStamp < currentStamp)
            {
                wins = 0;
                bought = 0;
                challengeStamp = currentStamp;
            }
            totalBattles += count;
            if (quick && !tower) Assert.False(fields.GetProperty("IsAvailableBossChallengeTicket").GetBoolean());
            BattleRewardResult? reward = null;
            if (!failFight || bought == 0)
            {
                wins += count;
                reward = new();
            }

            if (quick)
            {
                return tower
                    ? Reply(new TowerBattleQuickResponse {UserSyncData = Sync(), BattleRewardResult = reward!})
                    : Reply(new BossQuickResponse {UserSyncData = Sync(), BattleRewardResult = reward!});
            }

            return tower
                ? Reply(new StartResponse {UserSyncData = Sync(), BattleRewardResult = reward!})
                : Reply(new BossResponse {UserSyncData = Sync(), BattleRewardResult = reward!});
        });
        network.UserSyncData.UserItemEditorMergeUserSyncData(Sync());
        using var services = LogServices();
        IGameActionHandler handler = tower
            ? new InfiniteTowerHandler(NullLogger<InfiniteTowerHandler>.Instance, JobLog(services))
            : new BossQuickBattleHandler(NullLogger<BossQuickBattleHandler>.Instance, JobLog(services));

        var context = Context(network);
        context.TimeManager = time;
        await handler.ExecuteAsync(context);

        string[] expected = startingTickets == 0 ? [fight]
            : !debit || failPurchase ? [fight, purchase]
            : failFight || startingTickets == 1 ? [fight, purchase, fight]
            : [fight, purchase, fight, purchase, fight];
        if (crossedReset && !quick) expected = [fight, fight, .. expected];
        Assert.Equal(new[] {"/user/getUserData"}.Concat(expected), paths);
    }

    [MessagePackObject(true)]
    public sealed class TicketPurchaseReply
    {
        public UserSyncData UserSyncData { get; set; } = new();
    }
}
