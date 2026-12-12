using MementoMori.Api.Autopilot;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Data.Gacha;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Fact]
    public async Task SelectBanner_EminenceAdvicePreviewsFiaWithoutWriting()
    {
        LoadCharacterMasters();
        Masters.GachaSelectListTable.Load(MessagePackSerializer.Serialize(new[]
        {
            new GachaSelectListMB(40003, null, "", GachaSelectListType.SpecialSelectablePickUp, false,
                "2026-02-05 16:00:00", "2100-01-01 00:00:00", 40003, [44, 49, 60], [])
        }));
        using var network = OfflineNetwork((path, _) =>
        {
            Assert.Equal("/gacha/getList", path);
            return Reply(new GetListResponse
            {
                GachaCaseInfoList =
                [
                    new() {GachaCaseId = 40003, GachaSelectListType = GachaSelectListType.SpecialSelectablePickUp, EndTime = 4102444800000}
                ],
                GachaSelectListCharacterIdMap = new() {{GachaSelectListType.SpecialSelectablePickUp, []}}
            });
        });
        using var db = MemoryDb();
        var advisor = new BannerAdvisor(new TierListService(db), null!);

        var advice = Assert.Single(await advisor.EvaluateAsync(network, new AutopilotConfig {GachaMinPickupTier = 5}));

        Assert.Equal(60, advice.PickupCharacterId);
        Assert.Equal("SS", advice.PickupTier);
        Assert.True(advice.Worth);
    }

    [Theory]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 0, "confirmed", true, true)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 60, 10, "confirmed", false, true)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 44, 0, "confirmed", false, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 10, "confirmed", false, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 5999, 0, 0, "confirmed", false, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 0, "reserve changed", true, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 0, "not persisted", true, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 0, "rejected", true, false)]
    [InlineData(273, GachaSelectListType.SelectablePickUp, 6000, 0, 0, "confirmed", false, false)]
    [InlineData(1, GachaSelectListType.Default, 6000, 0, 0, "confirmed", false, false)]
    [InlineData(40003, GachaSelectListType.SpecialSelectablePickUp, 6000, 0, 0, "confirmed", false, false, true)]
    public async Task SelectBanner_AutopilotRequiresEligibleConfirmedPickup(long caseId, GachaSelectListType type, int diamonds,
        long existing, int drawCount, string result, bool expectSet, bool expectDraw, bool overlapping = false)
    {
        LoadCharacterMasters();
        Masters.GachaSelectListTable.Load(MessagePackSerializer.Serialize(new[]
        {
            new GachaSelectListMB(40003, null, "", GachaSelectListType.SpecialSelectablePickUp, false,
                "2026-02-05 16:00:00", "2100-01-01 00:00:00", 40003, [44, 49, 60], []),
            // The Fleeting pool is from row 30004. Its fixture end time keeps this test independent of today's date.
            new GachaSelectListMB(30004, null, "", GachaSelectListType.SelectablePickUp, false,
                "2026-11-30 16:30:00", "2100-01-01 00:00:00", 30004, [107, 108], [])
        }));
        var paths = new List<string>();
        var selected = existing;
        var balance = diamonds;
        var buttonId = caseId * 10 + 2;
        using var network = OfflineNetwork((path, body) =>
        {
            paths.Add(path);
            switch (path)
            {
                case "/gacha/getList":
                    var cases = new List<GachaCaseInfo>
                    {
                        new()
                        {
                            GachaCaseId = caseId, GachaSelectListType = type, EndTime = 4102444800000,
                            GachaDrawCount = drawCount,
                            GachaButtonInfoList =
                            [
                                new() {GachaButtonId = buttonId, LotteryCount = 10, ConsumeUserItem = new() {ItemType = ItemType.CurrencyFree, ItemCount = 3000}}
                            ]
                        }
                    };
                    if (overlapping)
                        cases.Add(new GachaCaseInfo {GachaCaseId = 40002, GachaSelectListType = type, EndTime = 4102444800000});
                    return Reply(new GetListResponse
                    {
                        GachaCaseInfoList = cases,
                        GachaSelectListCharacterIdMap = new() {[type] = type == GachaSelectListType.Default ? [5, 6, 7] : selected > 0 ? [selected] : []},
                        UserSyncData = new() {UserItemDtoInfo = [new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = balance}]}
                    });
                case "/gacha/setSelectList":
                    var selection = MessagePackSerializer.Deserialize<SetSelectListRequest>(body);
                    Assert.Equal(caseId, selection.GachaCaseId);
                    Assert.Equal(type, selection.GachaSelectListType);
                    Assert.Equal(new long[] {60}, selection.CharacterIdList);
                    if (result == "rejected") return Error(ErrorCode.GachaOtherCharacterPickupSelectList);
                    if (result != "not persisted") selected = 60;
                    if (result == "reserve changed") balance--;
                    return Reply(new SetSelectListResponse {GachaSelectListType = type, SetCharacterIdList = [60]});
                case "/gacha/draw":
                    Assert.Equal(buttonId, MessagePackSerializer.Deserialize<DrawRequest>(body).GachaButtonId);
                    Assert.Equal(60, selected);
                    balance -= 3000;
                    return Reply(new DrawResponse());
                default:
                    throw new InvalidOperationException(path);
            }
        });
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        using var db = MemoryDb();
        var settings = new PlayerSettingService(db, NullLogger<PlayerSettingService>.Instance);
        var config = new AutopilotConfig
        {
            GachaSpendDiamonds = true, GachaMinPickupTier = 5,
            GachaSurplusAbove = type == GachaSelectListType.Default ? 0 : 1000
        };
        await settings.SaveSettingAsync(1, AutopilotJob.SettingKey, config);
        var tiers = new TierListService(db);
        var jobLog = JobLog(services);
        var advisor = new BannerAdvisor(tiers, new GrowthTracker(db, jobLog));
        var handler = new AutoPullGachaHandler(advisor, settings, tiers, jobLog);

        await handler.ExecuteAsync(Context(network));

        Assert.Equal(expectSet ? 1 : 0, paths.Count(p => p == "/gacha/setSelectList"));
        Assert.Equal(expectDraw ? 1 : 0, paths.Count(p => p == "/gacha/draw"));
        if (expectSet && expectDraw)
        {
            Assert.Equal(new[] {"/gacha/getList", "/gacha/setSelectList", "/gacha/getList", "/gacha/draw", "/gacha/getList"}, paths);
            Assert.Contains(("Info", "Select banner 40003: selected Fia (SS)"), log.Entries);
        }
        Assert.Equal(expectSet && !expectDraw ? 1 : 0, log.Entries.Count(e => e.Level == "Warning"));
    }

    [Fact]
    public void SelectBanner_UsesItsSpecialPoolAndTheActiveFleetingPool()
    {
        var jst = new DateTime(2026, 12, 12, 22, 0, 0);
        GachaSelectListMB[] rows =
        [
            new(40003, null, "", GachaSelectListType.SpecialSelectablePickUp, false, "2026-02-05 16:00:00", "2100-01-01", 40003, [44, 49, 60], []),
            new(40004, null, "", GachaSelectListType.SpecialSelectablePickUp, false, "2026-02-06 16:00:00", "2100-01-01", 40004, [131], []),
            new(30004, null, "", GachaSelectListType.SelectablePickUp, false, "2026-11-30 16:30:00", "2026-12-14 14:29:59", 30004, [107, 108], []),
            new(30005, null, "", GachaSelectListType.SelectablePickUp, false, "2026-12-14 14:30:00", "2100-01-01", 30005, [131], [])
        ];
        Assert.Equal(new long[] {44, 49, 60}, BannerAdvisor.SelectPool(40003, GachaSelectListType.SpecialSelectablePickUp, rows, jst)?.CharacterIdList);
        Assert.Equal(new long[] {107, 108}, BannerAdvisor.SelectPool(273, GachaSelectListType.SelectablePickUp, rows, jst)?.CharacterIdList);
    }

    private static IFreeSql MemoryDb() =>
        new FreeSql.FreeSqlBuilder().UseConnectionString(FreeSql.DataType.Sqlite, "Data Source=:memory:").UseAutoSyncStructure(true).Build();

    private sealed class RecordingJobLog : DefaultHubLifetimeManager<JobHub>
    {
        public RecordingJobLog() : base(NullLogger<DefaultHubLifetimeManager<JobHub>>.Instance) { }

        public List<(string Level, string Message)> Entries { get; } = [];
        public Func<string, Task>? OnMessage { get; set; }

        public override Task SendGroupAsync(string groupName, string methodName, object?[] args, CancellationToken cancellationToken = default)
        {
            var message = System.Text.Json.JsonSerializer.SerializeToElement(args.Single());
            var text = message.GetProperty("Message").GetString()!;
            Entries.Add((message.GetProperty("Level").GetString()!, text));
            return OnMessage?.Invoke(text) ?? Task.CompletedTask;
        }
    }
}
