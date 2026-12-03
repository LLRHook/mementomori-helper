import apiClient from './axios-client';
import { useAccountStore } from '@/store/accountStore';
import type { UserSyncData } from '@/api/generated/userSyncData';

import type { OrtegaRpcMap } from './ortega-rpc-manifest';

/**
 * Strongly typed JSON-RPC client base class
 */
export const rpcClient = {
    /**
     * Call the Ortega API
     * @param uri Route address
     * @param request Request payload
     * @returns Response data
     */
    async call<TResponse>(
        uri: string,
        request: unknown
    ): Promise<TResponse> {
        const [category, action] = uri.split('/');

        // Keep the current API proxy format: /api/ortega/{category}/{action}
        // If the backend switches to a true single-entry JSON-RPC, only the URL and Body structure here need to change
        const response = await apiClient.post<TResponse>(
            `/api/ortega/${category.trim()}/${action.trim()}`,
            request
        );

        const data = response.data as TResponse;
        const userSyncData = (data as { userSyncData?: UserSyncData | null }).userSyncData;
        if (userSyncData) {
            const currentAccountId = useAccountStore.getState().currentAccountId;
            if (currentAccountId) {
                useAccountStore.getState().mergeUserSyncData(currentAccountId, userSyncData);
            }
        }

        return data;
    },

    /**
     * Batch calls (core advantage of JSON-RPC)
     * Once the backend supports it, multiple requests can be merged here into a single POST /api/rpc array
     */
    async batch(requests: { [K in keyof OrtegaRpcMap]?: OrtegaRpcMap[K]['request'] }) {
        console.warn('Batch mode requires backend support for /api/rpc', requests);
    }
};

export default rpcClient;
