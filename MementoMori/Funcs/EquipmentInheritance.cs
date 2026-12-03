using MementoMori.Exceptions;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Equipment;
using MementoMori.Ortega.Share.Master.Data;

// ReSharper disable PossibleMultipleEnumeration

namespace MementoMori.Funcs;

public partial class MementoMoriFuncs
{
    /// <summary>
    ///     Matchless Sacred Treasure inheritance
    /// </summary>
    public async Task AutoEquipmentMatchlessInheritance()
    {
        await ExecuteQuickAction(async (log, token) =>
        {
            while (!token.IsCancellationRequested)
            {
                // Batch refinement
                var equipments = UserSyncData.UserEquipmentDtoInfos.Select(d => new
                {
                    Equipment = d, EquipmentMB = EquipmentTable.GetById(d.EquipmentId)
                });

                // Find all equipment that is rarity S, Matchless Sacred Treasure and not equipped
                var sEquipments = equipments.Where(d =>
                        d.Equipment.CharacterGuid == "" && // Not equipped
                        d.Equipment.MatchlessSacredTreasureLv == 1 && // Matchless Sacred Treasure level is 1
                        (d.EquipmentMB.RarityFlags & EquipmentRarityFlags.S) != 0 // Rarity is S
                ).ToList();

                if (sEquipments.Count == 0)
                {
                    log(TextResourceTable.Get("[ItemBoxButtonBulkCasting]"));

                    try
                    {
                        await GetResponse<CastManyRequest, CastManyResponse>(new CastManyRequest
                        {
                            RarityFlags = EquipmentRarityFlags.S | EquipmentRarityFlags.A | EquipmentRarityFlags.B |
                                          EquipmentRarityFlags.C
                        });
                    }
                    catch (ApiErrorException e) when (e.ErrorCode == ErrorCode.EquipmentMissingEquipment)
                    {
                        // No more equipment can be refined
                        log(ResourceStrings.NothingToSmelt);
                        break;
                    }

                    sEquipments = equipments.Where(d =>
                            d.Equipment.CharacterGuid == "" && // Not equipped
                            d.Equipment.MatchlessSacredTreasureLv == 1 && // Matchless Sacred Treasure level is 1
                            (d.EquipmentMB.RarityFlags & EquipmentRarityFlags.S) != 0 // Rarity is S
                    ).ToList();
                }

                // Group by equipment slot
                foreach (var grouping in sEquipments.GroupBy(d => d.EquipmentMB.SlotType))
                {
                    // Rank D equipment that can currently accept inheritance
                    var currentTypeEquips = equipments.Where(d =>
                    {
                        return (d.EquipmentMB.RarityFlags & EquipmentRarityFlags.D) != 0 &&
                               d.EquipmentMB.EquipmentLv != 1 &&
                               d.EquipmentMB.SlotType == grouping.Key &&
                               d.Equipment.LegendSacredTreasureLv == 0 &&
                               d.Equipment.MatchlessSacredTreasureLv == 0;
                    });
                    var processedDEquips = new List<UserItemDtoInfo>();

                    // How much equipment is still missing
                    var needMoreCount = grouping.Count() - currentTypeEquips.Count();
                    var slotType = grouping.Key;
                    if (needMoreCount > 0) await GetInheritatableEquipments(slotType, needMoreCount, log, processedDEquips);

                    // Inherit            
                    foreach (var x1 in grouping)
                    {
                        var mb = x1.EquipmentMB;
                        var info = x1.Equipment;
                        await InheritantEquipment(mb, info, log);
                    }
                }
            }
        });
    }

    private async Task GetInheritatableEquipments(EquipmentSlotType slotType, int needMoreCount, Action<string> log, List<UserItemDtoInfo> processedDEquips)
    {
        // Find unsealed equipment items
        var equipItems = UserSyncData.UserItemDtoInfo.Where(d =>
        {
            if (d.ItemType != ItemType.Equipment) return false;
            var equipmentMb = EquipmentTable.GetById(d.ItemId);
            if (equipmentMb.EquipmentLv == 1) return false;
            if (equipmentMb.SlotType != slotType) return false;
            if ((equipmentMb.RarityFlags & EquipmentRarityFlags.D) == 0) return false;
            return true;
        }).ToList();
        foreach (var equipItem in equipItems)
        {
            if (needMoreCount <= 0) break;

            for (var i = 0; i < equipItem.ItemCount; i++)
            {
                if (needMoreCount <= 0) break;
                var equipmentMb = EquipmentTable.GetById(equipItem.ItemId);
                log($"{ResourceStrings.FindEquipmentCharacter} {equipmentMb.Memo}");
                // Find a character that can equip it
                var userCharacterDtoInfo = UserSyncData.UserCharacterDtoInfos.Where(d =>
                {
                    var characterMb = CharacterTable.GetById(d.CharacterId);
                    if ((characterMb.JobFlags & equipmentMb.EquippedJobFlags) == 0) return false; // Job required by the equipment

                    if (d.Level >= equipmentMb.EquipmentLv) return true; // Equipment level

                    if (UserSyncData.UserLevelLinkMemberDtoInfos.Exists(x =>
                            d.Guid == x.UserCharacterGuid)
                        && UserSyncData.UserLevelLinkDtoInfo.PartyLevel >=
                        equipmentMb.EquipmentLv) // The character is in the level link and the level link is higher than the equipment level
                        return true;

                    return false;
                }).First();


                // Get the character's equipment in a given slot; there may be none
                var replacedEquip = UserSyncData.UserEquipmentDtoInfos.Where(d =>
                {
                    var byId = EquipmentTable.GetById(d.EquipmentId);
                    return d.CharacterGuid == userCharacterDtoInfo.Guid &&
                           byId.SlotType == equipmentMb.SlotType;
                }).FirstOrDefault();

                // Replace equipment
                await GetResponse<ChangeEquipmentRequest, ChangeEquipmentResponse>(
                    new ChangeEquipmentRequest
                    {
                        UserCharacterGuid = userCharacterDtoInfo.Guid,
                        EquipmentChangeInfos = new List<EquipmentChangeInfo>
                        {
                            new()
                            {
                                EquipmentId = equipItem.ItemId,
                                EquipmentSlotType = equipmentMb.SlotType,
                                IsInherit = false
                            }
                        }
                    });

                // Restore equipment
                if (replacedEquip == null)
                {
                    await GetResponse<RemoveEquipmentRequest, RemoveEquipmentResponse>(new RemoveEquipmentRequest
                    {
                        EquipmentSlotTypes = new List<EquipmentSlotType> {equipmentMb.SlotType},
                        UserCharacterGuid = userCharacterDtoInfo.Guid
                    });
                }
                else
                {
                    await GetResponse<ChangeEquipmentRequest, ChangeEquipmentResponse>(
                        new ChangeEquipmentRequest
                        {
                            UserCharacterGuid = userCharacterDtoInfo.Guid,
                            EquipmentChangeInfos = new List<EquipmentChangeInfo>
                            {
                                new()
                                {
                                    EquipmentGuid = replacedEquip.Guid,
                                    EquipmentId = replacedEquip.EquipmentId,
                                    EquipmentSlotType = equipmentMb.SlotType,
                                    IsInherit = false
                                }
                            }
                        });
                }

                needMoreCount--;
                processedDEquips.Add(equipItem);
            }
        }
    }

    /// <summary>
    ///     Legend Sacred Treasure inheritance
    /// </summary>
    public async Task AutoEquipmentLegendInheritance()
    {
        await ExecuteQuickAction(async (log, token) =>
        {
            while (!token.IsCancellationRequested)
            {
                var usersyncData = await UserGetUserData();
                // Find all equipment that is rarity S, Matchless Sacred Treasure and not equipped
                var equipments = usersyncData.UserSyncData.UserEquipmentDtoInfos.Select(d => new
                {
                    Equipment = d, EquipmentMB = EquipmentTable.GetById(d.EquipmentId)
                });
                var sEquipments = equipments.Where(d =>
                        d.Equipment.CharacterGuid == "" && // Not equipped
                        d.Equipment.LegendSacredTreasureLv == 1 && // Legend Sacred Treasure level is 1
                        (d.EquipmentMB.RarityFlags & EquipmentRarityFlags.S) != 0 // Rarity is S
                ).ToList();

                if (sEquipments.Count == 0)
                {
                    log(ResourceStrings.NoLegendEquip);
                    break;
                }

                // Group by equipment slot
                foreach (var grouping in sEquipments.GroupBy(d => d.EquipmentMB.SlotType))
                {
                    // Rank D equipment that can currently accept inheritance
                    var currentTypeEquips = equipments.Where(d =>
                    {
                        return (d.EquipmentMB.RarityFlags & EquipmentRarityFlags.D) != 0 &&
                               d.EquipmentMB.EquipmentLv != 1 &&
                               d.EquipmentMB.SlotType == grouping.Key &&
                               d.Equipment.LegendSacredTreasureLv == 0 &&
                               d.Equipment.MatchlessSacredTreasureLv == 0;
                    });
                    var processedDEquips = new List<UserItemDtoInfo>();

                    // How much equipment is still missing
                    var needMoreCount = grouping.Count() - currentTypeEquips.Count();
                    if (needMoreCount > 0) await GetInheritatableEquipments(grouping.Key, needMoreCount, log, processedDEquips);

                    // Inherit            
                    foreach (var x1 in grouping)
                    {
                        var mb = x1.EquipmentMB;
                        var info = x1.Equipment;
                        await InheritantEquipment(mb, info, log);
                    }
                }
            }
        });
    }

    private async Task InheritantEquipment(EquipmentMB mb, UserEquipmentDtoInfo info, Action<string> log)
    {
        // Sync data
        await UserGetUserData();

        var userEquipmentDtoInfo = UserSyncData.UserEquipmentDtoInfos.Where(d =>
        {
            var equipmentMb = EquipmentTable.GetById(d.EquipmentId);
            if (d.LegendSacredTreasureLv == 0 // Equipment not yet inherited
                && d.MatchlessSacredTreasureLv == 0
                && equipmentMb.EquipmentLv != 1
                && equipmentMb.SlotType == mb.SlotType // Same slot 
                && (equipmentMb.RarityFlags & EquipmentRarityFlags.D) != 0 // Rarity is D
               )
                return true;

            return false;
        }).FirstOrDefault();

        if (userEquipmentDtoInfo != null)
        {
            await GetResponse<InheritanceEquipmentRequest, InheritanceEquipmentResponse>(
                new InheritanceEquipmentRequest
                {
                    InheritanceEquipmentGuid = userEquipmentDtoInfo.Guid,
                    SourceEquipmentGuid = info.Guid
                });
            log($"{TextResourceTable.Get("[EquipmentInheritanceButton]")}{ResourceStrings.Finished} {mb.Memo}=>{EquipmentTable.GetById(userEquipmentDtoInfo.EquipmentId).Memo}");
        }
        else
            log(ResourceStrings.NoInheritableDRarityEquip);
    }
}