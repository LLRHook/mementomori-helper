import axios from 'axios';
import { API_BASE } from '@/lib/base-path';

const baseURL = API_BASE;

export const apiClient = axios.create({
    baseURL,
    headers: {
        'Content-Type': 'application/json',
    },
    timeout: 30000, // 30 seconds
});

// Request interceptor
apiClient.interceptors.request.use(
    (config) => {
        // Auth tokens etc. can be added here
        return config;
    },
    (error) => {
        return Promise.reject(error);
    }
);

// Response interceptor
apiClient.interceptors.response.use(
    (response) => {
        return response;
    },
    (error) => {
        // Unified error handling
        if (error.response) {
            // The server returned an error status code
            console.error('API Error:', error.response.status, error.response.data);
        } else if (error.request) {
            // The request was sent but no response was received
            console.error('Network Error:', error.message);
        } else {
            // Other errors
            console.error('Error:', error.message);
        }
        return Promise.reject(error);
    }
);
