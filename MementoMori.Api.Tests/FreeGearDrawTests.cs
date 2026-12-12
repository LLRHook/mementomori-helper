using MementoMori.Api.Handlers;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Data.Gacha;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(187, 330, false)]
    [InlineData(329, 330, false)]
    [InlineData(330, 330, true)]
    [InlineData(330, 331, false)]
    [InlineData(330, 330, false, false)]
    [InlineData(330, 330, false, true, true)]
    public async Task FreeGear_UsesMasterGateAndOnlyAttemptsZeroCostButtons(long questId, long unlock, bool open,
        bool hasUnlock = true, bool ignoredUnlock = false)
    {
        OpenContentMB[] unlockRows = hasUnlock
            ? [new(37, ignoredUnlock, "", "", "", OpenContentType.QuestClear, unlock,
                OpenCommandType.GachaEquipment, false, 0, "", 0, "", 0)]
            : [];
        Masters.OpenContentTable.Load(MessagePackSerializer.Serialize(unlockRows));
        Masters.QuestTable.Load(MessagePackSerializer.ConvertFromJson($$"""[{"Id":{{unlock}},"Memo":"13-22"}]"""));
        var buttons = new List<long>();
        GachaButtonInfo Button(long id, ItemType type, int count, int draws) => new()
        {
            GachaButtonId = id, LotteryCount = draws,
            ConsumeUserItem = new() {ItemType = type, ItemId = 1, ItemCount = count}
        };
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/gacha/getList")
                return Reply(new GetListResponse
                {
                    GachaCaseInfoList =
                    [
                        new() {GachaCaseId = 16, GachaCategoryType = GachaCategoryType.Equipment,
                            GachaButtonInfoList = [Button(41, ItemType.CurrencyFree, 0, 1), Button(42, ItemType.CurrencyFree, 3000, 10)]},
                        new() {GachaCaseId = 12, GachaCategoryType = GachaCategoryType.Equipment,
                            GachaButtonInfoList = [Button(25, ItemType.CurrencyFree, 0, 1)]},
                        new() {GachaCaseId = 9, GachaCategoryType = GachaCategoryType.Equipment,
                            GachaButtonInfoList = [Button(17, ItemType.Gold, 50000, 1)]},
                        new() {GachaCaseId = 2, GachaCategoryType = GachaCategoryType.Character,
                            GachaButtonInfoList = [Button(3, ItemType.FriendPoint, 50, 1)]}
                    ],
                    UserSyncData = new() {UserBattleBossDtoInfo = new() {BossClearMaxQuestId = questId}}
                });
            Assert.Equal("/gacha/draw", path);
            var button = MessagePackSerializer.Deserialize<DrawRequest>(body).GachaButtonId;
            buttons.Add(button);
            return Reply(new DrawResponse
            {
                UserSyncData = button == 3
                    ? new() {UserItemDtoInfo = [new() {ItemType = ItemType.FriendPoint, ItemId = 1, ItemCount = 0}]}
                    : null
            });
        });
        network.UserSyncData.UserItemDtoInfo =
        [
            new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 9000},
            new() {ItemType = ItemType.Gold, ItemId = 1, ItemCount = 900000},
            new() {ItemType = ItemType.FriendPoint, ItemId = 1, ItemCount = 50}
        ];
        using var db = MemoryDb();
        var settings = new PlayerSettingService(db, NullLogger<PlayerSettingService>.Instance);
        var context = Context(network);
        context.AccountInfo.UserId = questId * 1000 + unlock;
        var userId = context.AccountInfo.UserId;
        await settings.SaveSettingAsync(userId, SettingKeys.AutoJob, new GameConfig.AutoJobModel {AutoFreeGacha = true});
        await settings.SaveSettingAsync(userId, SettingKeys.Gacha, new GameConfig.GachaConfigModel
        {
            AutoGachaConsumeUserItems =
            [
                new() {ItemType = ItemType.CurrencyFree, ItemId = 1},
                new() {ItemType = ItemType.Gold, ItemId = 1},
                new() {ItemType = ItemType.FriendPoint, ItemId = 1}
            ]
        });
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var handler = new FreeGachaHandler(NullLogger<FreeGachaHandler>.Instance, JobLog(services), settings);

        await handler.ExecuteAsync(context);
        Assert.Equal(open ? new long[] {41, 25, 3} : [3], buttons);

        if (open) return;
        if (!hasUnlock || ignoredUnlock)
        {
            Assert.DoesNotContain(log.Entries, e => e.Message.Contains("Free gear draws unlock"));
            return;
        }

        await new FreeGachaHandler(NullLogger<FreeGachaHandler>.Instance, JobLog(services), settings).ExecuteAsync(context);
        Assert.Equal(new long[] {3}, buttons);
        Assert.Single(log.Entries, e => e.Message.Contains("Free gear draws unlock after clearing quest 13-22"));
        context.TimeManager.SetTimeServerMb(new TimeServerMB(1, null, "", "", default, "1.00:00:00", default, default, "", []));
        await handler.ExecuteAsync(context);
        Assert.Equal(2, log.Entries.Count(e => e.Message.Contains("Free gear draws unlock after clearing quest 13-22")));

        context.TimeManager.SetTimeServerMb(new TimeServerMB(1, null, "", "", default, "-1.00:00:00", default, default, "", []));
        await handler.ExecuteAsync(context);
        await handler.ExecuteAsync(context);
        Assert.Equal(3, log.Entries.Count(e => e.Message.Contains("Free gear draws unlock after clearing quest 13-22")));
    }
}
