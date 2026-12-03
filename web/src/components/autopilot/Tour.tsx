import { useEffect, useLayoutEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { useTranslation } from '@/hooks/useTranslation';

export type TourStep = { target: string; title: string; body: string };

// Bump the version to show the tour again (+1 when there are new features that spend or change things)
const KEY = 'autopilot-tour-v3';

function seen() {
    try { return localStorage.getItem(KEY) === '1'; } catch { return false; }
}

/**
 * Like a game tutorial: dims the page, highlights the [data-tour=target] element, with a card beside it (Next/Skip). Shown only once
 * ponytail: hand-written, no tour library; if the target element is not on the page, that step is skipped
 */
export function Tour({ steps }: { steps: TourStep[] }) {
    const { t } = useTranslation();
    const [i, setI] = useState(() => (seen() ? -1 : 0));
    const [box, setBox] = useState<DOMRect | null>(null);
    const step = i >= 0 ? steps[i] : undefined;

    const close = () => {
        try { localStorage.setItem(KEY, '1'); } catch { /* private mode: show again next time */ }
        setI(-1);
    };
    const next = () => (i + 1 < steps.length ? setI(i + 1) : close());

    useLayoutEffect(() => {
        if (!step) return;
        const el = document.querySelector(`[data-tour="${step.target}"]`);
        if (!el) { next(); return; }
        el.scrollIntoView({ block: 'center', behavior: 'instant' as ScrollBehavior });
        const measure = () => setBox(el.getBoundingClientRect());
        measure();
        window.addEventListener('resize', measure);
        window.addEventListener('scroll', measure, true);
        return () => { window.removeEventListener('resize', measure); window.removeEventListener('scroll', measure, true); };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [step]);

    useEffect(() => {
        if (!step) return;
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') close(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [step]);

    if (!step || !box) return null;
    const pad = 6;
    // Put the card below the highlight box, or above it if there is no room
    const below = box.bottom + 200 < window.innerHeight;
    const cardTop = below ? box.bottom + pad + 12 : Math.max(16, box.top - pad - 12 - 180);
    const cardLeft = Math.min(Math.max(16, box.left), window.innerWidth - 16 - Math.min(360, window.innerWidth - 32));

    return (
        <div className="fixed inset-0 z-[100]" role="dialog" aria-modal="true" aria-labelledby="tour-title">
            {/* Large shadow cuts out the highlight box = dims everything else */}
            <div className="pointer-events-none absolute rounded-lg ring-2 ring-primary transition-all duration-200"
                 style={{ top: box.top - pad, left: box.left - pad, width: box.width + pad * 2, height: box.height + pad * 2, boxShadow: '0 0 0 9999px rgb(0 0 0 / 0.6)' }} />
            <div className="absolute w-[min(360px,calc(100vw-32px))] space-y-3 rounded-xl border bg-card p-4 text-card-foreground shadow-xl"
                 style={{ top: cardTop, left: cardLeft }}>
                <div className="text-xs text-muted-foreground tabular-nums">{i + 1} / {steps.length}</div>
                <h3 id="tour-title" className="font-semibold">{step.title}</h3>
                <p className="text-sm text-muted-foreground">{step.body}</p>
                <div className="flex justify-end gap-2">
                    <Button variant="ghost" size="sm" onClick={close}>{t('TOUR_SKIP')}</Button>
                    <Button size="sm" onClick={next} autoFocus>{i + 1 < steps.length ? t('TOUR_NEXT') : t('TOUR_DONE')}</Button>
                </div>
            </div>
        </div>
    );
}
