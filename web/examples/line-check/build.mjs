import { mkdir, writeFile } from "node:fs/promises"
import { dirname, join } from "node:path"
import { fileURLToPath } from "node:url"

import tailwindcss from "@tailwindcss/vite"
import react from "@vitejs/plugin-react"
import { build } from "vite"

// 只打包此示例、通知组件和样式，不加载主应用的入口、配置或静态资源。
const root = dirname(fileURLToPath(import.meta.url))
const result = await build({
    root,
    configFile: false,
    envDir: false,
    publicDir: false,
    plugins: [react(), tailwindcss()],
    resolve: { alias: { "@": join(root, "../../src") } },
    define: { "process.env.NODE_ENV": JSON.stringify("production") },
    build: {
        write: false,
        lib: { entry: join(root, "main.tsx"), formats: ["iife"], name: "Linecheck" },
    },
})
const files = (Array.isArray(result) ? result : [result]).flatMap(group => group.output)
const scripts = files.filter(item => item.type === "chunk")
const styles = files.filter(item => item.fileName.endsWith(".css"))
if (scripts.length !== 1 || styles.length !== 1 || files.length !== 2) {
    throw new Error("预期仅生成一份脚本和一份样式表")
}
const target = join(root, "dist")
await mkdir(target, { recursive: true })
const html = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; worker-src blob:; base-uri 'none'; form-action 'none'">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Linecheck</title>
<style>${styles[0].source}</style>
</head>
<body>
<div id="root"></div>
<script>${scripts[0].code.replace(/<\/script/gi, "<\\/script")}</script>
</body>
</html>
`
await writeFile(join(target, "line-check.html"), html)
