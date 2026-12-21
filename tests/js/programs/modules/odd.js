import { isEven, start } from "./even.js";
export function isOdd(n) { return n !== 0 && isEven(n - 1); }
export function readStart() { return start; }
console.log("odd runs", isEven(4), typeof isEven);
try { console.log(start); } catch (e) { console.log(e.name + ": " + e.message); }
