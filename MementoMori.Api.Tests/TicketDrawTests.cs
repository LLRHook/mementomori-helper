using MementoMori.Api.Autopilot;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Data.Gacha;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(ElementType.Yellow, true)]
    [InlineData(ElementType.None, false)]
    [InlineData(ElementType.Yellow, true, true)]
    public async Task Tickets_UsesAdvertisedElementAndLogsServerRejection(ElementType openElement, bool hasRotation, bool blueAlsoOpen = false)
    {
        var buttons = new List<long>();
        var balance = 10;
        GachaCaseInfo Banner(long id, ElementType element) => new()
        {
            GachaCaseId = id,
            GachaCaseUiId = long.MaxValue,
            GachaGroupType = GachaGroupType.Element,
            ElementType = element,
            GachaButtonInfoList =
            [
                new() {GachaButtonId = id * 2, LotteryCount = 10,
                    ConsumeUserItem = new() {ItemType = ItemType.GachaTicket, ItemId = 3, ItemCount = 10}}
            ]
        };
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/gacha/getList")
                return Reply(new GetListResponse
                {
                    GachaElementInfo = hasRotation ? new()
                    {
                        ServerOpenElementType = openElement,
                        EndTimeOpenBlue = blueAlsoOpen ? 4102444800000 : 0
                    } : null,
                    GachaCaseInfoList = [Banner(3, ElementType.Blue), Banner(4, ElementType.Red),
                        Banner(5, ElementType.Green), Banner(6, ElementType.Yellow)],
                    UserSyncData = new() {UserItemDtoInfo =
                        [new() {ItemType = ItemType.GachaTicket, ItemId = 3, ItemCount = balance}]}
                });
            Assert.Equal("/gacha/draw", path);
            var buttonId = MessagePackSerializer.Deserialize<DrawRequest>(body).GachaButtonId;
            buttons.Add(buttonId);
            if (buttonId != 12 && !(blueAlsoOpen && buttonId == 6)) return Error(ErrorCode.GachaNotOpen);
            balance -= 10;
            return Reply(new DrawResponse());
        });
        LoadCharacterMasters();
        Masters.ItemTable.Load(MessagePackSerializer.ConvertFromJson(
            """[{"Id":1,"ItemType":16,"ItemId":3,"NameKey":"Ticket of Souls"}]"""));
        using var db = MemoryDb();
        var settings = new PlayerSettingService(db, NullLogger<PlayerSettingService>.Instance);
        var tiers = new TierListService(db);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        var tracker = new GrowthTracker(db, logger);
        var advisor = new BannerAdvisor(tiers, tracker);
        var handler = new AutoPullGachaHandler(advisor, settings, tiers, logger);

        await handler.ExecuteAsync(Context(network));

        Assert.Equal(!hasRotation ? new long[] {6, 8, 10, 12} : blueAlsoOpen ? [6] : [12], buttons);
        Assert.Equal(hasRotation ? 0 : 3, log.Entries.Count(e => e.Level == "Warning" && e.Message.Contains("no draw")
            && e.Message.Contains("GachaNotOpen")));
        Assert.Single(log.Entries, e => e.Message.StartsWith("[Gacha]"));
        Assert.Single(await tracker.GetEventsAsync(1, 10));
        Assert.Equal(0, balance);
    }
}
