import { useEffect, useState, useCallback, useRef } from 'react';
import * as signalR from '@microsoft/signalr';
import { API_BASE } from '@/lib/base-path';

export interface JobLog {
    time: string;
    level: string;
    message: string;
}

/**
 * SignalR Job Log Hook
 * @param userId Account ID
 */
export function useJobLogs(userId: number | null) {
    const [logs, setLogs] = useState<JobLog[]>([]);
    const [isConnected, setIsConnected] = useState(false);
    const userIdRef = useRef(userId);

    // Sync userIdRef so it can be used inside the effect
    useEffect(() => {
        userIdRef.current = userId;
    }, [userId]);

    useEffect(() => {
        // Only start connecting when userId exists
        if (!userId) {
            return;
        }

        const connection = new signalR.HubConnectionBuilder()
            .withUrl(`${API_BASE}/hubs/jobs?userId=${userId}`)
            .withAutomaticReconnect()
            .build();

        connection.on('ReceiveLog', (log: JobLog) => {
            setLogs(prev => [log, ...prev].slice(0, 100)); // keep the latest 100 entries
        });

        const start = async () => {
            try {
                await connection.start();
                setIsConnected(true);
                console.log('SignalR connected for jobs');
            } catch (err) {
                console.error('SignalR connection failed: ', err);
                setIsConnected(false);
            }
        };

        start().then(() => {
            setLogs([]); // clear old logs once connected
        });

        return () => {
            connection.stop();
        };
    }, [userId]);


    const clearLogs = useCallback(() => {
        setLogs([]);
    }, []);

    return { logs, isConnected, clearLogs };
}
