import apiClient from './axios-client';
import { AutoJobModel } from './generated/autoJobModel';
import { JobStatusDto } from './generated/jobStatusDto';
import { TriggerJobRequest } from './generated/triggerJobRequest';

/**
 * Scheduled job management service
 */
export interface PauseState {
    paused: boolean;
    until: string | null;
}

export const jobsApi = {
    /** Runs one action now and waits for it (Cave or inheritance can take minutes, so no timeout). */
    runAction: async (userId: number, actionKey: string) => {
        await apiClient.post(`/api/jobs/${userId}/action/${actionKey}`, null, { timeout: 0 });
    },
    getPause: async (userId: number) => (await apiClient.get<PauseState>(`/api/jobs/${userId}/pause`)).data,
    /** hours null = paused until manually resumed */
    pause: async (userId: number, hours: number | null) => {
        await apiClient.post(`/api/jobs/${userId}/pause`, { hours });
    },
    resume: async (userId: number) => {
        await apiClient.delete(`/api/jobs/${userId}/pause`);
    },

    /**
     * Get the status of all of an account's jobs
     * @param userId Account ID
     */
    getStatus: async (userId: number): Promise<JobStatusDto[]> => {
        const response = await apiClient.get<JobStatusDto[]>(`/api/jobs/${userId}/status`);
        return response.data;
    },

    /**
     * Get an account's automation config
     * @param userId Account ID
     */
    getConfig: async (userId: number): Promise<AutoJobModel> => {
        const response = await apiClient.get<AutoJobModel>(`/api/jobs/${userId}/config`);
        return response.data;
    },

    /**
     * Update an account's automation config and refresh its jobs
     * @param userId Account ID
     * @param config Config object
     */
    updateConfig: async (userId: number, config: AutoJobModel): Promise<void> => {
        await apiClient.post(`/api/jobs/${userId}/config`, config);
    },

    /**
     * Trigger a job immediately
     * @param userId Account ID
     * @param jobType Job type name
     */
    triggerJob: async (userId: number, jobType: string): Promise<void> => {
        const request: TriggerJobRequest = { jobType };
        await apiClient.post(`/api/jobs/${userId}/trigger`, request);
    }
};

export default jobsApi;
