import { AxiosError } from 'axios';
import { ErrorCode } from '@/api/generated/errorCode';
import { useLocalizationStore } from '@/store/localization-store';

/**
 * Ortega API error response structure
 */
export interface OrtegaApiError {
    error: string;
    errorCode: number;
    category: string;
    ortegaAction: string;
}

/**
 * Get the stringKey of an error message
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
 * Get an error message from the localization store by errorCode
 * Note: this function must be called after the localization store has loaded
 * @param errorCode The error code
 * @returns The error message (null if not found)
 */
export function getErrorMessage(errorCode: number): string | null {
    const { resources } = useLocalizationStore.getState();
    if (!resources || Object.keys(resources).length === 0) {
        return null;
    }
    const key = getErrorMessageKey(errorCode);
    return resources[key] || null;
}

/**
 * Parse an Ortega API error
 * @param error The error object
 * @returns The parsed error info
 */
export function parseOrtegaError(error: unknown): { message: string; code: number; raw: unknown } {
    const { t } = useLocalizationStore.getState();
    const result = {
        message: t('ERROR_GENERIC_RETRY'),
        code: 0,
        raw: error
    };

    // Handle Axios errors
    if (error instanceof AxiosError && error.response?.data) {
        const data = error.response.data as Partial<OrtegaApiError>;
        return parseOrtegaErrorData(data);
    }

    // Handle Ortega API error data directly
    if (error && typeof error === 'object' && 'errorCode' in error) {
        return parseOrtegaErrorData(error as Partial<OrtegaApiError>);
    }

    // Handle plain Error objects
    if (error instanceof Error) {
        result.message = error.message;
    }

    return result;
}

/**
 * Parse Ortega API error data
 */
function parseOrtegaErrorData(data: Partial<OrtegaApiError>): { message: string; code: number; raw: unknown } {
    const { t } = useLocalizationStore.getState();
    const result = {
        message: t('ERROR_GENERIC_RETRY'),
        code: data.errorCode || 0,
        raw: data
    };

    if (data.errorCode !== undefined) {
        // Prefer getting the error message from the localization store
        const resourceMessage = getErrorMessage(data.errorCode);
        if (resourceMessage) {
            result.message = resourceMessage;
        } else {
            // Fall back to the enum name
            const codeName = getErrorCodeName(data.errorCode);
            result.message = codeName || t('ERROR_UNKNOWN_WITH_CODE', [data.errorCode]);
        }
    } else if (data.error) {
        result.message = data.error;
    }

    return result;
}
