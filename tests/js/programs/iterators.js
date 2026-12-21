// Iterators, generators, closing.
function* g() { const a = yield 1; console.log("got", a); try { const b = yield 2; console.log("got", b); } catch (e) { console.log("caught", e); yield "c"; } finally { console.log("fin"); yield "f"; } return "end"; }
let i = g();
console.log(i.next("ignored"), i.next("A"), i.next("B"), i.next(), i.next());
i = g(); i.next(); i.next(); console.log(i.throw("T"), i.next(), i.next(), i.next());
i = g(); i.next(); i.next(); console.log(i.return("R"), i.next(), i.next());
i = g(); console.log(i.return(5), i.next());
i = g(); try { i.throw(new Error("early")); } catch (e) { console.log(e.message); } console.log(i.next());
function* fibs() { let [a, b] = [0, 1]; for (; ;) { yield a;[a, b] = [b, a + b]; } }
const out = []; for (const f of fibs()) { if (f > 50) break; out.push(f); } console.log(out);
function* inner() { try { const r = yield "i1"; console.log("inner got", r); yield "i2"; return "result"; } finally { console.log("inner done"); } }
function* outer() { const r = yield* inner(); console.log("r", r); yield* [7, 8]; yield* "ab"; }
console.log([...outer()]);
i = outer(); i.next(); console.log(i.next("X"), i.return("early"), i.next());
i = outer(); i.next(); try { i.throw("boom"); } catch (e) { console.log(e); }
class Tree { constructor(v, l, r) { this.v = v; this.l = l; this.r = r; } *[Symbol.iterator]() { if (this.l) yield* this.l; yield this.v; if (this.r) yield* this.r; } }
console.log([...new Tree(4, new Tree(2, new Tree(1), new Tree(3)), new Tree(6))]);
const src = () => ({ [Symbol.iterator]() { let n = 0; return { next() { return { done: n >= 3, value: n++ }; }, return(v) { console.log("return called"); return {}; } }; } });
for (const x of src()) { console.log(x); if (x === 1) break; }
try { for (const x of src()) throw "err" + x; } catch (e) { console.log(e); }
(() => { for (const x of src()) return x; })();
l: for (const y of [1, 2]) for (const x of src()) continue l;
for (const x of src()) { }
const [one] = src();
console.log(one, Array.from(src()), Math.max(...src()));
const badReturn = { [Symbol.iterator]() { return { next: () => ({ done: false }), return() { throw "from return"; } }; } };
try { for (const x of badReturn) break; } catch (e) { console.log(e); }
try { for (const x of badReturn) throw "body wins"; } catch (e) { console.log(e); }
try { for (const x of { [Symbol.iterator]() { return { next: () => 5 }; } }) { } } catch (e) { console.log(e.name); }
function* params(a, b = a, ...c) { yield [a, b, c]; yield arguments.length; yield this === undefined; }
console.log([...params(1, undefined, 3, 4)]);
const ge = { *m() { yield this.v; }, v: 5, *[Symbol.iterator]() { yield* this.m(); } }; console.log([...ge], Object.prototype.toString.call(g()), g.constructor.name);
function* loops() { for (let k = 0; k < 3; k++) { const f = () => k; try { if (k === 1) continue; yield f; } finally { yield "f" + k; } } }
console.log([...loops()].map(v => typeof v === "function" ? v() : v));
function* many() { let a = 1, b = 2, c = 3; const o = { d: 4 }; yield a + b; { let a = 10; yield a + c; } yield a + o.d; for (const x of [1, 2]) for (const y of "ab") yield x + y; return a; }
console.log([...many()]);
const m = new Map([["a", 1], ["b", 2]]);
for (const [k, v] of m) { console.log(k, v); if (k === "a") m.set("c", 3); if (v === 2) m.delete("a"); }
console.log([...m.keys()], [...m.values()], [...m.entries()], [...[5, 6].entries()], [...[5, 6].keys()]);
const it = [1, 2, 3][Symbol.iterator](); it.next(); console.log([...it], it[Symbol.iterator]() === it, it.next());
const arr = [1, 2, 3]; for (const x of arr) { if (x < 3) arr.push(x + 10); } console.log(arr);
for (const c of "a😀b") console.log(c, c.length);
try { const run = (function* () { run2.next(); yield; })(), run2 = run; run.next(); } catch (e) { console.log(e.name, e.message); }
function* sum() { let t = 0; while (true) t += yield t; } const s = sum(); s.next(); s.next(5); console.log(s.next(6).value);
const objs = { b: 1, a: 2, 1: "x", 0: "y", [Symbol("s")]: 3 }; for (const k in objs) console.log(k); for (const k in "ab") console.log(k); for (const k in null) console.log("never");
const par = Object.create({ inh: 1, own: 2 }, { own: { value: 1, enumerable: true }, hid: { value: 1 } }); for (const k in par) console.log(k);
const del = { a: 1, b: 2, c: 3 }; for (const k in del) { console.log(k); delete del.b; }
