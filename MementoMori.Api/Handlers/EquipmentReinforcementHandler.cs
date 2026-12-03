using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Equipment reinforcement handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class EquipmentReinforcementHandler : IGameActionHandler
{
    private readonly ILogger<EquipmentReinforcementHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    public string ActionName => Text.T("ActionEquipmentReinforce");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("JobCheckingEquipmentReinforce"));

        try
        {
            // Find the equipped equipment with the lowest reinforcement level
            var equipmentDtoInfo = nm.UserSyncData.UserEquipmentDtoInfos
                .Where(d => !string.IsNullOrEmpty(d.CharacterGuid))
                .OrderBy(d => d.ReinforcementLv)
                .FirstOrDefault(d => Masters.EquipmentTable.GetById(d.EquipmentId).EquipmentLv > d.ReinforcementLv);

            if (equipmentDtoInfo != null)
            {
                var response = await nm.SendRequest<ReinforcementRequest, ReinforcementResponse>(
                    new ReinforcementRequest { EquipmentGuid = equipmentDtoInfo.Guid, NumberOfTimes = 1 });
                await _jobLogger.LogAsync(userId, Text.T("JobEquipmentReinforceDone"));
            }
            else
            {
                await _jobLogger.LogAsync(userId, Text.T("JobNoEquipmentToReinforce"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Equipment reinforcement failed for user {UserId}", userId);
        }
    }
}
