using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Data.Character;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Character rank-up handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class CharacterRankUpHandler : IGameActionHandler
{
    private readonly ILogger<CharacterRankUpHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    public string ActionName => Text.T("ActionCharacterRankUp");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("JobCheckingRankUp"));

        try
        {
            var autoJobSettings = await _playerSettingService.GetAutoJobSettingsAsync(userId);
            if (!autoJobSettings.AutoRankUpCharacter)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobRankUpDisabled"));
                return;
            }

            var rankUpCount = 0;

            // R card rank-up (needs 3 cards)
            rankUpCount += await RankUp(nm, CharacterRarityFlags.R, 3);

            // SR card rank-up (needs 2 cards)
            rankUpCount += await RankUp(nm, CharacterRarityFlags.SR, 2);

            if (rankUpCount > 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobRankUpDone", rankUpCount));
            }
            else
            {
                await _jobLogger.LogAsync(userId, Text.T("JobNoRankUp"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Character rank-up failed for user {UserId}", userId);
        }
    }

    private async Task<int> RankUp(NetworkManager nm, CharacterRarityFlags rarityFlags, int requiredCount)
    {
        var rankUpCount = 0;

        var characterGroups = nm.UserSyncData.UserCharacterDtoInfos
            .Where(d => (d.RarityFlags & rarityFlags) != 0)
            .GroupBy(d => d.CharacterId)
            .Where(g => g.Count() >= requiredCount)
            .ToList();

        foreach (var grouping in characterGroups)
        {
            var infos = grouping.OrderByDescending(d => d.Level).ToList();
            var main = infos.First();
            infos.RemoveAt(0);

            var materials = new List<MementoMori.Ortega.Share.Data.DtoInfo.UserCharacterDtoInfo>();
            var needCount = requiredCount - 1;

            while (needCount > 0 && infos.Count > 0)
            {
                var last = infos.Last();
                infos.Remove(last);
                materials.Add(last);
                needCount--;
            }

            if (materials.Count < requiredCount - 1) continue;

            try
            {
                await nm.SendRequest<RankUpRequest, RankUpResponse>(
                    new RankUpRequest
                    {
                        RankUpList = new List<CharacterRankUpMaterialInfo>
                        {
                            new()
                            {
                                TargetGuid = main.Guid,
                                MaterialGuid1 = materials[0].Guid,
                                MaterialGuid2 = materials.Count > 1 ? materials[1].Guid : null
                            }
                        }
                    });
                rankUpCount++;
            }
            catch (Exception)
            {
                // Carry on with the other characters
            }
        }

        return rankUpCount;
    }
}
