export type Issue = "blank" | "syntax" | "encoding" | "oversized"

export interface Report {
    lines: number
    valid: number
    issues: Record<Issue, number>
    first: { line: number, reason: Issue }[]
}

export const LINE_LIMIT = 1024 * 1024
export const DETAILS_LIMIT = 100

// 保留 BOM，交由 JSON.parse 拒绝。无效的 UTF-8 不能悄悄变成替换字符。
const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true })

function inspect(text: string): Issue | undefined {
    if (/^[\t\r ]*$/.test(text)) return "blank"
    try {
        JSON.parse(text)
    } catch {
        return "syntax"
    }
}

// 逐块读取。只在跨块时拼接一行，超出限制后跳到下一个换行符。
export function createChecker() {
    const result: Report = {
        lines: 0, valid: 0,
        issues: { blank: 0, syntax: 0, encoding: 0, oversized: 0 },
        first: [],
    }
    let carry: Uint8Array | undefined
    let length = 0

    function record(reason?: Issue) {
        result.lines++
        if (reason) {
            result.issues[reason]++
            if (result.first.length < DETAILS_LIMIT) result.first.push({ line: result.lines, reason })
        } else {
            result.valid++
        }
    }

    function take(part: Uint8Array, end: boolean) {
        const size = length + part.length
        let bytes = part
        if (size <= LINE_LIMIT && (length || !end)) {
            carry ??= new Uint8Array(LINE_LIMIT)
            carry.set(part, length)
            bytes = carry.subarray(0, size)
        }
        if (!end) {
            length = size
            return
        }
        length = 0
        if (size > LINE_LIMIT) return record("oversized")
        try {
            record(inspect(decoder.decode(bytes)))
        } catch {
            record("encoding")
        }
    }

    // 普通块只解码一次。遇到损坏的 UTF-8 或超长块时逐行定位。
    function complete(data: Uint8Array) {
        let text: string | undefined
        if (data.length <= LINE_LIMIT) {
            try {
                text = decoder.decode(data)
            } catch {
                // 后面按行解码
            }
        }
        let start = 0
        if (text === undefined) {
            for (let end = data.indexOf(10); end !== -1; end = data.indexOf(10, start)) {
                take(data.subarray(start, end), true)
                start = end + 1
            }
        } else {
            for (let end = text.indexOf("\n"); end !== -1; end = text.indexOf("\n", start)) {
                record(inspect(text.slice(start, end)))
                start = end + 1
            }
        }
    }

    return (data: Uint8Array, last: boolean) => {
        let start = 0
        const stop = data.lastIndexOf(10) + 1
        if (length && stop > 0) {
            const end = data.indexOf(10)
            take(data.subarray(0, end), true)
            start = end + 1
        }
        if (start < stop) complete(data.subarray(start, stop))
        if (stop < data.length) take(data.subarray(stop), last)
        return result
    }
}

export async function readBlock(file: Blob, offset: number, block = 256 * 1024) {
    if (!Number.isSafeInteger(block) || block < 1) throw new RangeError("block")
    const data = await file.slice(offset, offset + block).arrayBuffer()
    if (!data.byteLength && offset < file.size) throw new Error("读取失败")
    return { data, last: offset + data.byteLength === file.size }
}

export function exampleFile() {
    const lines = Array.from({ length: 10000 }, (_, i) => JSON.stringify({ row: i + 1, group: i % 5 }))
    lines[39] = '{"row":40,}'
    lines[105] = ""
    lines[8800] = "[1,2"
    return new Blob([lines.join("\n") + "\n"], { type: "text/plain" })
}
