using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Friend;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Friend management handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class FriendManageHandler : IGameActionHandler
{
    private readonly ILogger<FriendManageHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    public string ActionName => Text.T("ActionFriendManage");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("FriendManaging"));

        try
        {
            var friendManageSettings = await _playerSettingService.GetFriendManageSettingsAsync(userId);

            // Auto-remove inactive friends
            if (friendManageSettings.AutoRemoveInactiveFriend)
            {
                var info = await nm.SendRequest<GetPlayerInfoListRequest, GetPlayerInfoListResponse>(
                    new GetPlayerInfoListRequest { FriendInfoType = FriendInfoType.Friend });

                var removedCount = 0;
                foreach (var playerInfo in info.PlayerInfoList)
                {
                    // Skip the whitelist
                    if (friendManageSettings.AutoRemoveWhitelist?.Contains(playerInfo.PlayerId) == true)
                        continue;

                    // Not logged in for 7 days
                    if (playerInfo.LastLoginTime < TimeSpan.FromDays(7))
                        continue;

                    try
                    {
                        await nm.SendRequest<RemoveFriendRequest, RemoveFriendResponse>(
                            new RemoveFriendRequest { TargetPlayerId = playerInfo.PlayerId });
                        removedCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to remove friend {PlayerId} for user {UserId}", playerInfo.PlayerId, userId);
                    }
                }

                if (removedCount > 0)
                {
                    await _jobLogger.LogAsync(userId, Text.T("FriendRemovedInactive", removedCount));
                }
            }

            // Auto-accept friend requests
            if (friendManageSettings.AutoAcceptFriendRequest)
            {
                var info = await nm.SendRequest<GetPlayerInfoListRequest, GetPlayerInfoListResponse>(
                    new GetPlayerInfoListRequest { FriendInfoType = FriendInfoType.ApprovalPending });

                if (info.FriendNum < 40 && info.PlayerInfoList.Count > 0)
                {
                    var response = await nm.SendRequest<ReplyAllFriendRequest, ReplyAllFriendResponse>(
                        new ReplyAllFriendRequest { IsApproval = true });
                    await _jobLogger.LogAsync(userId, Text.T("FriendAcceptedRequests", response.ProcessedNum));
                }
            }

            // Auto-send friend requests
            if (friendManageSettings.AutoSendFriendRequest)
            {
                var info = await nm.SendRequest<GetPlayerInfoListRequest, GetPlayerInfoListResponse>(
                    new GetPlayerInfoListRequest { FriendInfoType = FriendInfoType.Recommend });

                if (info.FriendNum < 40 && info.PlayerInfoList.Count > 0)
                {
                    var response = await nm.SendRequest<BulkApplyFriendsRequest, BulkApplyFriendsResponse>(
                        new BulkApplyFriendsRequest
                        {
                            TargetPlayerIdList = info.PlayerInfoList.Select(d => d.PlayerId).ToList()
                        });
                    await _jobLogger.LogAsync(userId, Text.T("FriendSentRequests", response.AppliedPlayerIdList?.Count ?? 0));
                }
            }

            await _jobLogger.LogAsync(userId, Text.T("FriendManageDone"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Friend management failed for user {UserId}", userId);
        }
    }
}
