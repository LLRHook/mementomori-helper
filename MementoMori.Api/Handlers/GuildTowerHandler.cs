using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Guild;
using MementoMori.Ortega.Share.Data.ApiInterface.GuildTower;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Guild tower auto-battle handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class GuildTowerHandler : IGameActionHandler
{
    private readonly ILogger<GuildTowerHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    public string ActionName => Text.T("ActionGuildTower");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;
        var timeManager = context.TimeManager;

        await _jobLogger.LogAsync(userId, Text.T("GuildTowerChecking"));

        try
        {
            var guildTowerSettings = await _playerSettingService.GetGuildTowerSettingsAsync(userId);

            var guildTowerEventMb = Masters.GuildTowerEventTable.GetByInTime(timeManager.IsInTime);
            if (guildTowerEventMb == null)
            {
                await _jobLogger.LogAsync(userId, Text.T("GuildTowerNoEvent"));
                return;
            }

            // Get the guild ID
            var guildId = await nm.SendRequest<GetGuildIdRequest, GetGuildIdResponse>(new GetGuildIdRequest());
            if (guildId.GuildId == 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("GuildTowerNotJoined"));
                return;
            }

            var guildTowerInfo = await nm.SendRequest<GetGuildTowerInfoRequest, GetGuildTowerInfoResponse>(
                new GetGuildTowerInfoRequest());

            // Auto sign-up
            if (!guildTowerInfo.IsAlreadyEntryToday)
            {
                if (!guildTowerSettings.AutoEntry)
                {
                    await _jobLogger.LogAsync(userId, Text.T("GuildTowerAutoEntryDisabled"));
                    return;
                }

                // Sort by combat power and pick the top 20 characters
                var guids = nm.UserSyncData.UserCharacterDtoInfos
                    .Select(d => new { Dto = d, Power = BattlePowerCalculatorUtil.GetUserCharacterBattlePower(nm, d) })
                    .OrderByDescending(d => d.Power)
                    .Take(20)
                    .Select(d => d.Dto.Guid)
                    .ToList();

                await nm.SendRequest<EntryCharacterRequest, EntryCharacterResponse>(
                    new EntryCharacterRequest
                    {
                        CharacterGuidList = guids,
                        GuildTowerEntryType = GuildTowerEntryType.Entry,
                        IsContinueEntry = false
                    });

                await _jobLogger.LogAsync(userId, Text.T("GuildTowerEntered"));
                guildTowerInfo = await nm.SendRequest<GetGuildTowerInfoRequest, GetGuildTowerInfoResponse>(
                    new GetGuildTowerInfoRequest());
            }

            // Auto challenge
            if (guildTowerSettings.AutoChallenge)
            {
                var winCount = 0;
                while (guildTowerInfo.TodayWinCount < 3)
                {
                    var nextFloor = Masters.GuildTowerFloorTable.GetById(guildTowerInfo.CurrentFloorMBId);
                    if (nextFloor == null) break;

                    // Get the least-used class
                    var entryCharactersWithInfo = guildTowerInfo.GuildTowerEntryCharacterList
                        .Select(d => new
                        {
                            EntryChar = d,
                            CharInfo = nm.UserSyncData.GetUserCharacterInfoByUserCharacterGuid(d.CharacterGuid)
                        })
                        .Where(d => d.CharInfo != null)
                        .ToList();

                    var jobFlag = entryCharactersWithInfo
                        .GroupBy(d => Masters.CharacterTable.GetById(d.CharInfo.CharacterId).JobFlags)
                        .OrderBy(d => d.Sum(x => x.EntryChar.TodayUseCount))
                        .FirstOrDefault()?.Key ?? JobFlags.Warrior;

                    var guids = entryCharactersWithInfo
                        .Where(d => Masters.CharacterTable.GetById(d.CharInfo.CharacterId).JobFlags == jobFlag)
                        .Select(d => new { d.CharInfo, Power = BattlePowerCalculatorUtil.GetUserCharacterBattlePower(nm, d.CharInfo) })
                        .OrderByDescending(d => d.Power)
                        .Take(5)
                        .Select(d => d.CharInfo.Guid)
                        .ToList();

                    if (guids.Count == 0) break;

                    // Start trying from the highest difficulty
                    var isWin = false;
                    for (var i = nextFloor.SelectableDifficultyList.Count - 1; i >= 0 && !isWin; i--)
                    {
                        var retryCount = Math.Max(1, guildTowerSettings.AutoChallengeRetryCount);
                        retryCount = Math.Min(retryCount, 10); // limit the maximum number of retries

                        for (var j = 0; j < retryCount; j++)
                        {
                            try
                            {
                                var battleResponse = await nm.SendRequest<BattleRequest, BattleResponse>(
                                    new BattleRequest
                                    {
                                        CharacterGuidList = guids,
                                        Difficulty = nextFloor.SelectableDifficultyList[i],
                                        GuildTowerFloor = nextFloor.FloorCount
                                    });

                                if (battleResponse.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker())
                                {
                                    isWin = true;
                                    winCount++;
                                    break;
                                }
                            }
                            catch (NetworkManager.ApiErrorException ex) when (ex.Message.Contains("AlreadyClearFloor"))
                            {
                                isWin = true;
                                break;
                            }
                            catch
                            {
                                // Keep trying
                            }
                        }
                    }

                    guildTowerInfo = await nm.SendRequest<GetGuildTowerInfoRequest, GetGuildTowerInfoResponse>(
                        new GetGuildTowerInfoRequest());
                }

                await _jobLogger.LogAsync(userId, Text.T("GuildTowerChallengeDone", winCount));
            }

            // Claim the floor rewards
            if (guildTowerSettings.AutoReceiveReward)
            {
                guildTowerInfo = await nm.SendRequest<GetGuildTowerInfoRequest, GetGuildTowerInfoResponse>(
                    new GetGuildTowerInfoRequest());

                var notRewardedIds = Masters.GuildTowerFloorTable.GetListByEventId(guildTowerEventMb.EventNo)
                    .Where(d =>
                        d.Id < guildTowerInfo.CurrentFloorMBId &&
                        d.FloorRewardList != null &&
                        d.FloorRewardList.Count > 0 &&
                        !nm.UserSyncData.ReceivedGuildTowerFloorRewardIdList.Contains(d.Id))
                    .Select(d => d.Id)
                    .ToList();

                if (notRewardedIds.Count > 0)
                {
                    await nm.SendRequest<ReceiveFloorRewardRequest, ReceiveFloorRewardResponse>(
                        new ReceiveFloorRewardRequest { FloorRewardMBIdList = notRewardedIds });
                    await _jobLogger.LogAsync(userId, Text.T("GuildTowerFloorRewardsClaimed", notRewardedIds.Count));
                }
            }

            await _jobLogger.LogAsync(userId, Text.T("GuildTowerDone"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Guild tower handling failed for user {UserId}", userId);
        }
    }
}
