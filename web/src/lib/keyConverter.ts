/**
 * Convert a PascalCase string to camelCase
 * @example
 * pascalToCamelCase('BattleEndInfo') // => 'battleEndInfo'
 * pascalToCamelCase('HP') // => 'hp'
 * pascalToCamelCase('PlayerId') // => 'playerId'
 */
export function pascalToCamelCase(str: string): string {
    if (!str) return str;
    // Lowercase the first letter
    return str.charAt(0).toLowerCase() + str.slice(1);
}

/**
 * Recursively convert all keys of an object from PascalCase to camelCase
 * Supports nested objects and arrays
 * 
 * @example
 * const result = convertKeysToCamelCase({
 *   BattleEndInfo: { IsWin: true },
 *   PlayerList: [{ PlayerId: 1 }]
 * });
 * // => { battleEndInfo: { isWin: true }, playerList: [{ playerId: 1 }] }
 */
export function convertKeysToCamelCase<T>(obj: unknown): T {
    // Handle null and undefined
    if (obj === null || obj === undefined) {
        return obj as T;
    }

    // Handle arrays
    if (Array.isArray(obj)) {
        return obj.map(item => convertKeysToCamelCase(item)) as T;
    }

    // Handle primitive types
    if (typeof obj !== 'object') {
        return obj as T;
    }

    // Handle objects
    const result: Record<string, unknown> = {};
    for (const [key, value] of Object.entries(obj)) {
        const camelKey = pascalToCamelCase(key);
        result[camelKey] = convertKeysToCamelCase(value);
    }

    return result as T;
}
