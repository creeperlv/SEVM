// Patterns, spread, templates, optional chaining.
const [a, , b = 5, ...c] = [1, 2, undefined, 4, 5];
console.log(a, b, c);
const { x, y: { z = 7, ...rest1 } = {}, ["k" + 1]: k, ...rest } = { x: 1, y: { w: 2, v: 3 }, k1: "K", m: 4, n: 5 };
console.log(x, z, rest1, k, rest);
let p = 1, q = 2;
[p, q] = [q, p];
console.log(p, q);
const o = { arr: [0, 0] };
[o.a, o.arr[1], ...o.r] = "héllo";
({ a: o.x, b: o["y"] = "dflt", ...o.others } = { a: 1, c: 3 });
console.log(o);
const it = { n: 0, [Symbol.iterator]() { return { next: () => ({ value: this.n++, done: false }), return: () => { console.log("closed at", this.n); return {}; } }; } };
const [i1, i2] = it;
console.log(i1, i2);
const [] = it;
for (const [key, { v }] of Object.entries({ a: { v: 1 }, b: { v: 2 } })) console.log(key, v);
for (const { length } of ["ab", "cde"]) console.log(length);
let e1, e2;
for ([e1, e2 = "d"] of [[1], [2, 3]]) console.log(e1, e2);
for (o.prop in { p1: 1 }) console.log(o.prop);
console.log((([a, b] = [1, 2], { c } = { c: 3 }) => a + b + c)(), (({ a = 1 }) => a)({}), ((...[a, b]) => a + b)(4, 5));
const order = [];
const src = { get a() { order.push("get a"); return undefined; }, get b() { order.push("get b"); return 1; } };
const { a: aa = (order.push("default a"), 1), b: bb = order.push("never") } = src;
console.log(order.join(), aa, bb);
console.log([...[1, 2], ...new Set([3, 3, 4]), ..."ab", ...new Map([[1, 2]])], { ...{ a: 1, b: 2 }, b: 3, ...null, ..."hi", ...[9] });
console.log(Math.max(...[1, 5, 3], 4));
const tag = (s, ...v) => s.raw.join("|") + "/" + s.join("|") + "/" + v.join();
console.log(tag`a${1}\n${2}c`, tag``, ((s) => s[0])`\unicode`);
const same = () => (s => s)`x`;
console.log(same() === same(), Object.isFrozen(same()));
const n = { a: { b: () => ({ c: 1 }), d: null } };
console.log(n?.a?.b?.().c, n.x?.b.c.d(), n.a.d?.e, n.a?.["b"]().c, n.x?.[1], delete n?.a, n.a, delete n?.zz?.y);
try { const { q1 } = undefined; } catch (e) { console.log(e.name); }
try { const [q2] = {}; } catch (e) { console.log(e.name); }
try { [...5]; } catch (e) { console.log(e.name); }
const { length: len, [Symbol.iterator]: iter } = "abc";
console.log(len, typeof iter);
const { toFixed } = 5; console.log(typeof toFixed);
let chain; const r = [chain] = [8]; console.log(chain, r);
({ chain = 4 } = {}); console.log(chain);
var { v: vv, v: vw } = { v: 3 }; console.log(vv, vw);
