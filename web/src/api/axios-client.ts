import axios from 'axios';
import { useAccountStore } from '@/store/accountStore';
import { parseOrtegaError } from '@/lib/errorHandler';
import { API_BASE, BASE_PATH } from '@/lib/base-path';

const apiClient = axios.create({
    baseURL: API_BASE,
    timeout: 30000,
    headers: {
        'Content-Type': 'application/json',
    },
});

// Request interceptor
apiClient.interceptors.request.use(
    (config) => {
        // Prefer getting userId from the request data (e.g. a login request)
        let userId: string | null = null;
        
        if (config.data) {
            try {
                // Handle the case where it may be a JSON string or an object
                const data = typeof config.data === 'string' ? JSON.parse(config.data) : config.data;
                if (data && data.userId) {
                    userId = data.userId.toString();
                }
            } catch {
                // Ignore parse errors
            }
        }
        
        // If it is not in the request data, get the current account ID from the store
        if (!userId) {
            const currentAccountId = useAccountStore.getState().currentAccountId;
            if (currentAccountId) {
                userId = currentAccountId.toString();
            }
        }

        if (userId) {
            config.headers['X-User-Id'] = userId;
        }

        // Keep existing auth token logic (if needed)
        const token = localStorage.getItem('auth_token');
        if (token) {
            config.headers.Authorization = `Bearer ${token}`;
        }
        return config;
    },
    (error) => {
        return Promise.reject(error);
    }
);

// Response interceptor
apiClient.interceptors.response.use(
    (response) => response,
    (error) => {
        // Handle 401 - redirect to account management page
        if (error.response?.status === 401) {
            // Clear current account
            useAccountStore.getState().setCurrentAccount(null);
            // Redirect to accounts page if not already there
            const accountsPath = `${BASE_PATH}/accounts`;
            if (!window.location.pathname.startsWith(accountsPath)) {
                window.location.href = accountsPath;
            }
        }

        // Parse the Ortega API error
        if (error.response?.data?.errorCode !== undefined) {
            const parsedError = parseOrtegaError(error);
            // Attach the parsed error info to the error object
            error.ortegaError = parsedError;
        }

        return Promise.reject(error);
    }
);

export default apiClient;
