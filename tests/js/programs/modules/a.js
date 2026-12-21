import { log } from "./b.js";
log("a runs");
export let count = 1;
export function up() { count++; }
export default function twice(x) { return x * 2; }
export class Shape { constructor(r) { this.r = r; } area() { return this.r ** 2; } }
const x = "renamed value"; export { x as renamed };
export var { p1, p2: [p3] } = { p1: 1, p2: [3] };
