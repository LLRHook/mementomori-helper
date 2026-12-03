/**
 * Game asset manager - centralizes URL generation for icons, images and other assets
 *
 * Icon format notes:
 * - _l: 1024*1024 (large icon)
 * - _m: 256*256 (medium icon)
 * - _s: 128*128 (small icon)
 * - _w: 256*152 (wide icon)
 */

import { CharacterRarityFlags } from '@/api/generated/characterRarityFlags';
import { BASE_URL, BASE_URL_LOCAL } from '@/lib/asset-constants';
import OrtegaAtlasManager from '@/lib/atlas-manager';

/** Special avatar decode mask (63 ones, dropping the top sign bit) */
const SPECIAL_ICON_MASK = 0x7FFFFFFFFFFFFFFFn;

export type IconSize = 'l' | 'm' | 's' | 'w';

export interface IconOptions {
    size?: IconSize;
    fallback?: string;
}

/**
 * Character icon management
 */
export class CharacterIconManager {
    static readonly NEED_FRAME_DECORATION_FLAGS =
        CharacterRarityFlags.RPlus |
        CharacterRarityFlags.SRPlus |
        CharacterRarityFlags.SSRPlus |
        CharacterRarityFlags.URPlus;

    /**
     * Decode a special avatar ID
     * Large negative format: decode the special avatar ID using mask 0x7FFFFFFFFFFFFFFF
     * @param mainCharacterIconId MainCharacterIconId (may be a regular character ID or a special avatar code; string type preserves full precision)
     * @returns The decoded icon info
     */
    static decodeIconId(mainCharacterIconId: string | number): {
        isSpecialIcon: boolean;
        characterId: number;
        specialIconId?: number;
    } {
        // Convert to BigInt for processing
        const iconIdBigInt = BigInt(mainCharacterIconId);

        // A positive number is used directly as the character ID
        if (iconIdBigInt > 0) {
            return {
                isSpecialIcon: false,
                characterId: Number(iconIdBigInt)
            };
        }

        // Handle large negative numbers (special avatar codes)
        // Decode the special avatar ID using mask 0x7FFFFFFFFFFFFFFF
        const specialId = Number(iconIdBigInt & SPECIAL_ICON_MASK);

        return {
            isSpecialIcon: true,
            characterId: specialId, // temporary; look up SpecialIconItemMB for the actual character ID
            specialIconId: specialId
        };
    }

    /**
     * Get the character icon URL
     * @param characterId Character ID (number)
     * @param options Icon options
     * @returns The full icon URL
     */
    static getUrl(characterId: number, options: IconOptions = {}): string {
        const { size = 'm' } = options;
        const paddedId = characterId.toString().padStart(6, '0');
        return `${BASE_URL}/CharacterIcon/CHR_${paddedId}/CHR_${paddedId}_00_${size}.png`;
    }

    /**
     * Get the special avatar icon URL
     * Format: CHR_{characterId}_00_em_001.png (suffix is fixed at 001)
     * @param characterId Base character ID (from SpecialIconItemMB.characterId)
     * @returns The full icon URL
     */
    static getSpecialIconUrl(characterId: number): string {
        const paddedCharId = characterId.toString().padStart(6, '0');
        return `${BASE_URL}/CharacterIcon/CHR_${paddedCharId}/CHR_${paddedCharId}_00_em_001.png`;
    }

    /**
     * Get the character avatar URL (small size, suited for list display)
     */
    static getAvatarUrl(characterId: number): string {
        return this.getUrl(characterId, { size: 's' });
    }

    /**
     * Get the character card URL (medium size, suited for card display)
     */
    static getCardUrl(characterId: number): string {
        return this.getUrl(characterId, { size: 'm' });
    }

    /**
     * Get the character detail URL (large size, suited for detail pages)
     */
    static getDetailUrl(characterId: number): string {
        return this.getUrl(characterId, { size: 'l' });
    }

    /**
     * Get the character wide icon URL (256*152, suited for banners)
     */
    static getWideUrl(characterId: number): string {
        return this.getUrl(characterId, { size: 'w' });
    }

    /**
     * Get the character avatar background plate
     */
    static getFrameBackgroundUrl(): string {
        return OrtegaAtlasManager.getIconPlate();
    }

    /**
     * Get the character avatar frame
     */
    static getFrameUrl(rarity: CharacterRarityFlags): string {
        return OrtegaAtlasManager.getFrameCharacter(rarity);
    }

    /**
     * Get the frame decoration
     */
    static getDecorationUrl(rarity: CharacterRarityFlags): string | null {
        if ((CharacterIconManager.NEED_FRAME_DECORATION_FLAGS & rarity) !== rarity) {
            return null;
        }
        return OrtegaAtlasManager.getCharacterFrameDecoration(rarity);
    }

    /**
     * Get the character element icon
     */
    static getElementUrl(elementType?: number | null): string | null {
        if (elementType === undefined || elementType === null) return null;
        return OrtegaAtlasManager.getIconCharacterElement(elementType);
    }

    /**
     * Get the rarity filter
     */
    static getRarityFilter(rarity: CharacterRarityFlags): string {
        switch (rarity) {
            case CharacterRarityFlags.N:
                return 'url(#svgTintN)';
            case CharacterRarityFlags.R:
            case CharacterRarityFlags.RPlus:
                return 'url(#svgTintR)';
            case CharacterRarityFlags.SR:
            case CharacterRarityFlags.SRPlus:
                return 'url(#svgTintSR)';
            case CharacterRarityFlags.SSR:
            case CharacterRarityFlags.SSRPlus:
                return 'url(#svgTintSSR)';
            case CharacterRarityFlags.UR:
            case CharacterRarityFlags.URPlus:
                return 'url(#svgTintUR)';
            default:
                return 'none';
        }
    }

    /**
     * Get the rarity star count
     */
    static getRarityStarCount(rarity: CharacterRarityFlags): number {
        switch (rarity) {
            case CharacterRarityFlags.LRPlus:
                return 1;
            case CharacterRarityFlags.LRPlus2:
                return 2;
            case CharacterRarityFlags.LRPlus3:
                return 3;
            case CharacterRarityFlags.LRPlus4:
                return 4;
            case CharacterRarityFlags.LRPlus5:
                return 5;
            case CharacterRarityFlags.LRPlus6:
                return 1;
            case CharacterRarityFlags.LRPlus7:
                return 2;
            case CharacterRarityFlags.LRPlus8:
                return 3;
            case CharacterRarityFlags.LRPlus9:
                return 4;
            case CharacterRarityFlags.LRPlus10:
                return 5;
            default:
                return 0;
        }
    }

    /**
     * Get the rarity star icon
     */
    static getRarityStarIconUrl(rarity?: CharacterRarityFlags | null): string {
        if (rarity && rarity >= CharacterRarityFlags.LRPlus6) {
            return OrtegaAtlasManager.getSprite('icon_rarity_plus_star_2');
        }
        return OrtegaAtlasManager.getSprite('icon_rarity_plus_star_1');
    }
}

/**
 * Equipment icon management
 */
export class EquipmentIconManager {
    /**
     * Get the equipment icon URL
     * @param equipmentId Equipment ID
     */
    static getUrl(equipmentId: number): string {
        const paddedId = equipmentId.toString().padStart(6, '0');
        return `${BASE_URL}/Icon/Equipment/EQP_${paddedId}.png`;
    }
}

/**
 * Item icon management
 */
export class ItemIconManager {
    /**
     * Get the item icon URL
     * @param itemId Item ID
     */
    static getUrl(itemId: number): string {
        const paddedId = itemId.toString().padStart(4, '0');
        return `${BASE_URL}/Icon/Item/Item_${paddedId}.png`;
    }
}

/**
 * Relic (holy relic) icon management
 */
export class RelicIconManager {
    /**
     * Get the relic icon URL
     * @param relicId Relic ID
     * @param options Icon options
     */
    static getUrl(relicId: number, options: IconOptions = {}): string {
        const { size = 'm' } = options;
        const paddedId = relicId.toString().padStart(6, '0');
        return `${BASE_URL}/DungeonBattleRelicIcon/ITM_DungeonBattleRelic_${paddedId}/ITM_DungeonBattleRelic_${paddedId}_${size}.png`;
    }
}

/**
 * Gem icon management
 */
export class SphereIconManager {
    /**
     * Get the gem icon URL
     * @param categoryId Sphere category ID (2 digits)
     * @param sphereLv Sphere level (1-20+)
     * @returns Icon URL; the size suffix is chosen automatically by level
     *
     * URL format: SPH_{categoryId}{suffix}.png
     * - categoryId: 2-digit category ID
     * - suffix: chosen by level
     *   - Level 1-5: 01 (128*128)
     *   - Level 6-9: 02 (128*128)
     *   - Level 10+: 03 (128*128)
     *   - 00: extra-small icon (19*19)
     */
    static getUrl(categoryId: number, sphereLv?: number): string {
        let suffix: string;

        if (sphereLv === undefined) {
            // Default to medium size (level 1-5)
            suffix = '01';
        } else if (sphereLv >= 10) {
            suffix = '03';
        } else if (sphereLv >= 6) {
            suffix = '02';
        } else {
            suffix = '01';
        }

        const paddedCategoryId = categoryId.toString().padStart(2, '0');
        return `${BASE_URL_LOCAL}/Icon/Sphere/SPH_${paddedCategoryId}${suffix}.png`;
    }

    /**
     * Get the extra-small gem icon (19*19)
     */
    static getTinyUrl(categoryId: number): string {
        const paddedCategoryId = categoryId.toString().padStart(2, '0');
        return `${BASE_URL_LOCAL}/Icon/Sphere/SPH_${paddedCategoryId}00.png`;
    }
}

/**
 * Skill icon management
 */
export class SkillIconManager {
    /**
     * Get the skill icon URL (SKL format)
     * @param skillId Skill ID
     * @param options Icon options
     */
    static getUrl(skillId: number, options: IconOptions = {}): string {
        const { size = 'm' } = options;
        const paddedId = skillId.toString().padStart(6, '0');
        return `${BASE_URL}/SkillIcon/SKL_${paddedId}/SKL_${paddedId}_${size}.png`;
    }

    /**
     * Get the skill icon URL (CSK format, for effect group icons)
     * @param skillId Skill ID (e.g. 39003)
     * @returns Icon URL in CSK format (e.g. CSK_000039003.png)
     */
    static getCskUrl(skillId: number): string {
        const paddedId = skillId.toString().padStart(9, '0');
        return `${BASE_URL}/Icon/Skill/CSK_${paddedId}.png`;
    }
}

/**
 * Enemy icon management
 */
export class EnemyIconManager {
    /**
     * Get the enemy icon URL
     * @param enemyId Enemy ID
     */
    static getUrl(enemyId: number): string {
        const paddedId = enemyId.toString().padStart(6, '0');
        return `${BASE_URL_LOCAL}/Icon/Enemy/ENE_${paddedId}.png`;
    }
}

/**
 * MyPage icon management
 */
export class MyPageIconManager {
    /**
     * Get the MyPage icon URL
     * @param imageId Image ID
     */
    static getUrl(imageId: number): string {
        const paddedId = imageId.toString().padStart(6, '0');
        return `${BASE_URL}/Icon/MyPage/MYPAGE_ICON_${paddedId}.png`;
    }
}

/**
 * Unified asset manager entry point
 */
export const AssetManager = {
    character: CharacterIconManager,
    enemy: EnemyIconManager,
    equipment: EquipmentIconManager,
    item: ItemIconManager,
    relic: RelicIconManager,
    sphere: SphereIconManager,
    skill: SkillIconManager,
    myPage: MyPageIconManager,
} as const;

export default AssetManager;
