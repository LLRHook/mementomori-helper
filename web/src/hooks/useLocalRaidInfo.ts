import { useState, useEffect, useCallback, useMemo } from 'react';
import { ortegaApi } from '@/api/ortega-client';
import { useMasterTable } from '@/hooks/useMasterData';
import { LocalRaidBannerMB } from '@/api/generated/localRaidBannerMB';
import { LocalRaidBonusScheduleMB } from '@/api/generated/localRaidBonusScheduleMB';
import { LocalRaidQuestInfo } from '@/api/generated/localRaidQuestInfo';
import { LocalRaidQuestGroupMB } from '@/api/generated/localRaidQuestGroupMB';
import { LocalRaidEnemyInfo } from '@/api/generated/localRaidEnemyInfo';
import { LocalRaidBattleLogInfo } from '@/api/generated/localRaidBattleLogInfo';
import { useTimeManager } from '@/hooks/useTimeManager';
import { useTranslation } from '@/hooks/useTranslation';
import { useAccountStore } from '@/store/accountStore';

/**
 * Local Raid info hook
 * Get Local Raid quests, enemies, rewards, etc.
 */
export function useLocalRaidInfo() {
    const { t } = useTranslation();
    const [loading, setLoading] = useState(true);
    const [questInfos, setQuestInfos] = useState<LocalRaidQuestInfo[]>([]);
    const [enemyInfos, setEnemyInfos] = useState<LocalRaidEnemyInfo[]>([]);
    const [openQuestIds, setOpenQuestIds] = useState<number[]>([]);
    const [eventQuestIds, setEventQuestIds] = useState<number[]>([]);
    const [clearCountDict, setClearCountDict] = useState<Record<number, number>>({});
    const [challengeCount, setChallengeCount] = useState(0);
    const getCurrentUserSyncData = useAccountStore((state) => state.getCurrentUserSyncData);
    const currentUserSyncData = getCurrentUserSyncData();
    const playerId = currentUserSyncData?.userStatusDtoInfo?.playerId ?? 0;
    const timeManager = useTimeManager();

    // Get Master data
    const { data: bannerTable, loading: bannerLoading } = useMasterTable<LocalRaidBannerMB>('LocalRaidBannerTable');
    const { data: bonusScheduleTable, loading: bonusLoading } = useMasterTable<LocalRaidBonusScheduleMB>('LocalRaidBonusScheduleTable');
    const { data: questGroupTable, loading: questGroupLoading } = useMasterTable<LocalRaidQuestGroupMB>('LocalRaidQuestGroupTable');

    // Get API data
    const fetchData = useCallback(async () => {
        try {
            setLoading(true);
            const response = await ortegaApi.localRaid.getLocalRaidInfo({});
            setQuestInfos(response.localRaidQuestInfos || []);
            setEnemyInfos(response.localRaidEnemyInfos || []);
            setOpenQuestIds(response.openLocalRaidQuestIds || []);
            setEventQuestIds(response.openEventLocalRaidQuestIds || []);
            setClearCountDict(response.clearCountDict || {});
            setChallengeCount(response.userSyncData?.localRaidChallengeCount || 0);
        } catch (error) {
            console.error('Failed to fetch local raid info:', error);
        } finally {
            setLoading(false);
        }
    }, []);

    useEffect(() => {
        fetchData();
    }, [fetchData]);

    // Remaining attempts (localRaidChallengeCount is the number of attempts left)
    const remainingCount = challengeCount;

    // Check whether we are currently in a bonus period
    const bonusTimeInfo = useMemo(() => {
        if (!bonusScheduleTable || bonusScheduleTable.length === 0) {
            return { inBonus: false, nextBonusTime: null, bonusRate: 0 };
        }

        const schedule = bonusScheduleTable[0];
        const now = new Date(timeManager.getServerNowMs());
        const currentTime = now.getHours() * 100 + now.getMinutes();
        const toHHMM = (timeValue: number) => Math.floor(timeValue / 100);

        for (const time of schedule.localRaidStartEndTimes) {
            const startTime = toHHMM(time.startTime);
            const endTime = toHHMM(time.endTime);
            if (currentTime >= startTime && currentTime <= endTime) {
                return {
                    inBonus: true,
                    nextBonusTime: null,
                    bonusRate: schedule.rewardBonusRate / 100
                };
            }
        }

        // Find the next bonus period
        let nextTime: number | null = null;
        for (const time of schedule.localRaidStartEndTimes) {
            const startTime = toHHMM(time.startTime);
            if (startTime > currentTime) {
                nextTime = startTime;
                break;
            }
        }
        // If none are left today, take the first one tomorrow
        if (nextTime === null && schedule.localRaidStartEndTimes.length > 0) {
            nextTime = toHHMM(schedule.localRaidStartEndTimes[0].startTime);
        }

        return {
            inBonus: false,
            nextBonusTime: nextTime,
            bonusRate: schedule.rewardBonusRate / 100
        };
    }, [bonusScheduleTable]);

    const bonusScheduleTimes = useMemo(() => {
        return bonusScheduleTable?.[0]?.localRaidStartEndTimes ?? [];
    }, [bonusScheduleTable]);

    const localRaidLevel = useMemo(() => {
        const worldCreateTimestamp = currentUserSyncData?.createWorldLocalTimeStamp;
        if (!questGroupTable || questGroupTable.length === 0 || !worldCreateTimestamp) {
            return null;
        }

        const nowMs = timeManager.getServerNowMs();
        const worldCreateMs = worldCreateTimestamp < 1_000_000_000_000
            ? worldCreateTimestamp * 1000
            : worldCreateTimestamp;
        const diffDays = Math.max(0, Math.floor((nowMs - worldCreateMs) / (1000 * 60 * 60 * 24)));

        let maxLevel: number | null = null;
        for (const group of questGroupTable) {
            if (group.overDayFromCreateWorldTime <= diffDays) {
                if (maxLevel === null || group.localRaidLevel > maxLevel) {
                    maxLevel = group.localRaidLevel;
                }
            }
        }

        return maxLevel;
    }, [currentUserSyncData?.createWorldLocalTimeStamp, questGroupTable, timeManager]);

    // Get the hall name
    const getTempleName = useCallback((bannerId: number): string => {
        const banner = bannerTable?.find(b => b.id === bannerId);
        return banner?.nameKey || t('LOCAL_RAID_TEMPLE_FALLBACK', [bannerId]);
    }, [bannerTable, t]);

    // Get enemy info
    const getEnemyInfo = useCallback((enemyId: number): LocalRaidEnemyInfo | undefined => {
        return enemyInfos.find(e => e.id === enemyId);
    }, [enemyInfos]);

    // Get a quest's enemy list
    const getQuestEnemies = useCallback((quest: LocalRaidQuestInfo): LocalRaidEnemyInfo[] => {
        return quest.localRaidEnemyIds
            .map(id => getEnemyInfo(id))
            .filter((e): e is LocalRaidEnemyInfo => e !== undefined);
    }, [getEnemyInfo]);

    // Check whether a quest has been cleared
    const isQuestCleared = useCallback((questId: number): boolean => {
        return (clearCountDict[questId] || 0) > 0;
    }, [clearCountDict]);

    return {
        loading: loading || bannerLoading || bonusLoading || questGroupLoading,
        questInfos,
        enemyInfos,
        openQuestIds,
        eventQuestIds,
        clearCountDict,
        remainingCount,
        challengeCount,
        bonusTimeInfo,
        bonusScheduleTimes,
        localRaidLevel,
        bannerTable,
        playerId,
        getTempleName,
        getEnemyInfo,
        getQuestEnemies,
        isQuestCleared,
        refresh: fetchData
    };
}

/**
 * Local Raid battle record hook
 */
export function useLocalRaidBattleLogs() {
    const [logs, setLogs] = useState<LocalRaidBattleLogInfo[]>([]);
    const [loading, setLoading] = useState(true);

    const fetchLogs = useCallback(async () => {
        try {
            setLoading(true);
            const response = await ortegaApi.localRaid.getLocalRaidBattleLogs({});
            setLogs(response.localRaidBattleLogInfoList || []);
        } catch (error) {
            console.error('Failed to fetch battle logs:', error);
        } finally {
            setLoading(false);
        }
    }, []);

    useEffect(() => {
        fetchLogs();
    }, [fetchLogs]);

    return { logs, loading, refresh: fetchLogs };
}
