// modules: base geometry last lazy
// Separate modules: exported variables, classes and errors work across them.
import { counter, increase, Base, isBase, shared, thrower, make } from "base";
import * as base from "base";
import area, { Square, total, baseCounter, square } from "geometry";
import * as geometry from "geometry";
import { local } from "./modules/local.js";
import { more, count, Base as Again, all } from "geometry";
import "./modules/first.js";
import { last } from "last";

console.log("main runs", counter, total);
increase(); increase(2);
console.log(counter, base.counter, baseCounter(), geometry.total);
class Own extends Base { name() { return "own " + super.name(); } }
console.log(new Own().name(), new Own() instanceof Base, isBase(new Own()), isBase({}), new Square(3).name(), new Square(3) instanceof Base);
console.log(area(new Square(4)), square(5), local(new Square(2)));
shared.set("k", { from: "main" }); console.log(base.shared.get("k"), base.shared === shared);
try { thrower("over the border"); } catch (e) { console.log(e.message, e instanceof RangeError, e.constructor === RangeError); }
try { base.counter = 1; } catch (e) { console.log(e.name); }
console.log(base, Object.keys(geometry));
const [f, g] = make(10); console.log(f(), f(), g(), [...base.gen(3)]);
console.log(Object.getPrototypeOf(shared) === Map.prototype, { a: 1 }.hasOwnProperty("a"), base.symbol === Symbol.for("shared"));

console.log(more === increase, Again === Base, count, all.counter, last); more(); console.log(count, geometry.count, geometry.counter, all.counter);
base.later(5).then(v => { console.log("later", v); return import("./modules/loads.js"); }).then(m => console.log(m.default)); 