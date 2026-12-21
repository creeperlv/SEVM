import { Base, counter } from "base";
console.log("geometry runs", counter);
export class Square extends Base { constructor(a) { super(); this.a = a; total++; } }
export let total = 0;
export default function area(s) { return s.a ** 2; }
export const baseCounter = () => counter;
export { sq as square };
export * from "base";
export { increase as more, counter as count } from "base";
export * as all from "base";
const sq = x => x * x;
