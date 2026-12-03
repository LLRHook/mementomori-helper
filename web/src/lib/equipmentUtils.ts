import type { UserEquipmentDtoInfo, EquipmentMB } from '@/api/generated';
import { EquipmentSlotType } from '@/api/generated/equipmentSlotType';
import { EquipmentRarityFlags } from '@/api/generated/equipmentRarityFlags';
import { BattleParameterType } from '@/api/generated/battleParameterType';

/**
 * Combined UI equipment type
 */
export interface UIEquipment extends UserEquipmentDtoInfo {
    master?: EquipmentMB;
    name: string;
    rarity: EquipmentRarityFlags;
    slotType: EquipmentSlotType;
    level: number;
    setName?: string;
    equippedByName?: string;
    power: number;
    sphereCategoryIds?: (number | undefined)[]; // categoryId of the sphere in each slot
}

/**
 * Get the color class name for a rarity
 */
export function getRarityColor(rarity: EquipmentRarityFlags): string {
    if (rarity >= EquipmentRarityFlags.LR) return 'bg-gradient-to-r from-orange-500 to-red-600';
    if (rarity >= EquipmentRarityFlags.UR) return 'bg-yellow-500';
    if (rarity >= EquipmentRarityFlags.SSR) return 'bg-purple-600';
    if (rarity >= EquipmentRarityFlags.SR) return 'bg-blue-600';
    if (rarity >= EquipmentRarityFlags.R) return 'bg-blue-400';
    if (rarity >= EquipmentRarityFlags.S) return 'bg-green-500';
    if (rarity >= EquipmentRarityFlags.A) return 'bg-gray-500';
    return 'bg-gray-400';
}

/**
 * Get the rarity name
 */
export function getRarityName(rarity: EquipmentRarityFlags): string {
    if (rarity >= EquipmentRarityFlags.LR) return 'LR';
    if (rarity >= EquipmentRarityFlags.UR) return 'UR';
    if (rarity >= EquipmentRarityFlags.SSR) return 'SSR';
    if (rarity >= EquipmentRarityFlags.SR) return 'SR';
    if (rarity >= EquipmentRarityFlags.R) return 'R';
    if (rarity >= EquipmentRarityFlags.S) return 'S';
    if (rarity >= EquipmentRarityFlags.A) return 'A';
    if (rarity >= EquipmentRarityFlags.B) return 'B';
    if (rarity >= EquipmentRarityFlags.C) return 'C';
    if (rarity >= EquipmentRarityFlags.D) return 'D';
    return 'None';
}

/**
 * Get the icon for an equipment slot
 */
export function getSlotIcon(slot: EquipmentSlotType): string {
    const icons: Record<number, string> = {
        [EquipmentSlotType.Weapon]: '⚔️',
        [EquipmentSlotType.Sub]: '💍',
        [EquipmentSlotType.Gauntlet]: '🧤',
        [EquipmentSlotType.Helmet]: '🪖',
        [EquipmentSlotType.Armor]: '🦺',
        [EquipmentSlotType.Shoes]: '👖',
    };
    return icons[slot] || '📦';
}

/**
 * Get the display name of an equipment slot
 */
export function getSlotName(slot: EquipmentSlotType): string {
    const names: Record<number, string> = {
        [EquipmentSlotType.Weapon]: '[EquipmentSlotTypeWeapon]',
        [EquipmentSlotType.Sub]: '[EquipmentSlotTypeSub]',
        [EquipmentSlotType.Gauntlet]: '[EquipmentSlotTypeGauntlet]',
        [EquipmentSlotType.Helmet]: '[EquipmentSlotTypeHelmet]',
        [EquipmentSlotType.Armor]: '[EquipmentSlotTypeArmor]',
        [EquipmentSlotType.Shoes]: '[EquipmentSlotTypeShoes]',
    };
    return names[slot] || 'AUTO_TOWER_UNKNOWN';
}

/**
 * Calculate the equipment's total combat power
 */
export function calculateEquipmentPower(equipment: UserEquipmentDtoInfo, master?: EquipmentMB): number {
    let power = 0;

    // 1. Base stat contribution (from Master)
    if (master?.battleParameterChangeInfo) {
        const param = master.battleParameterChangeInfo;
        const weight = getStatWeight(param.battleParameterType);
        power += (param.value || 0) * weight;
    }

    // 2. Additional stat contribution (from the four stats)
    power += (equipment.additionalParameterMuscle || 0) * 1.2;
    power += (equipment.additionalParameterEnergy || 0) * 1.2;
    power += (equipment.additionalParameterIntelligence || 0) * 1.2;
    power += (equipment.additionalParameterHealth || 0) * 1.2;

    // 3. Enhancement level bonus
    power += (equipment.reinforcementLv || 0) * 100;

    // 4. Sacred Treasure bonus
    power += (equipment.legendSacredTreasureLv || 0) * 50;
    power += (equipment.matchlessSacredTreasureLv || 0) * 50;

    // 5. Rarity multiplier
    const rarity = master?.rarityFlags || EquipmentRarityFlags.None;
    let multiplier = 1.0;
    if (rarity >= EquipmentRarityFlags.LR) multiplier = 2.5;
    else if (rarity >= EquipmentRarityFlags.UR) multiplier = 2.0;
    else if (rarity >= EquipmentRarityFlags.SSR) multiplier = 1.6;
    else if (rarity >= EquipmentRarityFlags.SR) multiplier = 1.3;

    return Math.floor(power * multiplier);
}

function getStatWeight(type: BattleParameterType): number {
    const weights: Partial<Record<BattleParameterType, number>> = {
        [BattleParameterType.Hp]: 0.2,
        [BattleParameterType.AttackPower]: 2.0,
        [BattleParameterType.Defense]: 1.5,
        [BattleParameterType.Speed]: 5.0,
        [BattleParameterType.Hit]: 2.0,
        [BattleParameterType.Avoidance]: 2.0,
        [BattleParameterType.Critical]: 2.5,
        [BattleParameterType.CriticalResist]: 2.0,
        [BattleParameterType.DefensePenetration]: 3.0,
    };
    return weights[type] || 1.0;
}

/**
 * Format an attribute name
 */
export function formatStatName(type: BattleParameterType): string {
    const names: Partial<Record<BattleParameterType, string>> = {
        [BattleParameterType.Hp]: '[BattleParameterTypeHp]',
        [BattleParameterType.AttackPower]: '[BattleParameterTypeAttackPower]',
        [BattleParameterType.Defense]: '[BattleParameterTypeDefense]',
        [BattleParameterType.Speed]: '[BattleParameterTypeSpeed]',
        [BattleParameterType.Hit]: '[BattleParameterTypeHit]',
        [BattleParameterType.Avoidance]: '[BattleParameterTypeAvoidance]',
        [BattleParameterType.Critical]: '[BattleParameterTypeCritical]',
        [BattleParameterType.CriticalResist]: '[BattleParameterTypeCriticalResist]',
        [BattleParameterType.DefensePenetration]: '[BattleParameterTypeDefensePenetration]',
        [BattleParameterType.HpDrain]: '[BattleParameterTypeHpDrain]',
        [BattleParameterType.DamageReflect]: '[BattleParameterTypeDamageReflect]',
    };
    return names[type] || `[BattleParameterType${BattleParameterType[type]}]`;
}

/**
 * Format an attribute value for display
 */
export function formatStatValue(type: BattleParameterType, value: number): string {
    const percentTypes = [
        BattleParameterType.Critical,
        BattleParameterType.CriticalResist,
        BattleParameterType.Hit,
        BattleParameterType.Avoidance,
        BattleParameterType.HpDrain,
        BattleParameterType.DamageReflect
    ];

    if (percentTypes.includes(type)) {
        return `+${(value / 100).toFixed(1)}%`;
    }

    return `+${value.toLocaleString()}`;
}

/**
 * Check whether the equipment can be enhanced
 */
export function canEnhance(equipment: UIEquipment): boolean {
    return (equipment.reinforcementLv || 0) < 100;
}

/**
 * Check whether the equipment can be refined
 */
export function canRefine(equipment: UIEquipment): boolean {
    const rarity = equipment.rarity || EquipmentRarityFlags.None;
    return rarity >= EquipmentRarityFlags.R;
}

/**
 * Check whether the equipment can be inherited
 */
export function canInherit(equipment: UIEquipment): boolean {
    return (
        (equipment.reinforcementLv || 0) > 0 ||
        (equipment.legendSacredTreasureLv || 0) > 0 ||
        (equipment.matchlessSacredTreasureLv || 0) > 0
    );
}

/**
 * Calculate the sphere slot usage rate
 */
export function getRuneSlotUsage(equipment: UserEquipmentDtoInfo): { used: number; total: number; percentage: number } {
    let used = 0;
    if (equipment.sphereId1) used++;
    if (equipment.sphereId2) used++;
    if (equipment.sphereId3) used++;
    if (equipment.sphereId4) used++;
    
    const total = equipment.sphereUnlockedCount || 0;
    const percentage = total > 0 ? Math.floor((used / total) * 100) : 0;
    return { used, total, percentage };
}

/**
 * Get the display color for the enhancement level
 */
export function getEnhanceLevelColor(enhanceLevel: number, maxLevel: number): string {
    const percentage = (enhanceLevel / maxLevel) * 100;

    if (percentage >= 90) return 'text-orange-500';
    if (percentage >= 70) return 'text-purple-500';
    if (percentage >= 50) return 'text-blue-500';
    if (percentage >= 30) return 'text-green-500';
    return 'text-gray-500';
}

/**
 * Sort the equipment list
 */
export function sortEquipment(
    equipment: UIEquipment[],
    sortBy: 'level' | 'rarity' | 'enhance' | 'power'
): UIEquipment[] {
    return [...equipment].sort((a, b) => {
        switch (sortBy) {
            case 'level':
                return b.level - a.level;
            case 'rarity':
                return b.rarity - a.rarity;
            case 'enhance':
                return (b.reinforcementLv || 0) - (a.reinforcementLv || 0);
            case 'power':
                return b.power - a.power;
            default:
                return 0;
        }
    });
}
