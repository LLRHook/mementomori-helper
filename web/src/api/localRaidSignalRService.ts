import * as signalR from '@microsoft/signalr';
import { LocalRaidPartyInfo } from '@/api/generated';
import { useAccountStore } from '@/store/accountStore';
import { API_BASE } from '@/lib/base-path';

// Re-export types
export type { LocalRaidPartyInfo } from '@/api/generated';

/**
 * LocalRaid session state
 */
export interface LocalRaidSessionState {
    isConnected: boolean;
    isInRoom: boolean;
    currentRoom: LocalRaidPartyInfo | null;
}

/**
 * LocalRaid session info
 */
export interface LocalRaidSessionInfo {
    userId: number;
    playerId: number;
    playerName: string;
    isConnected: boolean;
}

/**
 * LocalRaid error info
 */
export interface LocalRaidError {
    errorCode: number;
    message: string;
}

/**
 * Invite info
 */
export interface LocalRaidInviteInfo {
    invitePlayerId: number;
    invitePlayerName: string;
    questId: number;
    roomId: string;
    battlePower: number;
    playerRank: number;
    characterIconId: number;
}

/**
 * Create-room request parameters
 */
export interface CreateRoomParams {
    conditionsType: number;
    questId: number;
    requiredBattlePower: number;
    password: number;
    isAutoStart: boolean;
}

/**
 * Join-room request parameters
 */
export interface JoinRoomParams {
    roomId: string;
    password: number;
}

/**
 * Event callback interface
 */
export interface LocalRaidCallbacks {
    onSessionJoined?: (info: LocalRaidSessionInfo) => void;
    onSessionLeft?: () => void;
    onRoomListReceived?: (rooms: LocalRaidPartyInfo[]) => void;
    onRoomJoined?: (room: LocalRaidPartyInfo) => void;
    onRoomUpdated?: (room: LocalRaidPartyInfo) => void;
    onRoomLeft?: () => void;
    onRoomDisbanded?: () => void;
    onRoomLocked?: () => void;
    onBattleStarted?: () => void;
    onReadyBattle?: () => void;
    onInvited?: (invite: LocalRaidInviteInfo) => void;
    onInviteRefused?: (response: unknown) => void;
    onRefused?: () => void;
    onError?: (error: LocalRaidError) => void;
    onPartyCountUpdated?: (counts: Record<number, number>) => void;
    onConnectionStateChanged?: (connected: boolean) => void;
}

/**
 * LocalRaid SignalR service
 * Handles real-time communication between the web frontend and the backend
 */
class LocalRaidSignalRService {
    private connection: signalR.HubConnection | null = null;
    private readonly hubUrl: string;
    private callbacks: LocalRaidCallbacks = {};
    private isConnected = false;
    private reconnectAttempts = 0;
    private maxReconnectAttempts = 5;

    constructor() {
        this.hubUrl = `${API_BASE}/hubs/localraid`;
    }

    /**
     * Set event callbacks
     */
    setCallbacks(callbacks: LocalRaidCallbacks) {
        this.callbacks = { ...this.callbacks, ...callbacks };
    }

    /**
     * Start the connection
     */
    async start(): Promise<void> {
        if (this.connection && this.isConnected) {
            return;
        }

        // Get the current user ID
        const currentAccountId = useAccountStore.getState().currentAccountId;
        if (!currentAccountId) {
            throw new Error('No account selected');
        }

        this.connection = new signalR.HubConnectionBuilder()
            .withUrl(`${this.hubUrl}?userId=${currentAccountId}`, {
                withCredentials: true
            })
            .withAutomaticReconnect({
                nextRetryDelayInMilliseconds: retryContext => {
                    if (retryContext.previousRetryCount >= this.maxReconnectAttempts) {
                        return null;
                    }
                    return Math.min(1000 * Math.pow(2, retryContext.previousRetryCount), 30000);
                }
            })
            .build();

        this.setupHandlers();

        try {
            await this.connection.start();
            
            // Wait for the connection to be ready
            let retries = 10;
            while (this.connection.state !== signalR.HubConnectionState.Connected && retries-- > 0) {
                await new Promise(resolve => setTimeout(resolve, 100));
            }
            
            if (this.connection.state !== signalR.HubConnectionState.Connected) {
                throw new Error('Connection failed to establish');
            }
            
            this.isConnected = true;
            this.reconnectAttempts = 0;
            this.callbacks.onConnectionStateChanged?.(true);
            console.log('LocalRaid SignalR Connected');
        } catch (err) {
            console.error('LocalRaid SignalR Connection Error:', err);
            throw err;
        }
    }

    /**
     * Stop the connection
     */
    async stop(): Promise<void> {
        if (this.connection) {
            await this.connection.stop();
            this.connection = null;
            this.isConnected = false;
            this.callbacks.onConnectionStateChanged?.(false);
        }
    }

    /**
     * Set up SignalR event handlers
     */
    private setupHandlers(): void {
        if (!this.connection) return;

        // Connection events
        this.connection.onclose(() => {
            this.isConnected = false;
            this.callbacks.onConnectionStateChanged?.(false);
            console.log('LocalRaid SignalR Disconnected');
        });

        this.connection.onreconnected(() => {
            this.isConnected = true;
            this.reconnectAttempts = 0;
            this.callbacks.onConnectionStateChanged?.(true);
            console.log('LocalRaid SignalR Reconnected');
        });

        // Room list
        this.connection.on('OnRoomListReceived', (rooms: LocalRaidPartyInfo[]) => {
            this.callbacks.onRoomListReceived?.(rooms);
        });

        // Join room
        this.connection.on('OnRoomJoined', (room: LocalRaidPartyInfo) => {
            this.callbacks.onRoomJoined?.(room);
        });

        // Room update
        this.connection.on('OnRoomUpdated', (room: LocalRaidPartyInfo) => {
            this.callbacks.onRoomUpdated?.(room);
        });

        // Leave room
        this.connection.on('OnLeaveRoom', () => {
            this.callbacks.onRoomLeft?.();
        });

        // Room disbanded
        this.connection.on('OnRoomDisbanded', () => {
            this.callbacks.onRoomDisbanded?.();
        });

        // Room locked
        this.connection.on('OnRoomLocked', () => {
            this.callbacks.onRoomLocked?.();
        });

        // Battle started
        this.connection.on('OnBattleStarted', () => {
            this.callbacks.onBattleStarted?.();
        });

        // Prepare for battle
        this.connection.on('OnReadyBattle', () => {
            this.callbacks.onReadyBattle?.();
        });

        // Invited
        this.connection.on('OnInvited', (invite: LocalRaidInviteInfo) => {
            this.callbacks.onInvited?.(invite);
        });

        // Invitation rejected
        this.connection.on('OnInviteRefused', (response: unknown) => {
            this.callbacks.onInviteRefused?.(response);
        });

        // Rejected
        this.connection.on('OnRefused', () => {
            this.callbacks.onRefused?.();
        });

        // Error
        this.connection.on('OnError', (error: LocalRaidError) => {
            this.callbacks.onError?.(error);
        });

        // Party size update
        this.connection.on('OnPartyCountUpdated', (counts: Record<number, number>) => {
            this.callbacks.onPartyCountUpdated?.(counts);
        });
    }

    // ==================== Hub method calls ====================

    /**
     * Join a LocalRaid session
     */
    async joinSession(): Promise<LocalRaidSessionInfo> {
        await this.ensureConnection();
        return await this.connection!.invoke('JoinSession');
    }

    /**
     * Leave a LocalRaid session
     */
    async leaveSession(): Promise<void> {
        await this.connection?.invoke('LeaveSession');
    }

    /**
     * Get the current session state
     */
    async getCurrentState(): Promise<LocalRaidSessionState> {
        await this.ensureConnection();
        return await this.connection!.invoke('GetCurrentState');
    }

    /**
     * Get the room list
     */
    async getRoomList(questId: number): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('GetRoomList', questId);
    }

    /**
     * Create a room
     */
    async createRoom(params: CreateRoomParams): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('CreateRoom', params);
    }

    /**
     * Join room
     */
    async joinRoom(params: JoinRoomParams): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('JoinRoom', params);
    }

    /**
     * Join a random room
     */
    async joinRandomRoom(questId: number): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('JoinRandomRoom', questId);
    }

    /**
     * Set the ready state
     */
    async setReady(isReady: boolean): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('SetReady', isReady);
    }

    /**
     * Start the battle
     */
    async startBattle(): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('StartBattle');
    }

    /**
     * Leave room
     */
    async leaveRoom(): Promise<void> {
        console.log('Leave room');
        await this.ensureConnection();
        await this.connection!.invoke('LeaveRoom');
    }

    /**
     * Update room conditions
     */
    async updateRoomCondition(params: {
        conditionsType: number;
        requiredBattlePower: number;
        password: number;
    }): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('UpdateRoomCondition', params);
    }

    /**
     * Invite a friend
     */
    async inviteFriend(friendPlayerId: number): Promise<void> {
        await this.ensureConnection();
        await this.connection!.invoke('InviteFriend', friendPlayerId);
    }

    /**
     * Disband room
     */
    async disbandRoom(): Promise<void> {
        console.log('Disband room');
        await this.ensureConnection();
        await this.connection!.invoke('DisbandRoom');
    }

    /**
     * Ensure the connection is established
     */
    private async ensureConnection(): Promise<void> {
        if (!this.connection || !this.isConnected) {
            await this.start();
        }
    }
}

export const localRaidSignalRService = new LocalRaidSignalRService();
