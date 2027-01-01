import assert from "node:assert/strict"
import test from "node:test"

import { createChecker, readBlock, exampleFile, LINE_LIMIT, DETAILS_LIMIT } from "../examples/line-check/check.ts"

const silence = () => {}

async function checkLines(file, notify, block) {
    const check = createChecker()
    let offset = 0
    for (;;) {
        const part = await readBlock(file, offset, block)
        offset += part.data.byteLength
        const report = check(new Uint8Array(part.data), part.last)
        notify(report.lines, part.last ? 100 : Math.floor(100 * offset / file.size))
        if (part.last) return report
    }
}

test("跨块的多字节字符、各种 JSON 值、末行和换行符", async () => {
    const raw = '{"名":"张🌆"}\r\n[1,2]\n2\ntrue\nfalse\nnull\n"一行\\n两行"'
    for (const ending of ["", "\n", "\r\n"]) {
        for (const step of [1, 2, 5, 11, 19, 65536]) {
            const progress = []
            const out = await checkLines(new Blob([raw, ending]), (n, p) => progress.push([n, p]), step)
            assert.equal(out.valid, 7)
            assert.equal(out.lines, 7)
            assert.deepEqual(out.first, [])
            assert.deepEqual(progress.at(-1), [7, 100])
            assert.ok(progress.every(([n, p], i) => !i ||
                (n >= progress[i - 1][0] && p >= progress[i - 1][1])))
        }
    }
})

test("空文件没有记录，空白行不会被跳过", async () => {
    assert.equal((await checkLines(new Blob(), silence)).lines, 0)
    for (const step of [1, 2, 1024]) {
        const out = await checkLines(new Blob(["\n \t \r\n\n"]), silence, step)
        assert.equal(out.lines, 3)
        assert.equal(out.issues.blank, 3)
    }
    await assert.rejects(checkLines(new Blob(), silence, 0), RangeError)
})

test("跳过过长的一行后继续检查，按 UTF-8 字节统计", async () => {
    const base = "字".repeat(Math.floor((LINE_LIMIT - 2) / 3))
    const row = JSON.stringify(base)
    const rest = " ".repeat(LINE_LIMIT - new TextEncoder().encode(row).length)
    const huge = new Blob([row, rest, "\n", row, rest, " \n", "true\n", " ".repeat(LINE_LIMIT * 3)])
    for (const step of [64 * 1024, LINE_LIMIT + 1, huge.size]) {
        const out = await checkLines(huge, silence, step)
        assert.equal(out.valid, 2)
        assert.equal(out.lines, 4)
        assert.equal(out.issues.oversized, 2)
        assert.deepEqual(out.first.map(x => x.line), [2, 4])
    }
})

test("BOM、多余逗号和损坏的 UTF-8 有准确行号，原文不进入报告", async () => {
    const file = new Blob(["\uFEFF{}\ntrue\n", new Uint8Array([0xff]), '\n{"private":44,}\nnull\n'])
    const out = await checkLines(file, silence, 2)
    assert.equal(out.valid, 2)
    assert.equal(out.lines, 5)
    assert.deepEqual(out.first, [
        { line: 1, reason: "syntax" },
        { line: 3, reason: "encoding" },
        { line: 4, reason: "syntax" },
    ])
    assert.equal(JSON.stringify(out).includes("private"), false)
})

test("十万条错误最多保留一百个行号", async () => {
    const out = await checkLines(new Blob(["\n".repeat(100000)]), silence)
    assert.equal(out.first.length, DETAILS_LIMIT)
    assert.equal(out.issues.blank, 100000)
    assert.equal(out.first.at(-1).line, 100)
})

test("示例中仅有三条问题记录", async () => {
    const out = await checkLines(exampleFile(), silence)
    assert.equal(out.lines, 10000)
    assert.equal(out.valid, 9997)
    assert.deepEqual(out.first.map(x => x.line), [40, 106, 8801])
})

test("整块与跨块逐字节处理都能在错误行之后恢复", async () => {
    const rows = ['"é雪"', '{}', ' ', '9', '{"字":', '"\\n"', '[]', 'null', '1,2']
    const file = new Blob([rows.join("\n"), "\n", new Uint8Array([0xc0, 0x80]), "\ntrue"])
    const expected = {
        lines: 11, valid: 7,
        issues: { blank: 1, syntax: 2, encoding: 1, oversized: 0 },
        first: [
            { line: 3, reason: "blank" }, { line: 5, reason: "syntax" },
            { line: 9, reason: "syntax" }, { line: 10, reason: "encoding" },
        ],
    }
    for (let size = 1; size <= file.size; size++) {
        assert.deepEqual(await checkLines(file, silence, size), expected)
    }
})
