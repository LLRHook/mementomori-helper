import assert from "node:assert/strict"
import test from "node:test"

import { createToastStore, reducer } from "../src/hooks/toast-store.ts"

// 使用虚拟计时器，既能检查待执行任务数，也能直接触发回调。
function setup(t) {
    const pending = new Map()
    let scheduled = 0
    t.mock.method(globalThis, "setTimeout", (callback, delay) => {
        assert.equal(delay, 1_000_000)
        pending.set(++scheduled, callback)
        return scheduled
    })
    t.mock.method(globalThis, "clearTimeout", (id) => pending.delete(id))

    const store = createToastStore()
    return {
        ...store,
        pending,
        scheduled: () => scheduled,
        flush() {
            for (const [id, callback] of [...pending]) {
                pending.delete(id)
                callback()
            }
        },
    }
}

test("连续替换 10000 条通知，最多保留一个计时器，最终仅清理一次", (t) => {
    const store = setup(t)
    let changes = 0
    store.subscribe(() => changes++)
    for (let i = 0; i < 10_000; i++) {
        const item = store.toast({ title: String(i) })
        assert.equal(store.pending.size, 0)
        item.dismiss()
        assert.equal(store.pending.size, 1)
    }
    assert.equal(store.getSnapshot().toasts.length, 1)
    assert.equal(store.getSnapshot().toasts[0].title, "9999")
    assert.equal(changes, 20_000)
    store.flush()
    assert.deepEqual(store.getSnapshot().toasts, [])
    assert.equal(changes, 20_001)
})

test("旧句柄和重复关闭不会创建任务、替换快照或通知订阅者", (t) => {
    const store = setup(t)
    const old = store.toast({ title: "A" })
    const closeOld = store.getSnapshot().toasts[0].onOpenChange
    store.toast({ title: "B" })
    const active = store.getSnapshot()
    let changes = 0
    store.subscribe(() => changes++)
    old.dismiss()
    old.update({ title: "C" })
    closeOld(false)
    assert.equal(store.getSnapshot(), active)
    assert.equal(changes, 0)
    assert.equal(store.scheduled(), 0)
    active.toasts[0].onOpenChange(true)
    assert.equal(store.getSnapshot(), active)
    active.toasts[0].onOpenChange(false)
    assert.equal(active.toasts[0].open, true)
    const closed = store.getSnapshot()
    assert.equal(closed.toasts[0].open, false)
    store.dismiss()
    assert.equal(store.getSnapshot(), closed)
    assert.equal(changes, 1)
    assert.equal(store.scheduled(), 1)
    store.flush()
    store.dismiss()
    assert.equal(changes, 2)
    assert.equal(store.scheduled(), 1)
})

test("更新保留原截止时间，重新打开取消清理，再次关闭重新计时", (t) => {
    const store = setup(t)
    const item = store.toast({ title: "A" })
    store.dismiss()
    item.update({ description: "B" })
    assert.equal(store.scheduled(), 1)
    assert.equal(store.getSnapshot().toasts[0].description, "B")
    item.update({ open: true })
    assert.equal(store.pending.size, 0)
    store.flush()
    assert.equal(store.getSnapshot().toasts[0].id, item.id)
    item.update({ open: false })
    assert.equal(store.scheduled(), 2)
    store.flush()
    assert.deepEqual(store.getSnapshot().toasts, [])
})

test("订阅者读取最新快照，取消订阅后不再收到通知", (t) => {
    const store = setup(t)
    const snapshots = []
    const unsubscribe = store.subscribe(() => snapshots.push(store.getSnapshot()))
    const item = store.toast({ title: "A" })
    assert.equal(snapshots[0], store.getSnapshot())
    unsubscribe()
    item.update({ title: "B" })
    assert.equal(snapshots.length, 1)
    assert.equal(snapshots[0].toasts[0].title, "A")
    assert.equal(store.getSnapshot().toasts[0].title, "B")
})

test("单独执行 reducer 不创建计时器，过期的移除操作不改变状态", (t) => {
    const store = setup(t)
    const state = { toasts: [{ id: "a", open: true }] }
    const next = reducer(state, { type: "DISMISS_TOAST" })
    assert.equal(next.toasts[0].open, false)
    assert.equal(store.scheduled(), 0)
    assert.equal(reducer(next, { type: "REMOVE_TOAST", toastId: "b" }), next)
    assert.deepEqual(reducer(next, { type: "REMOVE_TOAST" }).toasts, [])
})

function frames(t) {
    const waiting = new Map()
    let count = 0
    const request = globalThis.requestAnimationFrame
    const cancel = globalThis.cancelAnimationFrame
    globalThis.requestAnimationFrame = (fn) => {
        waiting.set(count, fn)
        return count++
    }
    globalThis.cancelAnimationFrame = (id) => waiting.delete(id)
    t.after(() => {
        if (request) globalThis.requestAnimationFrame = request
        else delete globalThis.requestAnimationFrame
        if (cancel) globalThis.cancelAnimationFrame = cancel
        else delete globalThis.cancelAnimationFrame
    })
    return {
        waiting,
        count: () => count,
        step() {
            const work = [...waiting.values()]
            waiting.clear()
            for (const fn of work) fn()
        },
    }
}

test("相同字段不产生新快照，移除可选字段仍然会通知", (t) => {
    const store = setup(t)
    const item = store.toast({ title: "A", description: "B" })
    const before = store.getSnapshot()
    let calls = 0
    store.subscribe(() => calls++)
    for (let i = 0; i < 10_000; i++) item.update({ title: "A", open: true })
    assert.equal(store.getSnapshot(), before)
    assert.equal(calls, 0)
    item.update({ description: undefined })
    assert.equal(calls, 1)
    assert.equal(store.getSnapshot().toasts[0].description, undefined)
})

test("一万行进度仅发布一帧，完成后恢复默认显示时间", (t) => {
    const store = setup(t)
    const raf = frames(t)
    const events = []
    store.subscribe(() => events.push(store.getSnapshot().toasts[0]))
    const job = store.progress({ title: "导入" })
    assert.equal(events[0].duration, Infinity)
    for (let row = 1; row <= 10_000; row++) job.report(String(row))
    assert.equal(raf.count(), 1)
    assert.equal(events.length, 1)
    raf.step()
    assert.equal(events[1].description, "10000")
    job.report("10000")
    raf.step()
    assert.equal(events.length, 2)
    job.report("保存")
    const success = job.finish({ title: "已完成" })
    assert.equal(raf.waiting.size, 0)
    assert.equal(success.id, events[2].id)
    assert.equal(events[2].duration, undefined)
    assert.notEqual(events[0].id, events[2].id)
    job.report("延迟的消息")
    job.dismiss()
    job.finish({ title: "过期" })
    assert.equal(raf.waiting.size, 0)
    assert.equal(events.length, 3)
    assert.equal(events[2].title, "已完成")
    assert.equal(store.pending.size, 0)
})

test("进度被替换或手动关闭后，不显示旧进度或完成提示", (t) => {
    const store = setup(t)
    const raf = frames(t)
    const first = store.progress({ title: "第一份" })
    first.report("1")
    const late = [...raf.waiting.values()][0]
    const second = store.progress({ title: "第二份" })
    assert.equal(raf.waiting.size, 0)
    const snapshot = store.getSnapshot()
    late()
    first.report("迟到")
    assert.equal(first.finish({ title: "过期" }), undefined)
    assert.equal(store.getSnapshot(), snapshot)
    second.report("2")
    snapshot.toasts[0].onOpenChange(false)
    assert.equal(raf.waiting.size, 0)
    assert.equal(second.finish({ title: "隐藏" }), undefined)
    assert.equal(store.pending.size, 1)
    store.flush()
    second.report("3")
    assert.equal(raf.waiting.size, 0)
    assert.deepEqual(store.getSnapshot().toasts, [])
})

test("订阅者在回调里替换消息，不会让已结束的任务占用下一帧", (t) => {
    const store = setup(t)
    const raf = frames(t)
    const stop = store.subscribe(() => {
        stop()
        store.toast({ title: "替代提示" })
    })
    const old = store.progress({ title: "开始" })
    old.report("迟到")
    old.finish({ title: "完成" })
    assert.equal(raf.count(), 0)
    assert.equal(store.getSnapshot().toasts[0].title, "替代提示")
})
