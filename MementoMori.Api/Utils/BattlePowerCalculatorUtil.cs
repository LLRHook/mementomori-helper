using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Ortega.Custom;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Calculators;
using MementoMori.Ortega.Share.Data.Battle;
using MementoMori.Ortega.Share.Data.Character;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Extensions;

namespace MementoMori.Api.Utils;

/// <summary>
/// Battle power calculation utility class
/// Migrated from MementoMori.Ortega.Common.Utils.BattlePowerCalculatorUtil
/// </summary>
public static class BattlePowerCalculatorUtil
{
    /// <summary>
    /// Get base battle power by character ID
    /// </summary>
    public static long GetCharacterBattlePower(long characterId)
    {
        var characterMb = Masters.CharacterTable.GetById(characterId);
        return BattlePowerCalculator.CalculateBattlePower(characterMb.InitialBattleParameter, characterMb.BaseParameterCoefficient);
    }

    /// <summary>
    /// Get total battle power by character ID list
    /// </summary>
    public static long GetCharacterBattlePower(List<long> characterIds)
    {
        long result = 0;
        foreach (var characterId in characterIds)
        {
            var characterMb = Masters.CharacterTable.GetById(characterId);
            result += BattlePowerCalculator.CalculateBattlePower(characterMb.InitialBattleParameter, characterMb.BaseParameterCoefficient);
        }

        return result;
    }

    /// <summary>
    /// Get battle power by user character GUID
    /// </summary>
    public static long GetUserCharacterBattlePower(NetworkManager nm, string userCharacterGuid, LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        var info = nm.UserSyncData.GetUserCharacterInfoByUserCharacterGuid(userCharacterGuid);
        if (info == null) return 0;
        return GetUserCharacterBattlePower(nm, info, lockEquipmentDeckType);
    }

    /// <summary>
    /// Get battle power from user character DTO info
    /// </summary>
    public static long GetUserCharacterBattlePower(NetworkManager nm, UserCharacterDtoInfo userCharacterDtoInfo, LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        var info = nm.UserSyncData.GetUserCharacterInfoByUserCharacterDtoInfo(userCharacterDtoInfo);
        return GetUserCharacterBattlePower(nm, info, lockEquipmentDeckType);
    }

    /// <summary>
    /// Get battle power from user character info
    /// </summary>
    public static long GetUserCharacterBattlePower(NetworkManager nm, UserCharacterInfo userCharacterInfo, LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        var (baseParameter, battleParameter) = CalcCharacterBattleParameter(nm, userCharacterInfo, lockEquipmentDeckType);
        var battlePower = BattlePowerCalculator.CalculateBattlePower(battleParameter, baseParameter);
        return battlePower;
    }

    /// <summary>
    /// Calculate character battle parameters
    /// </summary>
    public static ValueTuple<BaseParameter, BattleParameter> CalcCharacterBattleParameter(NetworkManager nm, string userCharacterGuid,
        LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        var syncData = nm.UserSyncData;
        var userCharacterDtoInfo = syncData.GetUserCharacterInfoByUserCharacterGuid(userCharacterGuid);
        return CalcCharacterBattleParameter(nm, userCharacterDtoInfo, lockEquipmentDeckType);
    }

    /// <summary>
    /// Calculate character battle parameters
    /// </summary>
    public static ValueTuple<BaseParameter, BattleParameter> CalcCharacterBattleParameter(NetworkManager nm, UserCharacterInfo userCharacterInfo,
        LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        var syncData = nm.UserSyncData;
        var rank = syncData.UserStatusDtoInfo.Rank;
        var userEquipmentDtoInfos = syncData.GetUserEquipmentDtoInfosByCharacterGuid(userCharacterInfo.Guid, lockEquipmentDeckType);
        var characterCollectionDtoInfos = syncData.UserCharacterCollectionDtoInfos();
        var characterCollectionParameterInfo = characterCollectionDtoInfos.CalcCharacterCollectionParameterInfo();
        var parameter = userCharacterInfo.CalcCharacterBattleParameter(userEquipmentDtoInfos, characterCollectionParameterInfo, rank);
        return parameter;
    }

    /// <summary>
    /// Get battle power of the user's deck
    /// </summary>
    public static long GetUserDeckBattlePower(NetworkManager nm, DeckUseContentType deckUseContentType)
    {
        var userDeckDtoInfo = nm.UserSyncData.UserDeckDtoInfos.FirstOrDefault(d => d.DeckUseContentType == deckUseContentType);
        if (userDeckDtoInfo == null) return 0;

        long totalPower = 0;
        foreach (var guid in userDeckDtoInfo.GetUserCharacterGuids())
        {
            totalPower += GetUserCharacterBattlePower(nm, guid);
        }
        return totalPower;
    }

    /// <summary>
    /// Get total battle power of a character list
    /// </summary>
    public static long GetUserCharactersBattlePower(NetworkManager nm, List<string> userCharacterGuids, LockEquipmentDeckType lockEquipmentDeckType = LockEquipmentDeckType.None)
    {
        long totalPower = 0;
        foreach (var guid in userCharacterGuids)
        {
            totalPower += GetUserCharacterBattlePower(nm, guid, lockEquipmentDeckType);
        }
        return totalPower;
    }
}
