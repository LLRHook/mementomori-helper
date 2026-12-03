import apiClient from './axios-client';

export const settingsApi = {
    /**
     * Get all of a player's settings
     * @param userId Account ID
     */
    getAllSettings: async (userId: number): Promise<Record<string, unknown>> => {
        const response = await apiClient.get<Record<string, unknown>>(`/api/settings/${userId}`);
        return response.data;
    },

    /**
     * Get a specific settings sub-item of a player (e.g. autojob, shop, dungeonbattle)
     * @param userId Account ID
     * @param key Settings key name
     */
    getSetting: async <T>(userId: number, key: string): Promise<T> => {
        const response = await apiClient.get<T>(`/api/settings/${userId}/${key}`);
        return response.data;
    },

    /**
     * Save a specific settings sub-item of a player
     * @param userId Account ID
     * @param key Settings key name
     * @param value Settings value
     */
    saveSetting: async (userId: number, key: string, value: unknown): Promise<{ success: boolean }> => {
        const response = await apiClient.post<{ success: boolean }>(`/api/settings/${userId}/${key}`, value);
        return response.data;
    }
};
