import { useState, useCallback, useRef, useEffect, useMemo } from 'react';
import { BattleSimulationResult } from '@/api/generated/battleSimulationResult';
import { SubSkillResult } from '@/api/generated/subSkillResult';
import { SubSkillResultType } from '@/api/generated/subSkillResultType';
import { BattleFieldCharacterGroupType } from '@/api/generated/battleFieldCharacterGroupType';
import { HitType } from '@/api/generated/hitType';
import { EffectGroup } from '@/api/generated/effectGroup';
import { SkillDisplayType } from '@/api/generated/skillDisplayType';
import { SkillCategory } from '@/api/generated/skillCategory';
import { EffectType } from '@/api/generated/effectType';
import { useTranslation } from '@/hooks/useTranslation';

/** Replay state machine state */
export type ReplayState = 'idle' | 'playing' | 'paused' | 'ended';

/** Active effect */
export interface ActiveEffect {
    effectType: EffectType;
    effectValue: number;
    effectCount: number;
}

/** Active effect group */
export interface ActiveEffectGroup {
    effectGroupId: number;
    skillCategory: SkillCategory;
    effectTurn: number;
    effects: ActiveEffect[];
    granterGuid: number;
}

/** Character state */
export interface CharacterState {
    id: string;  // Globally unique ID: `${groupType}-${battleCharacterGuid}`
    guid: number;  // battleCharacterGuid
    unitId: number;
    unitType: number;
    name: string;
    level: number;
    groupType: BattleFieldCharacterGroupType;
    maxHp: number;
    currentHp: number;
    isDead: boolean;
    effectGroups: ActiveEffectGroup[];
}

/** Damage/heal event */
export interface DamageEvent {
    id: string;
    sourceGuid: number;
    targetGuid: number;
    targetGroupType: BattleFieldCharacterGroupType;
    value: number;  // positive = heal, negative = damage
    isCrit: boolean;
    skillId: number;
    timestamp: number;
}

/** Replay event type */
export type ReplayEventType = 'turn_start' | 'turn_end' | 'passive' | 'effect' | 'action' | 'damage' | 'heal';

/** Replay event */
export interface ReplayEvent {
    id: string;
    turn: number;
    type: ReplayEventType;
    sourceGuid?: number;
    targetGuid?: number;
    skillId?: number;
    skillDisplayType?: SkillDisplayType;
    subSkillResults?: SubSkillResult[];
    addEffectGroups?: EffectGroup[];
    removeEffectGroups?: EffectGroup[];
    changeHp?: number;
    hitType?: HitType;
    targetRemainHp?: number;
    isTurnPassive?: boolean;
    passivePhase?: 'turn_start' | 'turn_end' | 'action_start' | 'action_end' | 'action';
    timestamp: number;
    eventIndex?: number;
}

/** State snapshot - full state precomputed at each event point */
export interface BattleStateSnapshot {
    index: number;                          // Index in the snapshot array
    turn: number;                           // Turn number
    eventIndex: number;                     // Event index within the turn
    characters: Map<string, CharacterState>; // All character states
    activeDamageEvents: DamageEvent[];      // Damage events produced by this step (for animation)
    event: ReplayEvent;                     // Current event
}

export interface UseBattleReplayReturn {
    // State machine
    replayState: ReplayState;
    currentIndex: number;
    totalEvents: number;
    
    // Current state (read directly from the snapshot)
    currentSnapshot: BattleStateSnapshot | null;
    currentTurn: number;
    characters: Map<string, CharacterState>;
    currentEvent: ReplayEvent | null;
    activeDamageEvents: DamageEvent[];
    
    // All snapshots (for log display)
    snapshots: BattleStateSnapshot[];
    
    // Playback controls
    play: () => void;
    pause: () => void;
    reset: () => void;
    goTo: (index: number) => void;
    next: () => void;
    prev: () => void;
    nextTurn: () => void;
    prevTurn: () => void;
}

/**
 * Battle replay hook - state machine version
 * 
 * Core idea: precompute all state snapshots and read them directly during playback
 */
export function useBattleReplay(battleData: BattleSimulationResult | null): UseBattleReplayReturn {
    const { t } = useTranslation();
    const [replayState, setReplayState] = useState<ReplayState>('idle');
    const [currentIndex, setCurrentIndex] = useState(0);
    const playIntervalRef = useRef<ReturnType<typeof setInterval> | null>(null);
    const eventIdCounter = useRef(0);

    // ===== Step 1: Parse the raw data into an event list =====
    const events = useMemo(() => {
        if (!battleData) return [];
        
        const allEvents: ReplayEvent[] = [];
        let globalEventIndex = 0;
        let timestamp = 0;
        
        const processSubSkillResult = (
            result: SubSkillResult,
            turn: number,
            phase: 'turn_start' | 'turn_end' | 'action_start' | 'action_end' | 'action',
            skillId?: number
        ) => {
            const isPassive = result.subSkillResultType === SubSkillResultType.Passive;
            const hasHpChange = result.changeHp !== 0;
            const hasAddEffects = (result.addEffectGroups?.length ?? 0) > 0;
            const isMiss = result.hitType === HitType.Miss;
            const isShieldBreak = result.hitType === HitType.ShieldBreak || result.hitType === HitType.ShieldBreakCritical;
            
            // Damage/heal/Miss/shield-break events
            if (hasHpChange || isMiss || isShieldBreak) {
                const isHeal = result.skillDisplayType === SkillDisplayType.Heal || 
                               result.skillDisplayType === SkillDisplayType.SilenceHeal;
                const eventType = isHeal ? 'heal' : 'damage';
                // changeHp is 0 on Miss, otherwise computed from the type
                const changeHpValue = isMiss ? 0 : (isHeal ? Math.abs(result.changeHp) : -Math.abs(result.changeHp));
                
                allEvents.push({
                    id: `event_${turn}_${globalEventIndex++}`,
                    turn,
                    type: eventType,
                    sourceGuid: result.attackUnitGuid,
                    targetGuid: result.targetUnitGuid,
                    skillId,
                    skillDisplayType: result.skillDisplayType,
                    changeHp: changeHpValue,
                    hitType: result.hitType,
                    targetRemainHp: result.targetRemainHp,
                    isTurnPassive: isPassive && (phase === 'turn_start' || phase === 'turn_end'),
                    passivePhase: isPassive ? phase : undefined,
                    subSkillResults: [result],
                    addEffectGroups: result.addEffectGroups,
                    removeEffectGroups: result.removeEffectGroups,
                    eventIndex: allEvents.length,
                    timestamp: timestamp++
                });
                // No separate effect event is generated on shield break (already included in the damage event)
                return;
            }
            
            // Add effect events
            if (hasAddEffects) {
                allEvents.push({
                    id: `effect_${turn}_${globalEventIndex++}`,
                    turn,
                    type: isPassive ? 'passive' : 'effect',
                    sourceGuid: result.attackUnitGuid,
                    targetGuid: result.targetUnitGuid,
                    skillId,
                    skillDisplayType: result.skillDisplayType,
                    isTurnPassive: isPassive && (phase === 'turn_start' || phase === 'turn_end'),
                    passivePhase: isPassive ? phase : undefined,
                    subSkillResults: [result],
                    addEffectGroups: result.addEffectGroups,
                    removeEffectGroups: result.removeEffectGroups,
                    eventIndex: allEvents.length,
                    timestamp: timestamp++
                });
            } else if (isPassive && !hasHpChange && !isMiss) {
                allEvents.push({
                    id: `passive_${turn}_${globalEventIndex++}`,
                    turn,
                    type: 'passive',
                    sourceGuid: result.attackUnitGuid,
                    targetGuid: result.targetUnitGuid,
                    skillId,
                    skillDisplayType: result.skillDisplayType,
                    isTurnPassive: phase === 'turn_start' || phase === 'turn_end',
                    passivePhase: phase,
                    subSkillResults: [result],
                    eventIndex: allEvents.length,
                    timestamp: timestamp++
                });
            }
        };
        
        battleData.battleLog?.battleSubLogs?.forEach((subLog, turnIndex) => {
            const turn = subLog.turn || turnIndex + 1;
            
            allEvents.push({
                id: `turn_start_${turn}`,
                turn,
                type: 'turn_start',
                eventIndex: allEvents.length,
                timestamp: timestamp++
            });
            
            subLog.turnStartPassiveResults?.forEach(result => {
                processSubSkillResult(result, turn, 'turn_start');
            });
            
            subLog.activeSkillDatas?.forEach((action, actionIndex) => {
                allEvents.push({
                    id: `action_start_${turn}_${actionIndex}`,
                    turn,
                    type: 'action',
                    sourceGuid: action.fromGuid,
                    skillId: action.activeSkillId,
                    eventIndex: allEvents.length,
                    timestamp: timestamp++
                });
                
                action.actionStartSubSkillResults?.forEach(result => {
                    processSubSkillResult(result, turn, 'action_start', action.activeSkillId);
                });
                
                action.subSetSkillResults?.forEach(subSet => {
                    subSet.damageSubSkillResults?.forEach(result => {
                        processSubSkillResult(result, turn, 'action', action.activeSkillId);
                    });
                    subSet.effectSubSkillResults?.forEach(result => {
                        processSubSkillResult(result, turn, 'action', action.activeSkillId);
                    });
                    subSet.passiveSubSkillResults?.forEach(result => {
                        processSubSkillResult(result, turn, 'action', action.activeSkillId);
                    });
                    subSet.tempSubSkillResults?.forEach(result => {
                        processSubSkillResult(result, turn, 'action', action.activeSkillId);
                    });
                    subSet.subSkillResults?.forEach(result => {
                        processSubSkillResult(result, turn, 'action', action.activeSkillId);
                    });
                });
                
                action.actionEndSubSkillResults?.forEach(result => {
                    processSubSkillResult(result, turn, 'action_end', action.activeSkillId);
                });
            });
            
            subLog.turnEndPassiveResults?.forEach(result => {
                processSubSkillResult(result, turn, 'turn_end');
            });
            
            allEvents.push({
                id: `turn_end_${turn}`,
                turn,
                type: 'turn_end',
                eventIndex: allEvents.length,
                timestamp: timestamp++
            });
        });
        
        return allEvents;
    }, [battleData]);
    
    // ===== Step 2: Precompute all state snapshots =====
    const snapshots = useMemo(() => {
        if (!battleData || events.length === 0) return [];
        
        // Create the initial character states
        const createInitialCharacters = () => {
            const charMap = new Map<string, CharacterState>();
            battleData.battleCharacterReports?.forEach(report => {
                const state: CharacterState = {
                    id: `${report.groupType}-${report.battleCharacterGuid}`,
                    guid: report.battleCharacterGuid,
                    unitId: report.unitId,
                    unitType: report.unitType,
                    name: report.playerName || t('BATTLE_UNIT_CHARACTER', [report.unitId]),
                    level: report.characterLevel,
                    groupType: report.groupType,
                    maxHp: report.maxHp,
                    currentHp: report.maxHp,
                    isDead: false,
                    effectGroups: []
                };
                charMap.set(state.id, state);
            });
            return charMap;
        };
        
        // Helper: find a character
        const findCharacter = (charMap: Map<string, CharacterState>, guid: number) => {
            for (const char of charMap.values()) {
                if (char.guid === guid) return char;
            }
            return undefined;
        };
        
        // Helper: clone the character Map
        const cloneCharacters = (charMap: Map<string, CharacterState>) => {
            const cloned = new Map<string, CharacterState>();
            charMap.forEach((char, key) => {
                cloned.set(key, {
                    ...char,
                    effectGroups: char.effectGroups.map(eg => ({
                        ...eg,
                        effects: eg.effects.map(e => ({ ...e }))
                    }))
                });
            });
            return cloned;
        };
        
        // Helper: apply an effect group
        const applyEffectGroups = (
            charMap: Map<string, CharacterState>,
            targetGuid: number,
            effectGroups: EffectGroup[],
            isRemove: boolean
        ) => {
            const target = findCharacter(charMap, targetGuid);
            if (!target) return;
            
            if (isRemove) {
                const removeIds = effectGroups.map(eg => eg.effectGroupId);
                target.effectGroups = target.effectGroups.filter(g => !removeIds.includes(g.effectGroupId));
            } else {
                for (const eg of effectGroups) {
                    const existingIndex = target.effectGroups.findIndex(g => g.effectGroupId === eg.effectGroupId);
                    const newGroup: ActiveEffectGroup = {
                        effectGroupId: eg.effectGroupId,
                        skillCategory: eg.skillCategory,
                        effectTurn: eg.effectTurn,
                        effects: eg.effects.map(e => ({
                            effectType: e.effectType,
                            effectValue: e.effectValue,
                            effectCount: e.effectCount
                        })),
                        granterGuid: eg.granterGuid
                    };
                    if (existingIndex >= 0) {
                        target.effectGroups[existingIndex] = newGroup;
                    } else {
                        target.effectGroups.push(newGroup);
                    }
                }
            }
        };
        
        // Precompute all snapshots
        const result: BattleStateSnapshot[] = [];
        const currentChars = createInitialCharacters();
        let turnEventIndex = 0;
        let currentTurn = 1;
        
        events.forEach((event, index) => {
            // Detect turn changes
            if (event.turn !== currentTurn) {
                currentTurn = event.turn;
                turnEventIndex = 0;
            }
            
            // Apply the event to the current state
            if ((event.type === 'damage' || event.type === 'heal') && event.changeHp !== undefined) {
                const target = findCharacter(currentChars, event.targetGuid!);
                if (target) {
                    const newHp = Math.max(0, Math.min(target.maxHp, target.currentHp + event.changeHp));
                    target.currentHp = newHp;
                    target.isDead = newHp <= 0;
                }
            }
            
            // Apply the effect group
            if (event.addEffectGroups?.length) {
                applyEffectGroups(currentChars, event.targetGuid!, event.addEffectGroups, false);
            }
            if (event.removeEffectGroups?.length) {
                applyEffectGroups(currentChars, event.targetGuid!, event.removeEffectGroups, true);
            }
            
            // Generate this step's damage events (for animation)
            const activeDamageEvents: DamageEvent[] = [];
            if ((event.type === 'damage' || event.type === 'heal') && event.changeHp !== undefined) {
                const target = findCharacter(currentChars, event.targetGuid!);
                if (target) {
                    activeDamageEvents.push({
                        id: `dmg_${eventIdCounter.current++}`,
                        sourceGuid: event.sourceGuid ?? 0,
                        targetGuid: event.targetGuid!,
                        targetGroupType: target.groupType,
                        value: event.changeHp,
                        isCrit: event.hitType === HitType.Critical || 
                                event.hitType === HitType.Shield1Critical ||
                                event.hitType === HitType.Shield2Critical ||
                                event.hitType === HitType.ShieldBreakCritical,
                        skillId: event.skillId || 0,
                        timestamp: Date.now()
                    });
                }
            }
            
            // Create the snapshot (clone the current state)
            result.push({
                index,
                turn: event.turn,
                eventIndex: turnEventIndex,
                characters: cloneCharacters(currentChars),
                activeDamageEvents,
                event
            });
            
            turnEventIndex++;
        });
        
        return result;
    }, [battleData, events, t]);
    
    // ===== Step 3: Playback control logic =====
    const totalEvents = snapshots.length;
    const currentSnapshot = snapshots[currentIndex] || null;
    
    // Play
    const play = useCallback(() => {
        if (replayState === 'playing') return;
        setReplayState('playing');
        
        playIntervalRef.current = setInterval(() => {
            setCurrentIndex(prev => {
                if (prev >= totalEvents - 1) {
                    setReplayState('ended');
                    if (playIntervalRef.current) {
                        clearInterval(playIntervalRef.current);
                        playIntervalRef.current = null;
                    }
                    return prev;
                }
                return prev + 1;
            });
        }, 1000);
    }, [replayState, totalEvents]);
    
    // Pause
    const pause = useCallback(() => {
        setReplayState('paused');
        if (playIntervalRef.current) {
            clearInterval(playIntervalRef.current);
            playIntervalRef.current = null;
        }
    }, []);
    
    // Reset
    const reset = useCallback(() => {
        setReplayState('idle');
        setCurrentIndex(0);
        if (playIntervalRef.current) {
            clearInterval(playIntervalRef.current);
            playIntervalRef.current = null;
        }
    }, []);
    
    // Jump to the given index
    const goTo = useCallback((index: number) => {
        setCurrentIndex(Math.max(0, Math.min(index, totalEvents - 1)));
    }, [totalEvents]);
    
    // Next event
    const next = useCallback(() => {
        setCurrentIndex(prev => Math.min(prev + 1, totalEvents - 1));
    }, [totalEvents]);
    
    // Previous event
    const prev = useCallback(() => {
        setCurrentIndex(prev => Math.max(prev - 1, 0));
    }, []);
    
    // Next turn
    const nextTurn = useCallback(() => {
        const currentTurn = currentSnapshot?.turn ?? 1;
        // Find the first event of the next turn
        const nextIndex = snapshots.findIndex(s => s.turn > currentTurn);
        if (nextIndex >= 0) {
            setCurrentIndex(nextIndex);
        } else {
            setCurrentIndex(totalEvents - 1);
        }
    }, [currentSnapshot?.turn, snapshots, totalEvents]);
    
    // Previous turn
    const prevTurn = useCallback(() => {
        const currentTurn = currentSnapshot?.turn ?? 1;
        if (currentTurn <= 1) {
            setCurrentIndex(0);
            return;
        }
        // Find the first event of the current turn, then step back one
        const currentTurnFirstIndex = snapshots.findIndex(s => s.turn === currentTurn);
        if (currentTurnFirstIndex > 0) {
            // Find the first event of the previous turn
            const prevTurn = currentTurn - 1;
            const prevTurnFirstIndex = snapshots.findIndex(s => s.turn === prevTurn);
            setCurrentIndex(Math.max(0, prevTurnFirstIndex));
        }
    }, [currentSnapshot?.turn, snapshots]);
    
    // Clear the timer
    useEffect(() => {
        return () => {
            if (playIntervalRef.current) {
                clearInterval(playIntervalRef.current);
            }
        };
    }, []);
    
    // Reset when the battle data changes
    useEffect(() => {
        setCurrentIndex(0);
        setReplayState('idle');
    }, [battleData]);
    
    return {
        // State machine
        replayState,
        currentIndex,
        totalEvents,
        
        // Current state
        currentSnapshot,
        currentTurn: currentSnapshot?.turn ?? 1,
        characters: currentSnapshot?.characters ?? new Map(),
        currentEvent: currentSnapshot?.event ?? null,
        activeDamageEvents: currentSnapshot?.activeDamageEvents ?? [],
        
        // All snapshots
        snapshots,
        
        // Control methods
        play,
        pause,
        reset,
        goTo,
        next,
        prev,
        nextTurn,
        prevTurn
    };
}
