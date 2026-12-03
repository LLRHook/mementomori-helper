import { useState, useCallback } from 'react';
import { battleLogApi, BattleLogSummary } from '@/api/battle-log-api';
import { BattleSimulationResult } from '@/api/generated/battleSimulationResult';
import { toast } from '@/hooks/use-toast';
import { useTranslation } from '@/hooks/useTranslation';

interface UseBattleLogOptions {
    pageSize?: number;
}

export function useBattleLog(options: UseBattleLogOptions = {}) {
    const { pageSize = 20 } = options;
    const { t } = useTranslation();

    const [logs, setLogs] = useState<BattleLogSummary[]>([]);
    const [loading, setLoading] = useState(false);
    const [selectedLog, setSelectedLog] = useState<BattleSimulationResult | null>(null);
    const [detailLoading, setDetailLoading] = useState(false);
    const [isModalOpen, setIsModalOpen] = useState(false);
    const [pagination, setPagination] = useState({
        page: 1,
        pageSize,
        total: 0,
        totalPages: 0
    });

    /**
     * Load the battle log list
     */
    const loadLogs = useCallback(async (params: {
        battleType?: number;
        page?: number;
        startDate?: string;
        endDate?: string;
    } = {}) => {
        setLoading(true);
        try {
            const response = await battleLogApi.getList({
                ...params,
                pageSize
            });
            setLogs(response.data);
            setPagination(response.pagination);
        } catch (error) {
            console.error('Failed to load battle logs:', error);
            toast({
                title: t('BATTLE_LOG_LOAD_FAILED_TITLE'),
                description: t('BATTLE_LOG_LIST_FAILED_DESC'),
                variant: 'destructive'
            });
        } finally {
            setLoading(false);
        }
    }, [pageSize, t]);

    /**
     * View battle log details
     */
    const viewLogDetail = useCallback(async (battleToken: string) => {
        setDetailLoading(true);
        try {
            const detail = await battleLogApi.getDetail(battleToken);
            const battleData = JSON.parse(detail.battleDataJson) as BattleSimulationResult;
            setSelectedLog(battleData);
            setIsModalOpen(true);
        } catch (error) {
            console.error('Failed to load battle log detail:', error);
            toast({
                title: t('BATTLE_LOG_LOAD_FAILED_TITLE'),
                description: t('BATTLE_LOG_DETAIL_FAILED_DESC'),
                variant: 'destructive'
            });
        } finally {
            setDetailLoading(false);
        }
    }, []);

    /**
     * Delete a battle log
     */
    const deleteLog = useCallback(async (battleToken: string) => {
        try {
            await battleLogApi.delete(battleToken);
            toast({
                title: t('BATTLE_LOG_DELETE_SUCCESS_TITLE'),
                description: t('BATTLE_LOG_DELETE_SUCCESS_DESC')
            });
            // Refresh the list
            await loadLogs({ page: pagination.page });
        } catch (error) {
            console.error('Failed to delete battle log:', error);
            toast({
                title: t('BATTLE_LOG_DELETE_FAILED_TITLE'),
                description: t('BATTLE_LOG_DELETE_FAILED_DESC'),
                variant: 'destructive'
            });
        }
    }, [loadLogs, pagination.page]);

    /**
     * Close the dialog
     */
    const closeModal = useCallback(() => {
        setIsModalOpen(false);
        setSelectedLog(null);
    }, []);

    return {
        logs,
        loading,
        selectedLog,
        detailLoading,
        isModalOpen,
        pagination,
        loadLogs,
        viewLogDetail,
        deleteLog,
        closeModal
    };
}
