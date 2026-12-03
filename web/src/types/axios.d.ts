import 'axios';

declare module 'axios' {
    export interface AxiosError {
        /**
         * Parsed Ortega API error info
         * Only present when the response contains errorCode
         */
        ortegaError?: {
            message: string;
            code: number;
            raw: unknown;
        };
    }
}
