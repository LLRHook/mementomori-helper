/// <reference types="vite/client" />
import { useEffect, useLayoutEffect, useRef, useState, type RefObject } from "react"

import { ToastList } from "@/components/ui/toast-list"
import { toastProgress } from "@/hooks/use-toast"

import { exampleFile, readBlock, type Report } from "./check"
import type { Reply } from "./worker"
import Reader from "./worker?worker&inline"
import "./style.css"

const english = {
    choose: "Choose a file", title: "Check JSON Lines",
    subtitle: "Find broken rows before you import a file. Your file stays on this device.",
    sample: "Try 10,000 sample rows", cancel: "Stop check", stop: "Check stopped",
    help: "Choose a plain UTF-8 file with one JSON value per line. Blank lines count as errors. Lines over 1 MiB are left unchecked.",
    labels: { blank: "Blank line", encoding: "Invalid UTF-8", syntax: "Invalid JSON", oversized: "Over 1 MiB" },
    report: "Check results", local: "Selected file", demo: "Example", line: "Line", reason: "Reason",
    checked: "All lines", valid: "Valid", review: "Check these", done: "Check complete",
    reading: "Reading lines…", error: "Could not read this file. Choose a local copy and try again.",
    close: "Dismiss", toast: "Message", region: "Messages ({hotkey})", empty: "This file has no lines.",
    clean: "Every line contains one valid JSON value.", save: "Save report", limited: "Showing the first 100 affected rows.",
    note: "The report contains counts, line numbers and reasons. File names and contents are omitted.",
}
const chinese: typeof english = {
    choose: "选择文件", title: "检查 JSON Lines 文件",
    subtitle: "导入数据前先定位有问题的行。文件仅在本机处理。",
    sample: "试用一万行示例", cancel: "停止检查", stop: "已停止检查",
    help: "请使用未压缩的 UTF-8 文件，每行一个 JSON 值。空行计为错误。超过 1 MiB 的行会跳过并标记。",
    labels: { blank: "空行", encoding: "无效的 UTF-8", syntax: "无效的 JSON", oversized: "超过 1 MiB" },
    report: "检查结果", local: "所选文件", demo: "示例", line: "行号", reason: "原因",
    checked: "总行数", valid: "有效", review: "待检查", done: "检查完成",
    reading: "正在逐行检查…", error: "无法读取这个文件，请选择本地副本再试。",
    close: "关闭", toast: "提示", region: "提示列表 ({hotkey})", empty: "文件为空。",
    clean: "每行都有一个有效的 JSON 值。", save: "保存报告", limited: "仅列出前 100 条需检查的记录。",
    note: "报告仅包含计数、行号与原因，不含文件名或原始内容。",
}

interface Task {
    worker: Worker
    notification?: ReturnType<typeof toastProgress>
}
type Outcome = { state: "reading" | "error" | "stop" } | { state: "done", report: Report }

function download(report: Report) {
    const file = new Blob([JSON.stringify(report, null, 2) + "\n"], { type: "application/json" })
    const url = URL.createObjectURL(file)
    const link = document.createElement("a")
    link.href = url
    link.download = "line-report.json"
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 5000)
}

function stop(active: RefObject<Task | null>) {
    const task = active.current
    active.current = null
    task?.worker.terminate()
    task?.notification?.dismiss()
}

function startRead(
    active: RefObject<Task | null>,
    setOutcome: (outcome: Outcome) => void,
    file: File | null = null,
    t = english,
    notification?: Task["notification"],
) {
    stop(active)
    function finish(value: Outcome) {
        active.current?.worker.terminate()
        active.current = null
        setOutcome(value)
        notification?.finish({
            title: value.state === "done" ? t.done : t.error,
            description: value.state === "done" ? t.review + " · " + (value.report.lines - value.report.valid).toLocaleString() : undefined,
        })
    }

    try {
        const worker = new Reader()
        active.current = { worker, notification }
        // 文件读取留在页面端，避免部分浏览器禁止本地 Worker 读取 Blob。
        // Worker 确认后才发送下一个块，最多有一个块在途。
        const input = file ?? exampleFile()
        let offset = 0
        async function next() {
            try {
                const block = await readBlock(input, offset)
                if (active.current?.worker !== worker) return
                offset += block.data.byteLength
                worker.postMessage(block, [block.data])
            } catch {
                if (active.current?.worker === worker) finish({ state: "error" })
            }
        }
        worker.onmessage = ({ data }: MessageEvent<Reply>) => {
            if (active.current?.worker !== worker) return
            if (data.kind === "progress") {
                const percent = Math.floor(100 * offset / input.size)
                notification?.report(percent + "% · " + t.checked + " " + data.rows)
                void next()
            } else if (data.kind === "result") {
                finish({ state: "done", report: data.report })
            } else {
                finish({ state: "error" })
            }
        }
        worker.onerror = worker.onmessageerror = () => {
            if (active.current?.worker === worker) finish({ state: "error" })
        }
        void next()
    } catch {
        finish({ state: "error" })
    }
}

export function App() {
    const [zh, setZh] = useState(navigator.language.startsWith("zh"))
    const t = zh ? chinese : english
    const [picked, setPicked] = useState(false)
    const [outcome, setOutcome] = useState<Outcome>({ state: "reading" })
    const input = useRef<HTMLInputElement>(null)
    const active = useRef<Task | null>(null)

    function check(file: File | null) {
        setPicked(Boolean(file))
        setOutcome({ state: "reading" })
        startRead(active, setOutcome, file, t, toastProgress({ title: t.reading }))
    }

    useEffect(() => {
        document.documentElement.lang = zh ? "zh-Hans" : "en"
        document.title = t.title + " · Linecheck"
    }, [t, zh])

    // 在页面可以选择文件前启动示例，避免延迟的初始任务覆盖用户的选择。
    useLayoutEffect(() => {
        startRead(active, setOutcome)
        return () => stop(active)
    }, [])

    const report = outcome.state === "done" ? outcome.report : null
    const format = new Intl.NumberFormat(zh ? "zh-CN" : "en-US")
    const total = report ? report.lines - report.valid : 0
    return <>
        <header>
            <strong><span className="mark" aria-hidden="true"><i /><i /><i /></span>Linecheck</strong>
            <button className="text" type="button" lang={zh ? "en" : "zh-Hans"}
                disabled={outcome.state === "reading"} onClick={() => setZh(!zh)}>
                {zh ? "English" : "中文"}
            </button>
        </header>
        <main>
            <section aria-labelledby="start">
                <h1 id="start">{t.title}</h1>
                <p className="lead">{t.subtitle}</p>
                <input ref={input} type="file" hidden onChange={event => {
                    const file = event.target.files?.[0]
                    event.target.value = ""
                    if (file) check(file)
                }} />
                <button type="button" className="primary" onClick={() => input.current?.click()}>{t.choose}</button>
                <button type="button" className="text" onClick={() => check(null)}>{t.sample}</button>
                <p className="aside">{t.help}</p>
            </section>
            <section aria-labelledby="heading" className="paper">
                <div className="rule">
                    <h2 id="heading">{t.report}</h2>
                    <span>{picked ? t.local : t.demo}</span>
                </div>
                <div className="sr-only" role="status">{t[outcome.state]} {report?.lines}</div>
                {!report ? <div className="message">
                    <p>{t[outcome.state]}</p>
                    {outcome.state === "reading" && <button type="button" className="text" onClick={() => {
                        stop(active)
                        setOutcome({ state: "stop" })
                    }}>{t.cancel}</button>}
                </div> : <>
                    <dl>
                        <div><dt>{t.checked}</dt><dd>{format.format(report.lines)}</dd></div>
                        <div><dt>{t.valid}</dt><dd>{format.format(report.valid)}</dd></div>
                        <div><dt>{t.review}</dt><dd className={total ? "warn" : ""}>{format.format(total)}</dd></div>
                    </dl>
                    {total > 0 ? <>
                        <div className="table" tabIndex={report.first.length > 5 ? 0 : undefined}>
                            <table>
                                <thead><tr><th scope="col">{t.line}</th><th scope="col">{t.reason}</th></tr></thead>
                                <tbody>{report.first.map(row =>
                                    <tr key={row.line}><td>{row.line}</td><td>{t.labels[row.reason]}</td></tr>)}</tbody>
                            </table>
                        </div>
                        {total > report.first.length && <p className="aside">{t.limited}</p>}
                    </> : <p className="message">{report.lines ? t.clean : t.empty}</p>}
                    <div className="foot">
                        <p className="aside">{t.note}</p>
                        <button type="button" className="outline" onClick={() => download(report)}>{t.save}</button>
                    </div>
                </>}
            </section>
        </main>
        <ToastList closeLabel={t.close} regionLabel={t.toast} viewportLabel={t.region} />
    </>
}
