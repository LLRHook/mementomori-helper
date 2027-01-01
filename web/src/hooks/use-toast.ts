import { useSyncExternalStore } from "react"

import { createToastStore } from "./toast-store"

export { reducer } from "./toast-store"

const store = createToastStore()
export const { toast, progress: toastProgress } = store

// 发送端不订阅通知内容，保持命令对象引用不变。
const commands = Object.freeze({ toast, dismiss: store.dismiss })

export function useToast() {
    return commands
}

// 只有渲染通知的组件需要订阅。
export function useToasts() {
    return useSyncExternalStore(store.subscribe, store.getSnapshot, store.getSnapshot).toasts
}
