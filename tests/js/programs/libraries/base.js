import { helper } from "./helper.js";
console.log("base runs", helper());
export let counter = 0;
export function increase(by = 1) { counter += by; }
export class Base { name() { return "base " + this.constructor.name; } }
export const isBase = v => v instanceof Base;
export const shared = new Map();
export function thrower(text) { throw new RangeError(text); }
export function make(n) { return [() => ++n, () => n]; }
export function* gen(n) { while (n) yield n--; }
export const symbol = Symbol.for("shared");
export async function later(v) { return await v; }
