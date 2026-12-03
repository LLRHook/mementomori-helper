/**
 * Time manager - handles the difference between server time and local time
 * Each account (userId) holds its own instance
 */
export class TimeManager {
    private diffFromUtcMs: number = 0;

    constructor() { }

    /**
     * Set the time offset
     * @param diffFromUtc Format such as "+09:00:00" or "-05:00:00"
     */
    public setDiffFromUtc(diffFromUtc: string) {
        if (!diffFromUtc) {
            this.diffFromUtcMs = 0;
            return;
        }

        try {
            const parts = diffFromUtc.split(':');
            const sign = parts[0].startsWith('-') ? -1 : 1;
            const hours = Math.abs(parseInt(parts[0], 10));
            const minutes = parseInt(parts[1], 10);
            const seconds = parseInt(parts[2], 10);

            this.diffFromUtcMs = sign * (hours * 3600 + minutes * 60 + seconds) * 1000;
        } catch (e) {
            console.error('Failed to parse diffFromUtc:', diffFromUtc, e);
            this.diffFromUtcMs = 0;
        }
    }

    /**
     * Get the current server timestamp in milliseconds
     */
    public getServerNowMs(): number {
        // Local UTC time + offset
        const utcNow = Date.now() + (new Date().getTimezoneOffset() * 60 * 1000);
        return utcNow + this.diffFromUtcMs;
    }

    /**
     * Get the current server timestamp in seconds
     */
    public getServerNowSeconds(): number {
        return Math.floor(this.getServerNowMs() / 1000);
    }

    /**
     * Compute the interval between two timestamps and format it as hh:mm:ss
     */
    public formatTimeSpan(ms: number): string {
        if (ms <= 0) return "00:00:00";
        const seconds = Math.floor((ms / 1000) % 60);
        const minutes = Math.floor((ms / (1000 * 60)) % 60);
        const hours = Math.floor(ms / (1000 * 60 * 60));

        return [
            hours.toString().padStart(2, '0'),
            minutes.toString().padStart(2, '0'),
            seconds.toString().padStart(2, '0')
        ].join(':');
    }
}

/** Registry of instances cached by userId */
const registry = new Map<number, TimeManager>();

/**
 * Get the TimeManager instance for the given account
 * @param userId Account ID (number)
 */
export function getTimeManager(userId: number): TimeManager {
    if (!registry.has(userId)) {
        registry.set(userId, new TimeManager());
    }
    return registry.get(userId)!;
}

/**
 * Clear the TimeManager instance for the given account (called on account logout)
 */
export function removeTimeManager(userId: number): void {
    registry.delete(userId);
}
