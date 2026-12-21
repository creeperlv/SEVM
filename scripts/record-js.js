// Runs the programs of tests/js with Node.js and records what they print, or with --check compares it with the records.
//   node scripts/record-js.js [--check] [names…]
"use strict";
const { execFile } = require("node:child_process");
const { readdirSync, readFileSync, writeFileSync, existsSync } = require("node:fs");
const path = require("node:path");

const args = process.argv.slice(2), check = args.includes("--check"), names = args.filter(a => a !== "--check");
const root = path.join(__dirname, "..", "tests", "js", "programs");
const files = readdirSync(root).filter(f => f.endsWith(".js") && (names.length === 0 || names.includes(f.slice(0, -3))));
const hooks = require("node:url").pathToFileURL(path.join(root, "hooks.mjs")).href;
for (const f of files) {
    const source = path.join(root, f), record = source.replace(/\.js$/, ".out");
    const expect = Number(/^\/\/ exit: (\d+)/.exec(readFileSync(source, "utf8"))?.[1] ?? 0);
    execFile(process.execPath, ["--import", hooks, source], { encoding: "utf8", maxBuffer: 1 << 26 }, (error, stdout, stderr) => {
        const code = error?.code ?? 0;
        const text = stdout.replaceAll("\r\n", "\n");
        let problem = code !== expect ? `exit code ${code}\n${stderr}` : null;
        if (!problem && !check)
            writeFileSync(record, text);
        else if (!problem && (!existsSync(record) || readFileSync(record, "utf8").replaceAll("\r\n", "\n") !== text))
            problem = "the record is not what Node.js prints";
        if (problem) {
            console.error(`${f}: ${problem}`);
            process.exitCode = 1;
        }
    });
}
