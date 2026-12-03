import { create } from 'zustand';
import { localizationApi } from '@/api/localization-service';
import { db } from '@/lib/db';
import { localTranslations } from '@/locales';

interface LocalizationState {
    currentLanguage: string;
    resources: Record<string, string>;
    isLoading: boolean;
    isSyncing: boolean;
    hash: string | null;
    lastUpdated: number | null;

    // Actions
    setLanguage: (lang: string) => Promise<void>;
    fetchResources: (lang: string) => Promise<void>;
    sync: (lang?: string) => Promise<void>;
    t: (key: string | undefined | null, params?: unknown[]) => string;
}

/** Supported languages (the UI menu and the initial language both follow this); the first entry is the default */
export const SUPPORTED_LANGUAGES = ['enUS', 'zhCN', 'zhTW', 'jaJP', 'koKR'] as const;

/** Default language: used when none was chosen, or when a stored old value is no longer supported */
export const DEFAULT_LANGUAGE = 'enUS';

/** Fallback language when a text entry is missing (not the same thing as the default language) */
export const FALLBACK_LANGUAGE = 'enUS';

function getInitialLanguage(): string {
    const saved = localStorage.getItem('app_lang');
    return saved && (SUPPORTED_LANGUAGES as readonly string[]).includes(saved) ? saved : DEFAULT_LANGUAGE;
}

/**
 * Run sync only once per language.
 * setLanguage() and the App mount effect both trigger sync; with no cache they used to download two copies concurrently (~4.8MB).
 */
const inFlightSyncs = new Map<string, Promise<void>>();

/**
 * Take the first non-empty value.
 * Some languages (or some entries) in the game text are empty strings; using ?? directly would hit the empty string and leave the UI blank.
 */
function pickFirst(...candidates: (string | undefined | null)[]): string | undefined {
    for (const value of candidates) {
        if (typeof value === 'string' && value.trim() !== '') return value;
    }
    return undefined;
}

/**
 * Build the translation function.
 *
 * A new reference is generated on every language or dictionary change, same as react-i18next:
 * any component that subscribes to `t` (useLocalizationStore(s => s.t) / useTranslation()) re-renders with it;
 * useMemo / useEffect dependencies on `t` also invalidate automatically, so there is no need to patch in language everywhere.
 *
 * The function still reads the latest get() internally, so an old reference called later also returns the current language.
 */
const buildT = (get: () => LocalizationState) =>
    (key: string | undefined | null, params?: unknown[]): string => {
        if (!key) return '';
        const { resources, currentLanguage } = get();

        // Try in order: server dictionary -> built-in dictionary -> built-in English dictionary -> key
        // Treat empty strings as missing (some languages have empty entries in the game text), otherwise the UI would show blank
        let text =
            pickFirst(resources?.[key], localTranslations[currentLanguage]?.[key], localTranslations[FALLBACK_LANGUAGE]?.[key]) ??
            key;

        // Handle C#-style placeholders {0}, {0:D2}, etc.
        if (params && params.length > 0) {
            params.forEach((param, index) => {
                // 1. Handle formatted placeholders such as {0:D2}
                const formattedRegex = new RegExp(`\\{${index}:([^}]+)\\}`, 'g');
                text = text.replace(formattedRegex, (_, format) => {
                    const value = String(param);
                    if (format.startsWith('D')) {
                        const digits = parseInt(format.substring(1));
                        if (!isNaN(digits)) {
                            return value.padStart(digits, '0');
                        }
                    }
                    return value;
                });

                // 2. Handle basic placeholders {0}
                const basicPlaceholder = `{${index}}`;
                text = text.replaceAll(basicPlaceholder, String(param));
            });
        }

        return text;
    };

export const useLocalizationStore = create<LocalizationState>((set, get) => ({
    currentLanguage: getInitialLanguage(),
    resources: {},
    isLoading: false,
    isSyncing: false,
    hash: null,
    lastUpdated: null,
    t: buildT(get),

    setLanguage: async (lang: string) => {
        localStorage.setItem('app_lang', lang);
        // New t reference -> every component subscribed to t re-renders; memos/effects depending on t recompute
        set({ currentLanguage: lang, t: buildT(get) });
        await get().sync(lang);
    },

    fetchResources: async (lang: string) => {
        // If resources already exist, the language matches, and this is not a forced refresh, we could skip (simplified here to checking the DB first)
        set({ isLoading: true });
        try {
            // 1. Try to get from IndexedDB
            const cached = await db.getTranslationRecord(lang);
            if (cached && Object.keys(cached.resources).length > 0) {
                // The language may have switched again while reading the DB; write back only if it is still the current language
                if (get().currentLanguage === lang) {
                    set({
                        resources: cached.resources,
                        hash: cached.hash,
                        lastUpdated: cached.lastUpdated,
                        t: buildT(get)
                    });
                }
                set({ isLoading: false });

                // Silently check for updates in the background
                get().sync(lang);
                return;
            }

            // 2. If there is no cache, fetch from the API
            await get().sync(lang);
        } catch (error) {
            console.error('Failed to fetch localization resources:', error);
        } finally {
            set({ isLoading: false });
        }
    },

    sync: async (lang?: string) => {
        const targetLang = lang || get().currentLanguage;

        const running = inFlightSyncs.get(targetLang);
        if (running) return running;

        const task = (async () => {
            set({ isSyncing: true });

            try {
                // 1. Get the server manifest
                const manifest = await localizationApi.getManifest(targetLang);

                // 2. Get the local cache
                const localRecord = await db.translations.get(targetLang);

                // 3. Sync if the hashes differ or there is no local data
                if (!localRecord || localRecord.hash !== manifest.hash) {
                    console.log(`Syncing localization resources for: ${targetLang}...`);
                    const resources = await localizationApi.getResources(targetLang);

                    // 4. Save to IndexedDB
                    await db.saveTranslations(targetLang, resources, manifest.hash);

                    // 5. Update state: write back only if it is still the current language.
                    //    Otherwise an earlier request for the old language would overwrite the new language when it arrives late (the root cause of switching too fast)
                    if (get().currentLanguage === targetLang) {
                        set({
                            resources,
                            hash: manifest.hash,
                            lastUpdated: manifest.lastUpdated,
                            t: buildT(get)
                        });
                    }
                } else if (get().currentLanguage === targetLang && localRecord.resources
                    && Object.keys(localRecord.resources).length > 0) {
                    // Same hash means the cache is up to date; fill memory straight back, no network needed
                    set({
                        resources: localRecord.resources,
                        hash: localRecord.hash,
                        lastUpdated: localRecord.lastUpdated,
                        t: buildT(get)
                    });
                }
            } catch (error) {
                console.error('Localization sync failed:', error);
            } finally {
                inFlightSyncs.delete(targetLang);
                set({ isSyncing: false });
            }
        })();

        inFlightSyncs.set(targetLang, task);
        return task;
    },
}));
