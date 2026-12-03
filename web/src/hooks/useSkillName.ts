import { useMasterStore } from '@/store/masterStore';
import { useTranslation } from '@/hooks/useTranslation';
import { useEffect, useState } from 'react';
import { ActiveSkillMB } from '@/api/generated/activeSkillMB';
import { PassiveSkillMB } from '@/api/generated/passiveSkillMB';

/**
 * Get the active skill name
 */
export function useActiveSkillName(skillId: number | undefined) {
    const { t } = useTranslation();
    const getRecord = useMasterStore(state => state.getRecord);
    const [name, setName] = useState<string>('');
    const [isLoading, setIsLoading] = useState(false);

    useEffect(() => {
        if (!skillId) {
            setName('');
            return;
        }

        setIsLoading(true);
        getRecord<ActiveSkillMB>('ActiveSkillTable', skillId)
            .then(skill => {
                setName(skill ? t(skill.nameKey) : t('COMMON_SKILL_FALLBACK', [skillId]));
            })
            .catch(() => {
                setName(t('COMMON_SKILL_FALLBACK', [skillId]));
            })
            .finally(() => {
                setIsLoading(false);
            });
    }, [skillId, getRecord, t]);

    return { name: name || t('COMMON_SKILL_FALLBACK', [skillId]), isLoading };
}

/**
 * Get the passive skill name
 */
export function usePassiveSkillName(skillId: number | undefined) {
    const { t } = useTranslation();
    const getRecord = useMasterStore(state => state.getRecord);
    const [name, setName] = useState<string>('');
    const [isLoading, setIsLoading] = useState(false);

    useEffect(() => {
        if (!skillId) {
            setName('');
            return;
        }

        setIsLoading(true);
        getRecord<PassiveSkillMB>('PassiveSkillTable', skillId)
            .then(skill => {
                setName(skill ? t(skill.nameKey) : t('COMMON_PASSIVE_FALLBACK', [skillId]));
            })
            .catch(() => {
                setName(t('COMMON_PASSIVE_FALLBACK', [skillId]));
            })
            .finally(() => {
                setIsLoading(false);
            });
    }, [skillId, getRecord, t]);

    return { name: name || t('COMMON_PASSIVE_FALLBACK', [skillId]), isLoading };
}

/**
 * Get the skill name (active or passive)
 * @param skillId Skill ID
 * @param isPassive Whether it is a passive skill
 */
export function useSkillName(skillId: number | undefined, isPassive: boolean = false) {
    const activeResult = useActiveSkillName(!isPassive ? skillId : undefined);
    const passiveResult = usePassiveSkillName(isPassive ? skillId : undefined);

    return isPassive ? passiveResult : activeResult;
}
