import axiosInstance from './axios-client';

export interface LocalizationManifest {
    language: string;
    hash: string;
    count: number;
    lastUpdated: number;
}

export const localizationApi = {
    /**
     * Get the localization resources for a given language
     * @param lang Language code, e.g. 'zhCN', 'jaJP', 'enUS' (default enUS)
     */
    getResources: async (lang: string = 'enUS'): Promise<Record<string, string>> => {
        const response = await axiosInstance.get<Record<string, string>>(`/api/localization/resources`, {
            params: { lang }
        });
        return response.data;
    },

    /**
     * Get the manifest of a given language's resources (includes a hash for version checks)
     * @param lang Language code
     */
    getManifest: async (lang: string = 'enUS'): Promise<LocalizationManifest> => {
        const response = await axiosInstance.get<LocalizationManifest>(`/api/localization/manifest`, {
            params: { lang }
        });
        return response.data;
    }
};
