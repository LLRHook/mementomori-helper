import { API_BASE } from '@/lib/base-path';

// Game images go through the API's local cache (/api/assets): stored on the server disk after the first download, cached by the browser for a year
const API_URL = API_BASE;

/** Asset server base URL (AddressableConvertAssets) */
export const BASE_URL = `${API_URL}/api/assets/convert`;

/** Local asset server base URL (AddressableLocalAssets) */
export const BASE_URL_LOCAL = `${API_URL}/api/assets/local`;
