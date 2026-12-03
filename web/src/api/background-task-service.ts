import apiClient from './axios-client';
import { BackgroundTaskStatus } from './generated/backgroundTaskStatus';
import { StartAutoBossRequest } from './generated/startAutoBossRequest';
import { StartAutoTowerRequest } from './generated/startAutoTowerRequest';
import { TowerType } from './generated/towerType';

/**
 * Background task management service
 * Manages a user's long-running tasks (auto main-quest farming, auto tower climbing, etc.)
 */
export const backgroundTaskApi = {
    /**
     * Start the auto main-quest farming task
     * @param userId Account ID
     * @param targetQuestId Target quest ID (optional)
     */
    startAutoBoss: async (userId: number, targetQuestId?: number): Promise<void> => {
        const request = new StartAutoBossRequest();
        if (targetQuestId !== undefined) {
            request.targetQuestId = targetQuestId;
        }
        await apiClient.post(`/api/backgroundtask/${userId}/auto-boss/start`, request);
    },

    /**
     * Stop the auto main-quest farming task
     * @param userId Account ID
     */
    stopAutoBoss: async (userId: number): Promise<void> => {
        await apiClient.post(`/api/backgroundtask/${userId}/auto-boss/stop`);
    },

    /**
     * Start the auto tower-climbing task
     * @param userId Account ID
     * @param towerType Tower type
     * @param targetFloor Target floor (optional)
     */
    startAutoTower: async (userId: number, towerType: TowerType, targetFloor?: number): Promise<void> => {
        const request = new StartAutoTowerRequest();
        request.towerType = towerType;
        if (targetFloor !== undefined) {
            request.targetFloor = targetFloor;
        }
        await apiClient.post(`/api/backgroundtask/${userId}/auto-tower/start`, request);
    },

    /**
     * Stop the auto tower-climbing task
     * @param userId Account ID
     */
    stopAutoTower: async (userId: number): Promise<void> => {
        await apiClient.post(`/api/backgroundtask/${userId}/auto-tower/stop`);
    },

    /**
     * Get the background task status
     * @param userId Account ID
     */
    getStatus: async (userId: number): Promise<BackgroundTaskStatus> => {
        const response = await apiClient.get<BackgroundTaskStatus>(`/api/backgroundtask/${userId}/status`);
        return response.data;
    }
};

export default backgroundTaskApi;
