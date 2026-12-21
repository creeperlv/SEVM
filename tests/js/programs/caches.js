// The same places in the code see objects that change, so that what they remember is wrong the next time.
const get = o => o.x, set = (o, v) => { o.x = v; }, call = o => o.m(), at = (o, k) => o[k], put = (o, k, v) => { o[k] = v; }, size = o => o.length;
const attempt = f => { try { return f(); } catch (e) { return e.name; } };

class A { constructor() { this.x = 1; } m() { return "A"; } }
class B extends A { m2() { return "B"; } }
const a = new A(), b = new B();
const log = [];
for (let i = 0; i < 3; i++) log.push(get(a), get(b), call(a), call(b));
// a method changes, one appears nearer, and one goes
A.prototype.m = () => "changed"; log.push(call(a), call(b));
B.prototype.m = () => "nearer"; log.push(call(a), call(b));
delete B.prototype.m; log.push(call(b));
b.m = () => "own"; log.push(call(b), call(a)); delete b.m; log.push(call(b));
Object.setPrototypeOf(B.prototype, { m: () => "other parent" }); log.push(call(b), call(a));
Object.setPrototypeOf(b, null); log.push(attempt(() => call(b)), get(b));
console.log(log.join(" "));

// a property becomes something else
const p = { x: 1 }, q = { x: 2 };
get(p); set(p, 5); set(q, 6);
Object.defineProperty(p, "x", { get: () => "getter", set(v) { this.seen = v; } });
set(p, 7); console.log(get(p), p.seen, get(q));
Object.freeze(q); console.log(attempt(() => set(q, 8)), get(q));
delete p.x; console.log(get(p));

// new properties: a setter in the prototype, no more extensions, a frozen prototype
const make = o => { o.x = "new"; return o.x; };
class P {}
console.log(make(new P()), make(new P()));
Object.defineProperty(P.prototype, "x", { configurable: true, get() { return "from setter"; }, set(v) { } });
console.log(make(new P()), Object.keys(new P()));
delete P.prototype.x; console.log(make(new P()));
const sealed = Object.preventExtensions(new P()); console.log(attempt(() => make(sealed)), make(new P()));
Object.defineProperty(P.prototype, "x", { value: 0, writable: false }); console.log(attempt(() => make(new P())));
const parent = {}, child = Object.create(parent); make(parent); console.log(get(child)); parent.x = 9; console.log(get(child));

// receivers of all kinds in one place
const s = Symbol("s");
String.prototype.x = "string"; Number.prototype.x = "number"; Boolean.prototype.x = "boolean"; Symbol.prototype.x = "symbol";
for (let i = 0; i < 2; i++)
    console.log([a, "t", 1, true, s, q, [], () => 0, null, undefined, NaN, Object.create(null)].map(v => attempt(() => get(v))).join());
String.prototype.x = "again"; console.log(get("t")); delete String.prototype.x; console.log(get("t"), attempt(() => set("t", 1)), attempt(() => set(s, 1)), attempt(() => set(null, 1)));
console.log([[1, 2], "abc", { length: "l" }, () => 0, 5, new String("four"), attempt, (a, b, c) => 0, s, new Array(7)].map(v => size(v)).join(), attempt(() => size(null)));
const nameOf = f => f.name, plain = Object.create(Function.prototype);
console.log(nameOf(plain) === "", nameOf(get), nameOf(plain) === "", nameOf(set), nameOf({ name: "n" }));

// elements
const list = [10, 20, , 40], keys = [0, 1, 2, 3, 4, -1, 0.5, NaN, "1", "length", -0, 1e10, s, null];
for (const o of [list, "xyz", { 1: "one", null: "n" }, Object.freeze([1, 2]), 5, s])
    console.log(keys.map(k => String(attempt(() => at(o, k)))).join());
Array.prototype[2] = "hole"; console.log(at(list, 2), at([1], 2)); delete Array.prototype[2]; console.log(at(list, 2));
for (const k of keys) attempt(() => put(list, k, "w"));
console.log(attempt(() => at(list, 0)), Object.keys(list).join(), list[1], attempt(() => put(Object.freeze([1]), 0, 2)), attempt(() => put(Object.preventExtensions([1]), 1, 2)), attempt(() => put("abc", 0, "x")));

// literals and constructors
const point = (x, y) => ({ x, y, name: () => x, x2: x * 2 }), p1 = point(1, 2), p2 = point(3, 4);
p1.z = 1; delete p2.x; console.log(p1, p2, point(5, 6), p1.name.name);
console.log({ a: 1, a: 2, b: 3 }, { a: 1, get a() { return 7; } }.a, { a: 1, ...{ a: 5 }, c: 1 }, { a: 1, 0: 2, ["b" + 1]: 3 });
const many = []; for (let i = 0; i < 200; i++) many.push({ ["k" + i]: i }); console.log(({ first: 1, second: 2 }).second, many[199].k199);
function Returns(what) { this.mine = 1; if (what) return what; }
console.log(new Returns(), new Returns({ other: 2 }), new Returns(s), new Returns(5), attempt(() => new (() => 0)()), attempt(() => new get(1)));
Returns.prototype = { inherited: 3 }; console.log(new Returns().inherited, new Returns().inherited); Returns.prototype = { inherited: 4 }; console.log(new Returns().inherited);

// global names
const answer = () => globalThis.theAnswer === undefined ? "none" : theAnswer;
console.log(answer()); globalThis.theAnswer = 42; console.log(answer(), answer()); globalThis.theAnswer = 43; console.log(answer());
Object.defineProperty(globalThis, "theAnswer", { configurable: true, get: () => "getter" }); console.log(answer()); delete globalThis.theAnswer; console.log(answer(), attempt(() => theAnswer));
