/**
 * On every start the backend logs the accounts in again (AutoLoginService); during that time user/getUserData still returns empty data.
 * On first page load, poll with this until real data arrives; otherwise you would have to log out and back in manually.
 */
export async function untilReady<T>(
    load: () => Promise<T>,
    ready: (value: T) => boolean,
    attempts = 60,
    intervalMs = 3000
): Promise<T | null> {
    for (let attempt = 0; attempt < attempts; attempt++) {
        try {
            const value = await load();
            if (ready(value)) return value;
        } catch {
            // The backend may still be starting; keep waiting
        }
        if (attempt < attempts - 1) await new Promise((resolve) => setTimeout(resolve, intervalMs));
    }
    return null;
}
