using MementoMori.Api.Autopilot;
using MementoMori.Api.Infrastructure;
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
    [InlineData(true, true, null, 12L)]
    [InlineData(true, true, -1, 12L)]
    [InlineData(true, true, 3, 6L)]
    [InlineData(false, true, null, 12L)]
    [InlineData(true, false, 3, null)]
    public async Task Tickets_UsesAdvertisedElementAndLogsServerRejection(bool hasRotation, bool hasServerClock,
        int? blueExpiresInServerHours, long? successfulButton)
    {
        var buttons = new List<long>();
        var balance = 10;
        // A +3h server expiry lies between UTC−7 and real UTC. A −1h expiry
        // is already past both clocks even though the API field is non-zero.
        var blueExpiry = blueExpiresInServerHours is { } hours
            ? DateTimeOffset.UtcNow.AddHours(hours - 7).ToUnixTimeMilliseconds()
            : 0;
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/gacha/getList")
                return Reply(new GetListResponse
                {
                    GachaElementInfo = hasRotation ? new()
                    {
                        ServerOpenElementType = ElementType.Yellow,
                        EndTimeOpenBlue = blueExpiry
                    } : null,
                    GachaCaseInfoList = [ElementPrayer(3, ElementType.Blue), ElementPrayer(4, ElementType.Red),
                        ElementPrayer(5, ElementType.Green), ElementPrayer(6, ElementType.Yellow)],
                    UserSyncData = new() {UserItemDtoInfo =
                        [new() {ItemType = ItemType.GachaTicket, ItemId = 3, ItemCount = balance}]}
                });
            Assert.Equal("/gacha/draw", path);
            var buttonId = MessagePackSerializer.Deserialize<DrawRequest>(body).GachaButtonId;
            buttons.Add(buttonId);
            if (buttonId != successfulButton) return Error(ErrorCode.GachaNotOpen);
            balance -= 10;
            return Reply(new DrawResponse());
        });
        if (hasServerClock) SetTicketServerClock(network);
        LoadTicketMasters();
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

        Assert.Equal(!hasServerClock ? [] : !hasRotation ? new long[] {6, 8, 10, 12} : [successfulButton!.Value], buttons);
        Assert.Equal(!hasRotation ? 3 : 0, log.Entries.Count(e => e.Level == "Warning" && e.Message.Contains("no draw")
            && e.Message.Contains("GachaNotOpen")));
        Assert.Equal(successfulButton.HasValue ? 1 : 0, log.Entries.Count(e => e.Message.StartsWith("[Gacha]")));
        Assert.Equal(successfulButton.HasValue ? 1 : 0, (await tracker.GetEventsAsync(1, 10)).Count);
        Assert.Equal(successfulButton.HasValue ? 0 : 10, balance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tickets_ClosedOrRejectedElementDoesNotFallBackToDiamonds(bool startsOpen)
    {
        const long diamondButton = 60;
        var attempts = new List<long>();
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/gacha/getList")
            {
                var banner = ElementPrayer(3, ElementType.Blue);
                // After a rejected ticket draw, the refreshed list still advertises
                // a diamond button for the same case, but no longer lists its ticket button.
                if (attempts.Count > 0) banner.GachaButtonInfoList.Clear();
                banner.GachaButtonInfoList.Add(new()
                {
                    GachaButtonId = diamondButton, LotteryCount = 10,
                    ConsumeUserItem = new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 3000}
                });
                return Reply(new GetListResponse
                {
                    GachaElementInfo = new() {ServerOpenElementType = startsOpen ? ElementType.Blue : ElementType.Yellow},
                    GachaCaseInfoList = [banner],
                    UserSyncData = new() {UserItemDtoInfo =
                    [
                        new() {ItemType = ItemType.GachaTicket, ItemId = 3, ItemCount = 10},
                        new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 6000}
                    ]}
                });
            }

            Assert.Equal("/gacha/draw", path);
            attempts.Add(MessagePackSerializer.Deserialize<DrawRequest>(body).GachaButtonId);
            return Error(ErrorCode.GachaNotOpen);
        });
        SetTicketServerClock(network);
        LoadTicketMasters();
        using var db = MemoryDb();
        var settings = new PlayerSettingService(db, NullLogger<PlayerSettingService>.Instance);
        await settings.SaveSettingAsync(1, AutopilotJob.SettingKey, new AutopilotConfig
        {
            GachaSpendDiamonds = true,
            GachaSurplusAbove = 3000
        });
        var tiers = new TierListService(db);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        var tracker = new GrowthTracker(db, logger);
        var handler = new AutoPullGachaHandler(new BannerAdvisor(tiers, tracker), settings, tiers, logger);

        await handler.ExecuteAsync(Context(network));

        Assert.Equal(startsOpen ? new long[] {6} : [], attempts);
        Assert.Equal(startsOpen ? 1 : 0, log.Entries.Count(e => e.Level == "Warning" && e.Message.Contains("GachaNotOpen")));
        Assert.Empty(await tracker.GetEventsAsync(1, 10));
    }

    private static GachaCaseInfo ElementPrayer(long id, ElementType element) => new()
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

    private static void SetTicketServerClock(NetworkManager network) =>
        typeof(NetworkManager).GetProperty(nameof(NetworkManager.TimeServerMb))!.SetValue(network,
            new TimeServerMB(4, null, "", "", default, "-07:00:00", default, default, "", []));

    private static void LoadTicketMasters()
    {
        LoadCharacterMasters();
        Masters.ItemTable.Load(MessagePackSerializer.ConvertFromJson(
            """[{"Id":1,"ItemType":16,"ItemId":3,"NameKey":"Ticket of Souls"}]"""));
    }
}
