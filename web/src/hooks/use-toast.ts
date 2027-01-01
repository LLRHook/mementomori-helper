import { useSyncExternalStore } from "react"

import { createToastStore } from "./toast-store"

export { reducer } from "./toast-store"

const store = createToastStore()
export const { toast } = store

export function useToast() {
    const state = useSyncExternalStore(store.subscribe, store.getSnapshot, store.getSnapshot)
    return { ...state, toast, dismiss: store.dismiss }
}
