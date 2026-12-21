/** Rows as text, with columns of the same width. */
export function table(head, rows) {
    const all = [head, ...rows].map(r => r.map(String));
    const widths = head.map((_, i) => Math.max(...all.map(r => r[i].length)));
    return all.map(r => r.map((cell, i) => cell.padEnd(widths[i])).join("  ").trimEnd()).join("\n");
}
