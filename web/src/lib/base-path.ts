/**
 * Runtime base path.
 *
 * nginx uses sub_filter to rewrite <base href="/"> in index.html to <base href="/5290/">,
 * This reads document.baseURI directly, so the frontend does not need a rebuild when the reverse-proxy prefix changes.
 */
export const BASE_PATH = new URL(document.baseURI).pathname.replace(/\/+$/, "");

/**
 * Prefix for API / SignalR / asset URLs.
 * If VITE_API_URL is set explicitly (e.g. a standalone API domain), it takes precedence.
 */
export const API_BASE = import.meta.env.VITE_API_URL || BASE_PATH;
