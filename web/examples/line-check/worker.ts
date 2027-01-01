import { createChecker, type Report } from "./check"

export type Reply =
    | { kind: "progress", rows: number }
    | { kind: "result", report: Report }
    | { kind: "error" }

const check = createChecker()

function send(reply: Reply) {
    self.postMessage(reply)
}

self.onmessage = ({ data }: MessageEvent<{ data: ArrayBuffer, last: boolean }>) => {
    try {
        const report = check(new Uint8Array(data.data), data.last)
        if (data.last) send({ kind: "result", report })
        else send({ kind: "progress", rows: report.lines })
    } catch {
        send({ kind: "error" })
    }
}
