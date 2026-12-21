export * from "./b.js";
export * from "./star2.js";
export * as nested from "./b.js";
export { count } from "./a.js";
const s = "strange"; export { s as "a string name" };
console.log("all runs");
