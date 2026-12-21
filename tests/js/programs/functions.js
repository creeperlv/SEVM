// Functions, closures, hoisting, scopes, this, arguments.
console.log(hoisted(2), typeof later, v1);
function hoisted(x) { return x * inner(); function inner() { return 21; } }
var later = 1, v1 = 2;

function fact(n) { return n <= 1 ? 1 : n * fact(n - 1); }
function fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }
function ack(m, n) { return m === 0 ? n + 1 : n === 0 ? ack(m - 1, 1) : ack(m - 1, ack(m, n - 1)); }
console.log(fact(20), fact(170), fib(22), ack(2, 6));
const even = n => n === 0 || odd(n - 1), odd = n => n !== 0 && even(n - 1);
console.log(even(100), odd(101), even(7));

function counter() { let c = 0; return { up() { return ++c; }, down: () => --c, get value() { return c; } }; }
const c1 = counter(), c2 = counter();
c1.up(); c1.up(); c2.down();
console.log(c1.value, c2.value);
const fs = [];
for (let i = 0; i < 3; i++) fs.push(() => i++);
console.log(fs.map(f => f()), fs.map(f => f()));
const gs = [];
for (var j = 0; j < 3; j++) gs.push(() => j);
console.log(gs.map(f => f()));
const hs = [];
for (const k of [1, 2, 3]) { let sq = k * k; hs.push(() => sq + k); }
for (const k in { a: 1, b: 2 }) hs.push(() => k);
console.log(hs.map(f => f()));
{ let shadow = 1; { let shadow = 2; console.log(shadow); } console.log(shadow); }
function nest(a) { return b => c => d => a + b + c + d; }
console.log(nest(1)(2)(3)(4), nest("a")("b")("c")("d"));

function defaults(a, b = a * 2, { c = 3, d: { e = 4 } = {} } = {}, [f, g = f] = [5]) { return [a, b, c, e, f, g]; }
console.log(defaults(1), defaults(1, 2, { c: 9, d: { e: 8 } }, [7]), defaults.length);
function many(a, b, c, d, e, f, g, h, i, j, k, l, m, n) { return [a, b, c, d, e, f, g, h, i, j, k, l, m, n].join(); }
console.log(many(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14), many(1, 2), many(...Array(20).keys()));
function rest(a, ...r) { return [a, r.length, r]; }
console.log(rest(), rest(1), rest(1, 2, 3), rest(...Array(15).keys()));
function rest12(a, b, c, d, e, f, g, h, i, j, k, l, m, ...r) { return [m, r]; }
console.log(rest12(1), rest12(...Array(16).keys()));
function args(a) { arguments[0] = 9; return [a, arguments.length, [...arguments], typeof arguments]; }
console.log(args(1, 2), args());
function argsAndRest(a, b = arguments.length, ...c) { return [a, b, c, arguments.length]; }
console.log(argsAndRest(1), argsAndRest(1, undefined, 3, 4));

function This() { return this; }
console.log(This(), This.call(5), This.apply("s"), This.bind({ q: 1 })());
const obj = { name: "obj", regular() { return [1].map(() => this.name); }, arrow: () => typeof this };
console.log(obj.regular(), obj.arrow());
console.log(((a, b, c) => [a, b, c]).bind(null, 1, 2)(3), many.bind(null, 1).name, many.bind(null, 1).length);
function Point(x, y) { this.x = x; this.y = y; if (new.target !== Point) this.sub = true; }
Point.prototype.sum = function () { return this.x + this.y; };
const p = new Point(3, 4);
console.log(p, p.sum(), p instanceof Point, p.constructor === Point, Object.getPrototypeOf(p) === Point.prototype);
function Returns() { return { other: 1 }; }
console.log(new Returns(), new Returns instanceof Returns);
function Prim() { this.a = 1; return 5; }
console.log(new Prim);
console.log((function self(n) { return n ? self(n - 1) + 1 : 0; })(5), (function () { }).name, (() => { }).name, hoisted.name);
const named = function () { }, arrow = () => { }, { dflt = () => { } } = {};
console.log(named.name, arrow.name, dflt.name, { m() { } }.m.name, { k: () => 1 }.k.name, { ["x" + 1]: () => 1 }.x1.name);
let fnv = function me() { try { me = 1; } catch (e) { return e.name; } };
console.log(fnv());
if (true) { function block() { return "in block"; } console.log(block()); }
console.log((() => { try { return tdz; } catch (e) { return e.name + ": " + e.message; } let tdz = 1; })());
console.log((() => { try { constant = 2; } catch (e) { return e.name + ": " + e.message; } })());
const constant = 1;
switch (3) { case 1: let z = 1; break; case 3: try { z; } catch (e) { console.log(e.message); } }
function sw(x) {
    const out = [];
    switch (x) { case 1: out.push("one"); case 2: out.push("two"); break; default: out.push("default"); case "s": out.push("s"); break; case NaN: out.push("nan"); }
    return out.join();
}
console.log(sw(1), sw(2), sw(3), sw("s"), sw(NaN), sw("1"));
outer: for (let a = 0; a < 3; a++) { for (let b = 0; b < 3; b++) { if (b === 1) continue outer; if (a === 2) break outer; console.log(a, b); } }
block: { console.log("in"); if (p) break block; console.log("never"); }
let w = 0; while (true) { if (++w > 5) break; if (w % 2) continue; console.log("w", w); } do { w--; } while (w > 0); console.log(w);
for (let a = 0, b = 10; a < b; a += 3, b -= 2) console.log(a, b);
for (; ;) { break; }
let deep = 0; (function rec() { if (++deep < 1000) rec(); })(); console.log(deep);
try { undefined.foo; } catch (e) { console.log(e.name, e instanceof TypeError); }
for (const bad of [() => null.x, () => (void 0)(), () => { let u; u.v = 1; }, () => ({}).x(), () => ({}).x.y, () => new (() => { }), () => obj.nothing.deep(), () => missingName, () => { missingName = 1; }, () => null[Symbol.iterator], () => new 5, () => { const [a] = null; }, () => { const { a } = null; }, () => 1 in 1, () => ({}) instanceof 5])
    try { bad(); console.log("no error"); } catch (e) { console.log(e.name); }
