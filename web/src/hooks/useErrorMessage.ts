import { useCallback } from 'react';
import { useTranslation } from './useTranslation';
import { ErrorCode } from '@/api/generated/errorCode';

interface OrtegaApiError {
    error: string;
    errorCode: number;
    category: string;
    ortegaAction: string;
}

/**
 * Get the error message stringKey from an errorCode
 */
function getErrorMessageKey(errorCode: number): string {
    return `[ErrorMessage${errorCode}]`;
}

/**
 * Get the enum name for an error code
 * @param errorCode The error code number
 * @returns The enum name, or undefined
 */
export function getErrorCodeName(errorCode: number): string | undefined {
    return ErrorCode[errorCode];
}

/**
 * Hook for getting error messages
 */
export function useErrorMessage() {
    const { t, loading } = useTranslation();

    /**
     * Get the error message text from an errorCode
     */
    const getErrorMessage = useCallback((errorCode: number): string | null => {
        const key = getErrorMessageKey(errorCode);
        const message = t(key);
        // If the translation returns the key itself, no matching message was found
        return message === key ? null : message;
    }, [t]);

    /**
     * Parse an Ortega API error and return a friendly error message
     */
    const parseOrtegaError = useCallback((error: unknown): { message: string; code: number } => {
        // Default error message
        let message = t('ERROR_GENERIC_RETRY');
        let code = 0;

        if (error && typeof error === 'object') {
            const err = error as Partial<OrtegaApiError>;

            if (err.errorCode !== undefined) {
                code = err.errorCode;
                // Try to get the error message from the translation resources
                const resourceMessage = getErrorMessage(code);
                if (resourceMessage) {
                    message = resourceMessage;
                } else {
                    // Fall back to the enum name
                    const codeName = getErrorCodeName(code);
                    message = codeName || t('ERROR_UNKNOWN_WITH_CODE', [code]);
                }
            } else if (err.error) {
                message = err.error;
            }
        } else if (error instanceof Error) {
            message = error.message;
        }

        return { message, code };
    }, [getErrorMessage, t]);

    return {
        getErrorMessage,
        parseOrtegaError,
        isLoading: loading,
        getErrorCodeName
    };
}
