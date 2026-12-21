// Modules in one file: order, live bindings, cycles, namespaces, import().
import def, { count, up, Shape as S, renamed } from "./modules/a.js";
import * as a from "./modules/a.js";
import * as all from "./modules/all.js";
import { fromB, viaStar, star2 } from "./modules/all.js";
import anon, { value as v2 } from "./modules/anonymous.js";
import "./modules/effect.js";
import { isEven, start } from "./modules/even.js";
import { "a string name" as strange } from "./modules/all.js";
import expr from "./modules/expression.js";
export { count as again } from "./modules/a.js";
export let own = 1;

console.log("main runs");
console.log(def(2), count, renamed, new S(3).area());
up(); console.log(count, a.count, all.count);
try { a.count = 5; } catch (e) { console.log(e.name); }
try { count = 5; } catch (e) { console.log(e.name); }
try { delete a.count; } catch (e) { console.log(e.name); }
console.log(a, Object.keys(all), a.default === def, "count" in a, "none" in a, a.none, a[Symbol.toStringTag], Object.isExtensible(a));
console.log(typeof a, Object.getPrototypeOf(a), Object.getOwnPropertyDescriptor(a, "count"), Reflectless(a));
function Reflectless(n) { const { up: u, ...rest } = n; return [typeof u, Object.keys(rest)]; }
console.log(fromB, viaStar, star2, strange, anon(), v2, anon.name, expr, all.nested.fromB);
console.log(isEven(10), start);
for (const k in a) console.log(k);
const early = import("./modules/late.js");
console.log("after import()");
const late = await_(early);
function await_(p) { p.then(m => { console.log(m.late, m.default, m); return import("./modules/late.js"); }).then(m => early.then(n => console.log(m === n)))
    .then(() => import("./modules/fails.js")).catch(e => { console.log("failed: " + e.message); return import("./modules/fails.js"); }).catch(e => console.log("again: " + e.message))
    .then(() => import("./modules/a.js")).then(m => console.log(m === a, m.count)); }
