import { getTimeManager, TimeManager } from '@/lib/time-manager';
import { useAccountStore } from '@/store/accountStore';

/**
 * Returns the TimeManager instance for the current account.
 * If no account is selected yet, returns the default instance with userId=0 (offset 0).
 */
export function useTimeManager(): TimeManager {
    const currentAccountId = useAccountStore((state) => state.currentAccountId);
    return getTimeManager(currentAccountId ?? 0);
}
