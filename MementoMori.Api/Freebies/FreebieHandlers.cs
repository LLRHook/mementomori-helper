using MementoMori.Api.Extensions;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Data.ApiInterface.EquipmentSynchro;
using MementoMori.Ortega.Share.Data.ApiInterface.Friend;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Data.ApiInterface.RentalRaid;
using MementoMori.Ortega.Share.Data.Item;
using Vote = MementoMori.Ortega.Share.Data.ApiInterface.PopularityVote;

namespace MementoMori.Api.Freebies;

// Free rewards: all things that are only claimed and never cost anything, run by default as part of the daily tasks.
// When an event is not open the server returns an error; we just log one "not available" line and skip it.
// Claimed items are recorded in the growth log centrally by Autopilot.RewardTracker.

internal static class Free
{
    public static async Task TryAsync(JobLogger log, long userId, string name, Func<Task> action)
    {
        try { await action(); }
        catch (NetworkManager.ApiErrorException e) { await log.LogAsync(userId, $"{name}: not available ({e.ErrorCode})"); }
    }
}

/// <summary>Character memories: claim the reward once the level is high enough, skipping the story</summary>
[RegisterTransient]
[AutoConstructor]
public partial class CharacterStoryRewardHandler : IGameActionHandler
{
    private readonly JobLogger _log;
    public string ActionName => "Character memories";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var ids = (nm.UserSyncData.UserCharacterBookDtoInfos ?? new())
            .SelectMany(b => CharacterStoryTable.GetListByCharacterId(b.CharacterId)
                .Where(s => s.Level <= b.MaxCharacterLevel && s.EpisodeId > b.MaxEpisodeId))
            .Select(s => s.Id).ToList();
        foreach (var id in ids)
            await Free.TryAsync(_log, userId, "Memory", () =>
                nm.SendRequest<GetCharacterStoryRewardRequest, GetCharacterStoryRewardResponse>(new GetCharacterStoryRewardRequest {IsSkip = true, CharacterStoryIdList = new() {id}}));
        if (ids.Count > 0) await _log.LogAsync(userId, $"Read {ids.Count} character memories");
    }
}

/// <summary>Friend mission rewards</summary>
[RegisterTransient]
[AutoConstructor]
public partial class FriendMissionRewardHandler : IGameActionHandler
{
    private readonly JobLogger _log;
    public string ActionName => "Friend mission rewards";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        await Free.TryAsync(_log, userId, ActionName, async () =>
        {
            var info = await nm.SendRequest<GetFriendCampaignInfoRequest, GetFriendCampaignInfoResponse>(new GetFriendCampaignInfoRequest());
            foreach (var m in info.UserFriendMissionDtoInfoList ?? new())
            foreach (var missionId in m.MissionStatusHistory?.GetValueOrDefault(MissionStatusType.NotReceived) ?? new())
                await nm.SendRequest<RewardFriendMissionRequest, RewardFriendMissionResponse>(new RewardFriendMissionRequest
                {
                    FriendCampaignId = m.FriendCampaignId, AchievementType = m.AchievementType, FriendMissionId = missionId
                });
        });
    }
}

/// <summary>Panel mission (bingo) line rewards: 3x3, claimed only once all the missions in a row/column have been claimed</summary>
[RegisterTransient]
[AutoConstructor]
public partial class PanelBingoRewardHandler : IGameActionHandler
{
    private static readonly Dictionary<BingoType, int[]> Lines = new()
    {
        [BingoType.UpperRow] = new[] {0, 1, 2}, [BingoType.CenterRow] = new[] {3, 4, 5}, [BingoType.LowerRow] = new[] {6, 7, 8},
        [BingoType.LeftColumn] = new[] {0, 3, 6}, [BingoType.CenterColumn] = new[] {1, 4, 7}, [BingoType.RightColumn] = new[] {2, 5, 8},
    };

    private readonly JobLogger _log;
    public string ActionName => "Panel bingo rewards";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        await Free.TryAsync(_log, userId, ActionName, async () =>
        {
            var resp = await nm.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(new GetMissionInfoRequest {TargetMissionGroupList = new() {MissionGroupType.Panel}});
            if (resp.MissionInfoDict?.GetValueOrDefault(MissionGroupType.Panel) is not { } panel) return;
            var done = (panel.UserMissionDtoInfoDict ?? new()).Values.SelectMany(l => l)
                .SelectMany(m => m.MissionStatusHistory?.GetValueOrDefault(MissionStatusType.Received) ?? new()).ToHashSet();
            foreach (var user in panel.UserPanelMissionDtoInfoList ?? new())
            {
                var sheet = PanelMissionTable.GetArray().SelectMany(p => p.PanelMissionSheetInfoList ?? Array.Empty<Ortega.Share.Data.Mission.PanelMissionSheetInfo>())
                    .FirstOrDefault(s => s.SheetNo == user.SheetNo && s.MissionIdList.Count == 9 && s.MissionIdList.Any(done.Contains));
                if (sheet == null) continue;
                foreach (var (type, cells) in Lines)
                {
                    if (user.ReceivedBingoTypeList?.Contains(type) == true || !cells.All(i => done.Contains(sheet.MissionIdList[i]))) continue;
                    await nm.SendRequest<ReceivePanelMissionBingoRewardRequest, ReceivePanelMissionBingoRewardResponse>(
                        new ReceivePanelMissionBingoRewardRequest {SheetNo = user.SheetNo, BingoType = type});
                }
            }
        });
    }
}

/// <summary>Vote-count rewards of the popularity vote</summary>
[RegisterTransient]
[AutoConstructor]
public partial class PopularityVoteRewardHandler : IGameActionHandler
{
    private readonly JobLogger _log;
    public string ActionName => "Popularity vote rewards";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        await Free.TryAsync(_log, context.AccountInfo.UserId, ActionName, async () =>
        {
            var info = await nm.SendRequest<Vote.GetInfoRequest, Vote.GetInfoResponse>(new Vote.GetInfoRequest());
            if (info.PopularityVoteRewardInfoList?.Any(r => !r.IsReceived && r.GoalVoteCount <= info.TotalVoteCount) == true)
                await nm.SendRequest<Vote.RewardVoteItemRequest, Vote.RewardVoteItemResponse>(new Vote.RewardVoteItemRequest {IsAllReward = true});
        });
    }
}

/// <summary>Rental subjugation: share-point rewards earned from others borrowing my characters</summary>
[RegisterTransient]
[AutoConstructor]
public partial class RentalRaidShareRewardHandler : IGameActionHandler
{
    private readonly JobLogger _log;
    public string ActionName => "Rental raid share rewards";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        await Free.TryAsync(_log, context.AccountInfo.UserId, ActionName, async () =>
        {
            var info = await nm.SendRequest<GetShareRewardInfoRequest, GetShareRewardInfoResponse>(new GetShareRewardInfoRequest());
            foreach (var r in (info.ShareRewardInfoList ?? new()).Where(r => !r.IsReceived && r.RequiredSharePoint <= info.CurrentSharePoint).OrderBy(r => r.RequiredSharePoint))
                await nm.SendRequest<ReceiveShareRewardRequest, ReceiveShareRewardResponse>(new ReceiveShareRewardRequest {SharePoint = r.RequiredSharePoint});
        });
    }
}

/// <summary>Equipment sync mission rewards (one-click claim)</summary>
[RegisterTransient]
[AutoConstructor]
public partial class EquipmentSynchroMissionHandler : IGameActionHandler
{
    private readonly JobLogger _log;
    public string ActionName => "Gear synchro mission rewards";

    public Task ExecuteAsync(AccountContext context) =>
        Free.TryAsync(_log, context.AccountInfo.UserId, ActionName, () =>
            context.NetworkManager.SendRequest<EquipmentSynchroRewardMissionRequest, EquipmentSynchroRewardMissionResponse>(new EquipmentSynchroRewardMissionRequest {IsBulk = true}));
}
