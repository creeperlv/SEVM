import { isOdd, readStart } from "./odd.js";
export function isEven(n) { return n === 0 || isOdd(n - 1); }
export let start = "even started";
console.log("even runs", readStart());
