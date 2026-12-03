import axiosClient from './axios-client';
import { MasterBookBase } from './generated/masterBookBase';

export interface MasterTableManifest {
    name: string;
    hash: string;
    count: number;
}

export interface MasterManifest {
    version: string;
    tables: MasterTableManifest[];
}

export const masterService = {
    /**
     * Get the Master manifest
     */
    getManifest: async (): Promise<MasterManifest> => {
        const response = await axiosClient.get<MasterManifest>('/api/master/manifest');
        return response.data;
    },

    /**
     * Get the full data of a single table
     */
    getTableData: async <T extends MasterBookBase>(tableName: string): Promise<T[]> => {
        const response = await axiosClient.get<T[]>(`/api/master/table/${tableName}`);
        return response.data;
    }
};
