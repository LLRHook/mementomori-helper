import type { ReactNode } from "react"

import type { ToastActionElement, ToastProps } from "@/components/ui/toast"

const TOAST_REMOVE_DELAY = 1_000_000

interface ToasterToast extends Omit<ToastProps, "title"> {
    id: string
    title?: ReactNode
    description?: ReactNode
    action?: ToastActionElement
}

interface State {
    toasts: ToasterToast[]
}

type Action =
    | { type: "ADD_TOAST"; toast: ToasterToast }
    | { type: "UPDATE_TOAST"; toast: Partial<ToasterToast> }
    | { type: "DISMISS_TOAST"; toastId?: string }
    | { type: "REMOVE_TOAST"; toastId?: string }

// 界面只保留最新一条通知。过期的操作保持快照引用不变，避免触发订阅者。
export function reducer(state: State, action: Action): State {
    const current = state.toasts[0]
    switch (action.type) {
        case "ADD_TOAST":
            return { toasts: [action.toast] }
        case "UPDATE_TOAST":
            if (!current || current.id !== action.toast.id) return state
            return { toasts: [{ ...current, ...action.toast }] }
        case "DISMISS_TOAST":
        case "REMOVE_TOAST":
            if (!current || (action.toastId !== undefined && action.toastId !== current.id)) {
                return state
            }
            if (action.type === "REMOVE_TOAST") return { toasts: [] }
            if (current.open === false) return state
            return { toasts: [{ ...current, open: false }] }
    }
}

export function createToastStore() {
    let state: State = { toasts: [] }
    let count = 0
    let removal: ReturnType<typeof setTimeout> | undefined
    const listeners = new Set<() => void>()

    function subscribe(listener: () => void) {
        listeners.add(listener)
        return () => { listeners.delete(listener) }
    }

    function dispatch(action: Action) {
        const next = reducer(state, action)
        if (next === state) return

        const previous = state.toasts[0]
        const current = next.toasts[0]
        state = next

        // 只有正在退出的通知需要计时。更新文案时沿用原截止时间。
        if (previous?.id !== current?.id || previous?.open !== current?.open) {
            if (removal !== undefined) {
                clearTimeout(removal)
                removal = undefined
            }
            if (current?.open === false) {
                const toastId = current.id
                removal = setTimeout(() => {
                    removal = undefined
                    dispatch({ type: "REMOVE_TOAST", toastId })
                }, TOAST_REMOVE_DELAY)
            }
        }

        listeners.forEach((listener) => listener())
    }

    function dismiss(toastId?: string) {
        dispatch({ type: "DISMISS_TOAST", toastId })
    }

    function toast(props: Omit<ToasterToast, "id">) {
        count = (count + 1) % Number.MAX_SAFE_INTEGER
        const id = count.toString()
        dispatch({
            type: "ADD_TOAST",
            toast: {
                ...props,
                id,
                open: true,
                onOpenChange: (open) => {
                    if (!open) dismiss(id)
                },
            },
        })

        return {
            id,
            dismiss: () => dismiss(id),
            update: (patch: Partial<ToasterToast>) =>
                dispatch({ type: "UPDATE_TOAST", toast: { ...patch, id } }),
        }
    }

    return { getSnapshot: () => state, subscribe, toast, dismiss }
}
