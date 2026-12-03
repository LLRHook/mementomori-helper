// Dark/light theme: stored in localStorage; follows the system if never chosen
export type Theme = 'light' | 'dark';
const KEY = 'app_theme';

// Bridge injected by the Android shell (MementoMori.Android/MainActivity.cs); absent in browsers
declare global {
    interface Window {
        AndroidTheme?: { setTheme(rgb: string, dark: boolean): void };
    }
}

export function getTheme(): Theme {
    try {
        const saved = localStorage.getItem(KEY);
        if (saved === 'light' || saved === 'dark') return saved;
    } catch { /* if it cannot be read (private mode), follow the system */ }
    return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

/** body background color -> "r,g,b"; theme colors are oklch and the string cannot be parsed natively, so convert to sRGB via a canvas */
function bodyRgb(): string {
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 1;
    const ctx = canvas.getContext('2d');
    if (!ctx) return '';
    ctx.fillStyle = '#010203'; // sentinel: fillStyle does not change when parsing fails
    ctx.fillStyle = getComputedStyle(document.body).backgroundColor;
    if (ctx.fillStyle === '#010203') return '';
    ctx.fillRect(0, 0, 1, 1);
    const [r, g, b] = ctx.getImageData(0, 0, 1, 1).data;
    return `${r},${g},${b}`;
}

export function applyTheme(theme: Theme, save = false) {
    document.documentElement.classList.toggle('dark', theme === 'dark');
    document.documentElement.style.colorScheme = theme;
    if (save) {
        try { localStorage.setItem(KEY, theme); } catch { /* ignore */ }
    }
    // The edge yielded to the status bar is drawn natively, so it needs the page background and light/dark mode (the icon color follows)
    try {
        window.AndroidTheme?.setTheme(bodyRgb(), theme === 'dark');
    } catch { /* an unavailable bridge does not affect the page */ }
}
