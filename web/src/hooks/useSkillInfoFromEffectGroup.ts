import { useMasterStore } from '@/store/masterStore';
import { ActiveSkillMB } from '@/api/generated/activeSkillMB';
import { PassiveSkillMB } from '@/api/generated/passiveSkillMB';
import { EffectGroupMB } from '@/api/generated/effectGroupMB';
import { useTranslation } from '@/hooks/useTranslation';
import { useEffect, useState, useMemo } from 'react';
import { AssetManager } from '@/lib/asset-manager';

export interface SkillInfo {
    name: string;
    descriptionKey: string;
    iconUrl: string;
    isActiveSkill: boolean;
    isLoading: boolean;
}

/**
 * Convert an effect group ID to a skill ID
 * effectId: 3900300101 -> skillId: 39003 (take the first 5 digits)
 */
function effectGroupIdToSkillId(effectGroupId: number): number {
    return Math.floor(effectGroupId / 100000);
}

/**
 * Check whether it is an active skill
 * IDs ending in 1 or 2 are active skills
 */
function isActiveSkill(skillId: number): boolean {
    const lastDigit = skillId % 10;
    return lastDigit === 1 || lastDigit === 2;
}

/**
 * Get info for a single skill
 */
export function useSkillInfoFromEffectGroup(effectGroupId: number): SkillInfo {
    const getRecord = useMasterStore(state => state.getRecord);
    const { t } = useTranslation();
    
    const [info, setInfo] = useState<SkillInfo>({
        name: t('COMMON_SKILL_FALLBACK', [effectGroupId]),
        descriptionKey: '',
        iconUrl: '',
        isActiveSkill: false,
        isLoading: true
    });

    const skillId = useMemo(() => effectGroupIdToSkillId(effectGroupId), [effectGroupId]);
    const isActive = useMemo(() => isActiveSkill(skillId), [skillId]);

    useEffect(() => {
        let mounted = true;
        
        async function loadSkillInfo() {
            try {
                // Get EffectGroupMB to obtain the description key
                const effectGroupMB = await getRecord<EffectGroupMB>('EffectGroupTable', effectGroupId);
                const descriptionKey = effectGroupMB?.descriptionKey || '';
                
                if (isActive) {
                    const activeSkillMB = await getRecord<ActiveSkillMB>('ActiveSkillTable', skillId);
                    if (activeSkillMB && mounted) {
                        setInfo({
                            name: t(activeSkillMB.nameKey) || t('COMMON_SKILL_FALLBACK', [skillId]),
                            descriptionKey,
                            iconUrl: AssetManager.skill.getCskUrl(skillId),
                            isActiveSkill: true,
                            isLoading: false
                        });
                        return;
                    }
                } else {
                    const passiveSkillMB = await getRecord<PassiveSkillMB>('PassiveSkillTable', skillId);
                    if (passiveSkillMB && mounted) {
                        setInfo({
                            name: t(passiveSkillMB.nameKey) || t('COMMON_SKILL_FALLBACK', [skillId]),
                            descriptionKey,
                            iconUrl: AssetManager.skill.getCskUrl(skillId),
                            isActiveSkill: false,
                            isLoading: false
                        });
                        return;
                    }
                }
            } catch (e) {
                console.warn('Failed to load skill info for effectGroupId:', effectGroupId, e);
            }
            
            // Fallback
            if (mounted) {
                setInfo({
                    name: t('COMMON_SKILL_FALLBACK', [skillId]),
                    descriptionKey: '',
                    iconUrl: AssetManager.skill.getCskUrl(skillId),
                    isActiveSkill: isActive,
                    isLoading: false
                });
            }
        }
        
        loadSkillInfo();
        return () => { mounted = false; };
    }, [effectGroupId, skillId, isActive, getRecord, t]);

    return info;
}

/**
 * Get skill info in batch
 */
export function useSkillInfosFromEffectGroups(effectGroupIds: number[]): Map<number, SkillInfo> {
    const getRecord = useMasterStore(state => state.getRecord);
    const { t } = useTranslation();
    const [infos, setInfos] = useState<Map<number, SkillInfo>>(new Map());

    const skillData = useMemo(() => {
        return effectGroupIds.map(id => ({
            effectGroupId: id,
            skillId: effectGroupIdToSkillId(id),
            isActive: isActiveSkill(effectGroupIdToSkillId(id))
        }));
    }, [effectGroupIds]);

    useEffect(() => {
        let mounted = true;
        
        async function loadSkills() {
            const result = new Map<number, SkillInfo>();
            
            for (const data of skillData) {
                const { effectGroupId, skillId, isActive } = data;
                let skillName = t('COMMON_SKILL_FALLBACK', [skillId]);
                let descriptionKey = '';
                
                try {
                    // Get EffectGroupMB to obtain the description key
                    const effectGroupMB = await getRecord<EffectGroupMB>('EffectGroupTable', effectGroupId);
                    if (effectGroupMB) {
                        descriptionKey = effectGroupMB.descriptionKey;
                    }
                    
                    if (isActive) {
                        const activeSkillMB = await getRecord<ActiveSkillMB>('ActiveSkillTable', skillId);
                        if (activeSkillMB) {
                            skillName = t(activeSkillMB.nameKey) || skillName;
                        }
                    } else {
                        const passiveSkillMB = await getRecord<PassiveSkillMB>('PassiveSkillTable', skillId);
                        if (passiveSkillMB) {
                            skillName = t(passiveSkillMB.nameKey) || skillName;
                        }
                    }
                } catch (e) {
                    console.warn('Failed to load skill for effectGroupId:', effectGroupId, e);
                }
                
                result.set(effectGroupId, {
                    name: skillName,
                    descriptionKey,
                    iconUrl: AssetManager.skill.getCskUrl(skillId),
                    isActiveSkill: isActive,
                    isLoading: false
                });
            }
            
            if (mounted) {
                setInfos(result);
            }
        }
        
        loadSkills();
        return () => { mounted = false; };
    }, [skillData, getRecord, t]);

    return infos;
}
