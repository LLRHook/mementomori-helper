import { MissionStatusType, MissionInfo, UserMissionDtoInfo } from '@/api/generated';
import { UIStoreMission } from './MissionRow';

/**
 * Mission status priority sort
 * Claimable (0) > In progress (1) > Locked (2) > Claimed (3)
 */
export function getMissionStatusPriority(status: MissionStatusType): number {
    if (status === MissionStatusType.NotReceived) return 0;
    if (status === MissionStatusType.Progress) return 1;
    if (status === MissionStatusType.Locked) return 2;
    if (status === MissionStatusType.Received) return 3;
    return 4;
}

/**
 * Parses a UIStoreMission list out of MissionInfo.
 *
 * Within each dto's missionStatusHistory, one status can hold multiple IDs,
 * representing a chain of consecutively advancing missions (e.g. 1989→1990→1991→1992 are all completed and awaiting claim).
 * Handling strategy:
 *  - NotReceived: expand all -- each can be claimed individually, none may be dropped
 *  - Progress: take only the chain tail (the last one) -- the one currently in progress
 *  - Locked: take only the chain head (the first one) -- show only the next one to unlock
 *  - Received: skip -- already done, no need to show
 *
 * @param groupInfo Mission group info (from missionInfoDict)
 * @param sort Whether to sort by priority (claimable > in progress > locked > claimed), default false
 */
export function mapMissionsFromGroupInfo(
    groupInfo: MissionInfo | undefined,
    sort = false
): UIStoreMission[] {
    if (!groupInfo?.userMissionDtoInfoDict) return [];

    const missions: UIStoreMission[] = [];

    Object.values(groupInfo.userMissionDtoInfoDict).forEach((dtoList) => {
        if (!dtoList) return;
        (dtoList as UserMissionDtoInfo[]).forEach((dto) => {
            const history = dto.missionStatusHistory as Record<string | number, number[]>;
            if (!history) return;

            // Compatible with both numeric and string keys (the server may return either format)
            const getList = (type: MissionStatusType): number[] =>
                (history[type] as number[]) || (history[MissionStatusType[type]] as number[]) || [];

            const push = (id: number, status: MissionStatusType) =>
                missions.push({
                    id,
                    missionType: dto.missionType,
                    status,
                    progress: dto.progressCount
                });

            // 1. NotReceived -- expand all; each must be claimed individually
            getList(MissionStatusType.NotReceived).forEach(id =>
                push(id, MissionStatusType.NotReceived)
            );

            // 2. Progress -- take only the chain tail (the one currently in progress)
            const progressList = getList(MissionStatusType.Progress);
            if (progressList.length > 0) {
                push(progressList[progressList.length - 1], MissionStatusType.Progress);
            }

            // 3. Locked -- take only the chain head (the next one to unlock)
            const lockedList = getList(MissionStatusType.Locked);
            if (lockedList.length > 0) {
                push(lockedList[0], MissionStatusType.Locked);
            }

            // 4. Received -- skip; already done, no need to show
        });
    });

    if (sort) {
        missions.sort((a, b) => {
            const diff = getMissionStatusPriority(a.status) - getMissionStatusPriority(b.status);
            return diff !== 0 ? diff : a.id - b.id;
        });
    }

    return missions;
}
