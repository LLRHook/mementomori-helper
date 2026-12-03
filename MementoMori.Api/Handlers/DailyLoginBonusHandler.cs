using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Common.Utils;
using MementoMori.Ortega.Share.Data.ApiInterface.LoginBonus;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Data.Item;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Login bonus claim handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class DailyLoginBonusHandler : IGameActionHandler
{
    private readonly ILogger<DailyLoginBonusHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionDailyLoginBonus");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;
        var timeManager = context.TimeManager;

        await _jobLogger.LogAsync(userId, Text.T("JobCheckingLoginBonus"));

        try
        {
            // 1. Get the monthly login bonus info
            var monthlyLoginBonusInfo = await GetMonthlyLoginBonusInfoAsync(nm);

            // 2. Claim the daily login bonus
            await ClaimDailyLoginBonusAsync(userId, nm, timeManager, monthlyLoginBonusInfo);

            // 3. Claim the monthly login-count rewards
            await ClaimLoginCountBonusAsync(userId, nm, monthlyLoginBonusInfo);

            // 4. Refresh the monthly login bonus info
            monthlyLoginBonusInfo = await GetMonthlyLoginBonusInfoAsync(nm);

            // 5. Claim the limited-time login bonuses
            await ClaimLimitedLoginBonusAsync(userId, nm);

            await _jobLogger.LogAsync(userId, Text.T("JobLoginBonusDone"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check login bonuses for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("JobLoginBonusError", ex.Message));
        }
    }

    /// <summary>
    /// Get the monthly login bonus info
    /// </summary>
    private async Task<GetMonthlyLoginBonusInfoResponse> GetMonthlyLoginBonusInfoAsync(NetworkManager nm)
    {
        return await nm.SendRequest<GetMonthlyLoginBonusInfoRequest, GetMonthlyLoginBonusInfoResponse>(
            new GetMonthlyLoginBonusInfoRequest());
    }

    /// <summary>
    /// Claim the daily login bonus
    /// </summary>
    private async Task ClaimDailyLoginBonusAsync(long userId, NetworkManager nm, TimeManager timeManager,
        GetMonthlyLoginBonusInfoResponse monthlyLoginBonusInfo)
    {
        var day = timeManager.ServerNow.Day;

        if (monthlyLoginBonusInfo.ReceivedDailyRewardDayList.Contains(day))
        {
            await _jobLogger.LogAsync(userId,
                Masters.TextResourceTable.GetErrorCodeMessage(ErrorCode.LoginBonusAlreadyReceivedDailyReward));
            return;
        }

        // Check whether 4:00 (server time) has passed
        if (timeManager.ServerNow.Hour >= 4)
        {
            try
            {
                var bonus = await nm.SendRequest<ReceiveDailyLoginBonusRequest, ReceiveDailyLoginBonusResponse>(
                    new ReceiveDailyLoginBonusRequest { ReceiveDay = timeManager.ServerNow.Day });

                await _jobLogger.LogAsync(userId,
                    $"{Masters.TextResourceTable.Get("[MyPageButtonLoginBonusLabel]")}:");
                await LogUserItemsAsync(userId, bonus.RewardItemList);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to claim the daily login bonus for user {UserId}", userId);
            }
        }
    }

    /// <summary>
    /// Claim the monthly login-count rewards
    /// </summary>
    private async Task ClaimLoginCountBonusAsync(long userId, NetworkManager nm,
        GetMonthlyLoginBonusInfoResponse monthlyLoginBonusInfo)
    {
        var monthlyLoginBonusMb = Masters.MonthlyLoginBonusTable.GetById(monthlyLoginBonusInfo.MonthlyLoginBonusId);
        if (monthlyLoginBonusMb == null)
        {
            _logger.LogWarning("MonthlyLoginBonusMB not found for id {Id}", monthlyLoginBonusInfo.MonthlyLoginBonusId);
            return;
        }

        var monthlyLoginBonusRewardListMb =
            Masters.MonthlyLoginBonusRewardListTable.GetById(monthlyLoginBonusMb.RewardListId);
        if (monthlyLoginBonusRewardListMb?.LoginCountRewardList == null) return;

        foreach (var loginCountRewardInfo in monthlyLoginBonusRewardListMb.LoginCountRewardList)
        {
            // Login count reached && not yet claimed
            if (loginCountRewardInfo.DayCount <= monthlyLoginBonusInfo.ReceivedDailyRewardDayList.Count &&
                !monthlyLoginBonusInfo.ReceivedLoginCountRewardDayList.Contains(loginCountRewardInfo.DayCount))
            {
                try
                {
                    var resp = await nm.SendRequest<ReceiveLoginCountBonusRequest, ReceiveLoginCountBonusResponse>(
                        new ReceiveLoginCountBonusRequest { ReceiveDayCount = loginCountRewardInfo.DayCount });

                    await _jobLogger.LogAsync(userId,
                        $"{Masters.TextResourceTable.Get("[LoginBonusCountFormat]", loginCountRewardInfo.DayCount, 30)}");
                    await LogUserItemsAsync(userId, resp.RewardItemList);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to claim the monthly login-count reward for user {UserId}, dayCount {DayCount}", userId,
                        loginCountRewardInfo.DayCount);
                }
            }
        }
    }

    /// <summary>
    /// Claim the limited-time login bonuses
    /// </summary>
    private async Task ClaimLimitedLoginBonusAsync(long userId, NetworkManager nm)
    {
        // Get the Mypage info to obtain the limited-time login bonus IDs
        GetMypageResponse mypageResponse;
        try
        {
            mypageResponse = await nm.SendRequest<GetMypageRequest, GetMypageResponse>(
                new GetMypageRequest { LanguageType = nm.LanguageType });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get the Mypage info for user {UserId}", userId);
            return;
        }

        // Anniversaries and the like often open several limited-time login bonuses at once, so claim every one (previously only the first)
        var limitedLoginBonusIds = (mypageResponse.MypageInfo?.MypageIconInfos ?? new())
            .Where(d => d.TransferDetailInfo?.TransferSpotType == TransferSpotType.LimitedLoginBonus)
            .Select(d => d.TransferDetailInfo.NumberInfo1)
            .Distinct()
            .ToList();

        foreach (var limitedLoginBonusId in limitedLoginBonusIds)
            await ClaimLimitedLoginBonusAsync(userId, nm, limitedLoginBonusId);
    }

    private async Task ClaimLimitedLoginBonusAsync(long userId, NetworkManager nm, long limitedLoginBonusId)
    {
        GetLimitedLoginBonusInfoResponse limitedLoginBonusInfo;
        try
        {
            limitedLoginBonusInfo =
                await nm.SendRequest<GetLimitedLoginBonusInfoRequest, GetLimitedLoginBonusInfoResponse>(
                    new GetLimitedLoginBonusInfoRequest { LimitedLoginBonusId = limitedLoginBonusId });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get the limited-time login bonus info for user {UserId}, limitedLoginBonusId {Id}", userId,
                limitedLoginBonusId);
            return;
        }

        var limitedLoginBonusMb = Masters.LimitedLoginBonusTable.GetById(limitedLoginBonusId);
        if (limitedLoginBonusMb == null)
        {
            _logger.LogWarning("LimitedLoginBonusMB not found for id {Id}", limitedLoginBonusId);
            return;
        }

        var name = Masters.TextResourceTable.Get(limitedLoginBonusMb.TitleTextKey);
        var loginBonusRewardListMb = Masters.LimitedLoginBonusRewardListTable.GetById(limitedLoginBonusId);

        if (loginBonusRewardListMb?.DailyRewardList == null) return;

        // Claim the daily limited-time login bonus
        foreach (var dailyLimitedLoginBonusItem in loginBonusRewardListMb.DailyRewardList)
        {
            if (limitedLoginBonusInfo.ReceivedDateList.Contains(dailyLimitedLoginBonusItem.Date)) continue;
            if (limitedLoginBonusInfo.TotalLoginCount < dailyLimitedLoginBonusItem.Date) continue;

            try
            {
                await _jobLogger.LogAsync(userId, name);
                var resp =
                    await nm.SendRequest<ReceiveDailyLimitedLoginBonusRequest, ReceiveDailyLimitedLoginBonusResponse>(
                        new ReceiveDailyLimitedLoginBonusRequest
                        {
                            LimitedLoginBonusId = limitedLoginBonusId,
                            ReceiveDate = dailyLimitedLoginBonusItem.Date
                        });
                await LogUserItemsAsync(userId, resp.RewardItemList);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to claim the limited-time login bonus for user {UserId}, date {Date}", userId,
                    dailyLimitedLoginBonusItem.Date);
            }
        }

        // Claim the special limited-time login bonus
        if (loginBonusRewardListMb.ExistSpecialReward &&
            limitedLoginBonusInfo.TotalLoginCount >= loginBonusRewardListMb.SpecialRewardItem.Date &&
            !limitedLoginBonusInfo.IsReceivedSpecialReward)
        {
            try
            {
                await _jobLogger.LogAsync(userId, name);
                var response =
                    await nm.SendRequest<ReceiveSpecialLimitedLoginBonusRequest,
                        ReceiveSpecialLimitedLoginBonusResponse>(
                        new ReceiveSpecialLimitedLoginBonusRequest { LimitedLoginBonusId = limitedLoginBonusId });
                await LogUserItemsAsync(userId, response.RewardItemList);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to claim the special limited-time login bonus for user {UserId}", userId);
            }
        }
    }

    /// <summary>
    /// Write the user's item list to the log
    /// </summary>
    private async Task LogUserItemsAsync(long userId, IEnumerable<IUserItem> userItems)
    {
        if (userItems == null) return;

        foreach (var userItem in userItems)
        {
            var itemName = ItemUtil.GetItemName(userItem.ItemType, userItem.ItemId);
            var itemRarity = ItemUtil.GetItemRarity(userItem.ItemType, userItem.ItemId);
            await _jobLogger.LogAsync(userId, $"  {itemName}({itemRarity}) × {userItem.ItemCount}");
        }
    }

    /// <summary>
    /// Write the user's character item list to the log
    /// </summary>
    private async Task LogUserItemsAsync(long userId, IEnumerable<IUserCharacterItem> userItems)
    {
        if (userItems == null) return;

        foreach (var userItem in userItems)
        {
            var item = userItem.Item;
            var itemName = ItemUtil.GetItemName(item.ItemType, item.ItemId);
            var itemRarity = ItemUtil.GetItemRarity(item.ItemType, item.ItemId);
            await _jobLogger.LogAsync(userId, $"  {itemName}({itemRarity}) × {item.ItemCount}");
        }
    }
}
