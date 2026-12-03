import { create } from 'zustand';
import { db } from '@/lib/db';
import { masterService, MasterTableManifest } from '@/api/master-service';
import { MasterBookBase } from '@/api/generated/masterBookBase';

interface MasterState {
    isInitializing: boolean;
    isSyncing: boolean;
    progress: { current: number; total: number };
    version: string | null;
    // Stores manifest info, used to compare hashes during on-demand sync
    manifestMap: Map<string, MasterTableManifest>;

    // Initialize: fetch only the manifest, download no data
    sync: () => Promise<void>;

    // Get a single record (on-demand sync + in-memory cache)
    getRecord: <T extends MasterBookBase>(tableName: string, id: number) => Promise<T | null>;

    // Get a whole table (on-demand sync)
    getTable: <T extends MasterBookBase>(tableName: string) => Promise<T[]>;

    // Proactively sync specific tables (when you only want to preload some tables)
    syncTable: <T extends MasterBookBase>(tableName: string) => Promise<T[]>;
}

// In-memory cache to improve performance of frequent access
const memoryCache: Record<string, MasterBookBase> = {};

// Sync lock to prevent concurrent duplicate syncs of the same table
const syncingLocks = new Map<string, Promise<void>>();

// Internal: check and sync a specific table
async function ensureTableSynced<T extends MasterBookBase>(
    tableName: string,
    manifestMap: Map<string, MasterTableManifest>
): Promise<void> {
    const tableManifest = manifestMap.get(tableName);

    if (!tableManifest) {
        console.warn(`[MasterStore] Table not found in manifest: ${tableName}`);
        return;
    }

    // Check whether the local copy is already up to date
    const localMeta = await db.meta.get(tableName);
    if (localMeta && localMeta.hash === tableManifest.hash) {
        return; // Already up to date, no sync needed
    }

    // Check whether a sync is already in progress
    const existingLock = syncingLocks.get(tableName);
    if (existingLock) {
        return existingLock; // Wait for the existing sync to finish
    }

    // Create a new sync lock
    const syncPromise = (async () => {
        console.log(`[MasterStore] Syncing table: ${tableName}...`);

        try {
            const data = await masterService.getTableData<T>(tableName);

            await db.transaction('rw', db.masterData, db.meta, async () => {
                await db.clearTable(tableName);
                await db.saveRecords(tableName, data);
                await db.meta.put({
                    tableName: tableName,
                    hash: tableManifest.hash,
                    lastUpdated: Date.now()
                });
            });

            // Clear this table's in-memory cache (since the data has been updated)
            Object.keys(memoryCache).forEach(key => {
                if (key.startsWith(`${tableName}:`)) {
                    delete memoryCache[key];
                }
            });

            console.log(`[MasterStore] Table synced: ${tableName} (${data.length} records)`);
        } catch (error) {
            console.error(`[MasterStore] Failed to sync table ${tableName}:`, error);
            throw error;
        } finally {
            syncingLocks.delete(tableName);
        }
    })();

    syncingLocks.set(tableName, syncPromise);
    return syncPromise;
}

export const useMasterStore = create<MasterState>((set, get) => ({
    isInitializing: true,
    isSyncing: false,
    progress: { current: 0, total: 0 },
    version: null,
    manifestMap: new Map(),

    sync: async () => {
        set({ isSyncing: true });
        try {
            const manifest = await masterService.getManifest();
            const { tables, version } = manifest;

            // Store only the manifest info, download no data
            const manifestMap = new Map<string, MasterTableManifest>();
            for (const table of tables) {
                manifestMap.set(table.name, table);
            }

            set({
                version,
                manifestMap,
                progress: { current: 0, total: tables.length },
                isInitializing: false
            });
            console.log(`[MasterStore] Manifest loaded: ${tables.length} tables, version: ${version}`);
        } catch (error) {
            console.error('[MasterStore] Failed to load manifest:', error);
            set({ isInitializing: false });
        } finally {
            set({ isSyncing: false });
        }
    },

    getRecord: async <T extends MasterBookBase>(tableName: string, id: number): Promise<T | null> => {
        // Try the in-memory cache first
        const cacheKey = `${tableName}:${id}`;
        if (memoryCache[cacheKey]) return memoryCache[cacheKey] as T;

        // Make sure the table is synced
        const { manifestMap } = get();
        if (manifestMap.size > 0) {
            await ensureTableSynced<T>(tableName, manifestMap);
        }

        // Get from the database
        const data = await db.getRecord<T>(tableName, id);
        if (data) {
            memoryCache[cacheKey] = data;
        }
        return data;
    },

    getTable: async <T extends MasterBookBase>(tableName: string): Promise<T[]> => {
        // Make sure the table is synced
        const { manifestMap } = get();
        if (manifestMap.size > 0) {
            await ensureTableSynced<T>(tableName, manifestMap);
        }

        return await db.getFullTable<T>(tableName);
    },

    syncTable: async <T extends MasterBookBase>(tableName: string): Promise<T[]> => {
        const { manifestMap } = get();
        if (manifestMap.size > 0) {
            await ensureTableSynced<T>(tableName, manifestMap);
        }
        return await db.getFullTable<T>(tableName);
    }
}));
