import Dexie, { Table } from 'dexie';
import { MasterBookBase } from '@/api/generated/masterBookBase';

export interface MasterMeta {
    tableName: string;
    hash: string;
    lastUpdated: number;
}

export interface MasterRecord {
    table_id: string; // Composite primary key: tableName + ":" + id
    tableName: string;
    id: number;
    data: unknown;
}

export interface TranslationRecord {
    lang: string;
    resources: Record<string, string>;
    hash: string;
    lastUpdated: number;
}

export class MementoMoriDB extends Dexie {
    meta!: Table<MasterMeta>;
    masterData!: Table<MasterRecord>;
    translations!: Table<TranslationRecord>;

    constructor() {
        super('MementoMoriDB');
        this.version(2).stores({
            meta: 'tableName',
            masterData: 'table_id, tableName, id',
            translations: 'lang'
        });
    }

    /**
     * Save translation resources
     */
    async saveTranslations(lang: string, resources: Record<string, string>, hash: string) {
        await this.translations.put({
            lang,
            resources,
            hash,
            lastUpdated: Date.now()
        });
    }

    /**
     * Get translation resources
     */
    async getTranslations(lang: string): Promise<Record<string, string> | null> {
        const record = await this.translations.get(lang);
        return record ? record.resources : null;
    }

    /**
     * Get a translation resource record (including metadata such as hash)
     */
    async getTranslationRecord(lang: string): Promise<TranslationRecord | null> {
        return await this.translations.get(lang) || null;
    }

    /**
     * Clear the data of a specific table
     */
    async clearTable(tableName: string) {
        await this.masterData.where('tableName').equals(tableName).delete();
    }

    /**
     * Save records in batch
     */
    async saveRecords<T extends MasterBookBase>(tableName: string, records: T[]) {
        const masterRecords: MasterRecord[] = records.map(r => ({
            table_id: `${tableName}:${r.id}`,
            tableName,
            id: r.id,
            data: r
        }));
        await this.masterData.bulkPut(masterRecords);
    }

    /**
     * Get a single record
     */
    async getRecord<T extends MasterBookBase>(tableName: string, id: number): Promise<T | null> {
        const record = await this.masterData.get(`${tableName}:${id}`);
        return record ? record.data as T : null;
    }

    /**
     * Get a full table's data
     */
    async getFullTable<T extends MasterBookBase>(tableName: string): Promise<T[]> {
        const records = await this.masterData.where('tableName').equals(tableName).toArray();
        return records.map(r => r.data as T);
    }
}

export const db = new MementoMoriDB();
