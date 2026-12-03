import apiClient from './axios-client';
import type {
    AccountDto,
    AddAccountWithClientKeyRequest,
    AddAccountWithPasswordRequest,
    GetClientKeyResponse,
} from './generated';

/** Login request parameters */
export interface LoginRequest {
    userId: number;
    clientKey: string;
}

/** Login response */
export interface LoginResult {
    success: boolean;
    message: string;
}

export interface WorldInfo {
    worldId: number;
    playerId: number;
    name: string;
    playerRank: number;
    lastLoginTime: number;
    current: boolean;
}

export const accountApi = {
    /** This account's characters in each world */
    getWorlds: async (userId: number) => (await apiClient.get<WorldInfo[]>(`/api/auth/accounts/${userId}/worlds`)).data,
    /** Switch to a character in another world and log in again */
    switchWorld: async (userId: number, worldId: number) => (await apiClient.post(`/api/auth/accounts/${userId}/world/${worldId}`)).data,

    /**
     * Get all accounts
     */
    getAccounts: async (): Promise<AccountDto[]> => {
        const response = await apiClient.get<AccountDto[]>('/api/auth/accounts');
        return response.data;
    },

    /**
     * Add an account - method 1: using ClientKey
     */
    addAccountWithClientKey: async (
        request: AddAccountWithClientKeyRequest
    ): Promise<AccountDto> => {
        const response = await apiClient.post<AccountDto>(
            '/api/auth/accounts/with-clientkey',
            request
        );
        return response.data;
    },

    /**
     * Add an account - method 2: using a password (transfer code)
     */
    addAccountWithPassword: async (
        request: AddAccountWithPasswordRequest
    ): Promise<GetClientKeyResponse> => {
        const response = await apiClient.post<GetClientKeyResponse>(
            '/api/auth/accounts/with-password',
            request
        );
        return response.data;
    },

    /**
     * Delete an account
     */
    deleteAccount: async (userId: number): Promise<void> => {
        await apiClient.delete(`/api/auth/accounts/${userId}`);
    },

    /**
     * Log in to the game
     */
    login: async (request: LoginRequest): Promise<LoginResult> => {
        const response = await apiClient.post<LoginResult>(
            '/api/auth/login',
            request
        );
        return response.data;
    },
};
