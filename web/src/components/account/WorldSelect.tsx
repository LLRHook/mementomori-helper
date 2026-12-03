import { useState } from 'react';
import { Loader2 } from 'lucide-react';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { useToast } from '@/hooks/use-toast';
import { useTranslation } from '@/hooks/useTranslation';
import { accountApi, type WorldInfo } from '@/api/account-service';

/**
 * The same account has one character per world: choose which one the bot uses (switching logs in again, and the bot stays in that world afterwards)
 */
export function WorldSelect({ userId, currentWorldId, onSwitched }: { userId: number; currentWorldId?: number | null; onSwitched: () => void }) {
    const { t } = useTranslation();
    const { toast } = useToast();
    const [worlds, setWorlds] = useState<WorldInfo[] | null>(null);
    const [busy, setBusy] = useState(false);

    // Only fetch the list when the dropdown opens (requires one request to the login server)
    const load = async (open: boolean) => {
        if (!open || worlds) return;
        try {
            setWorlds(await accountApi.getWorlds(userId));
        } catch (e) {
            toast({ title: t('WORLD_LOAD_FAILED'), description: String(e), variant: 'destructive' });
        }
    };

    const change = async (value: string) => {
        const worldId = Number(value);
        if (worldId === currentWorldId) return;
        setBusy(true);
        try {
            await accountApi.switchWorld(userId, worldId);
            toast({ title: t('WORLD_SWITCHED', [worldId]) });
            setWorlds(null);
            onSwitched();
        } catch (e) {
            toast({ title: t('WORLD_SWITCH_FAILED'), description: String(e), variant: 'destructive' });
        } finally {
            setBusy(false);
        }
    };

    const label = (w: WorldInfo) => `${t('[TitleWarningListWorld]')} ${w.worldId} · ${w.name} · Rank ${w.playerRank}`;

    return (
        <Select value={currentWorldId ? String(currentWorldId) : undefined} onValueChange={change} onOpenChange={load} disabled={busy}>
            <SelectTrigger className="h-8 w-auto min-w-40 gap-2 text-xs" aria-label={t('WORLD_SELECT')}>
                {busy && <Loader2 className="h-3 w-3 animate-spin" />}
                <SelectValue placeholder={t('WORLD_SELECT')}>
                    {currentWorldId ? `${t('[TitleWarningListWorld]')} ${currentWorldId}` : undefined}
                </SelectValue>
            </SelectTrigger>
            <SelectContent>
                {worlds === null ? (
                    <div className="flex justify-center p-3"><Loader2 className="h-4 w-4 animate-spin text-muted-foreground" /></div>
                ) : (
                    worlds.map((w) => <SelectItem key={w.worldId} value={String(w.worldId)}>{label(w)}</SelectItem>)
                )}
            </SelectContent>
        </Select>
    );
}
