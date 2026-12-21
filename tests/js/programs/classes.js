// Classes with everything in them.
class A {
    #secret = 1; static count = 0; static #hidden = "h"; pub = this.#secret + 1; ["comp" + "uted"] = 3; bare; 5 = "five"; "quoted name" = 1;
    constructor(x = 5) { this.x = x; A.count++; }
    method() { return this.x; }
    get prop() { return this.#secret; } set prop(v) { this.#secret = v; }
    static make(...a) { return new this(...a); }
    #priv(n) { return this.#secret + n; }
    callPriv(n) { return this.#priv(n); }
    get #acc() { return "acc" + this.#secret; } set #acc(v) { this.#secret = v; }
    useAcc() { this.#acc = 40; this.#secret++; this.#secret += 2; return this.#acc; }
    static hidden() { return A.#hidden; }
    static has(o) { return #secret in o; }
    static #sp() { return "sp"; }
    static callSp() { return this.#sp(); }
    *gen() { yield this.x; yield* [1, 2]; }
    static { this.block = "static block " + this.count; }
    [Symbol.toPrimitive](hint) { return hint === "number" ? 42 : "prim:" + hint; }
    arrow = () => this.x;
}
const a = new A();
console.log(a.x, a.pub, a.computed, a.bare, "bare" in a, a[5], a["quoted name"], a.method(), a.prop, (a.prop = 7, a.prop), a.callPriv(3), a.useAcc());
console.log(A.count, A.block, A.hidden(), A.has(a), A.has({}), A.callSp(), A.make(9).x, [...a.gen()], +a, `${a}`, a + "", (0, a.arrow)());
console.log(typeof A, A.name, A.length, Object.getOwnPropertyNames(A.prototype), Object.keys(a));
try { A(); } catch (e) { console.log(e.name, e.message); }
try { A.prototype.callPriv.call({}); } catch (e) { console.log(e.name); }

class B extends A {
    y = this.x * 2;
    constructor(x) { super(x); this.z = super.method() + 1; }
    method() { return "B" + super.method(); }
    get prop() { return "b" + super.prop; } set prop(v) { super.prop = v * 2; }
    static make(...a) { return super.make(...a); }
    viaArrow() { return (() => super.method())(); }
    toString() { return `B(${this.x})`; }
}
const b = new B(3);
console.log(b.x, b.y, b.z, b.method(), b.prop, (b.prop = 5, b.prop), b.viaArrow(), String(b), B.make(1) instanceof B, A.count, B.count);
console.log(b instanceof A, Object.getPrototypeOf(B) === A, B.prototype.constructor === B, b.constructor.name);
class C extends B { }
console.log(new C(8).method(), new C(8).z, C.name, C.length);
class D extends Object { constructor() { const f = () => super(); f(); this.ok = 1; } }
console.log(new D().ok);
class NoSuper extends A { constructor() { } }
try { new NoSuper(); } catch (e) { console.log(e.name, e.message); }
class Twice extends A { constructor() { super(); super(); } }
try { new Twice(); } catch (e) { console.log(e.name, e.message); }
class RetObj extends A { constructor() { return { r: 1 }; } }
console.log(new RetObj());
class RetBad extends A { constructor() { super(); return 1; } }
try { new RetBad(); } catch (e) { console.log(e.name, e.message); }
class Base { constructor() { this.t = new.target.name; } }
class Der extends Base { }
console.log(new Base().t, new Der().t);
class Arr extends Array { sum() { return this.reduce((p, c) => p + c, 0); } }
const arr = Arr.from([1, 2, 3]);
console.log(arr.sum(), arr.length, arr instanceof Arr, Array.isArray(arr), arr.map(x => x * 2) instanceof Arr, arr.map(x => x * 2).sum());
class M extends Map { get2(k) { return this.get(k) * 2; } }
console.log(new M([["a", 4]]).get2("a"));
const Expr = class Named { static n = Named.name; who() { return Named; } };
console.log(Expr.name, Expr.n, new Expr().who() === Expr, (class { }).name, new (class { v = 1; })().v);
const mixin = S => class extends S { mixed() { return "mixed " + this.x; } };
console.log(new (mixin(A))(2).mixed(), mixin(A).name);
class Nul extends null { static s = 1; }
console.log(Nul.s, Object.getPrototypeOf(Nul.prototype));
const o = { __proto__: { hi() { return "proto hi"; } }, hi() { return super.hi() + "!"; }, async: 1, get: 2, set: 3, static: 4, of: 5 };
console.log(o.hi(), o.async, o.get, o.set, o.static, o.of);
const seen = [];
class Order { static [(seen.push("key1"), "a")] = seen.push("val1"); [(seen.push("key2"), "b")] = seen.push("val2"); static [(seen.push("key3"), "c")]() { } }
new Order(); console.log(seen.join());
class Acc { static get v() { return this._v ?? "none"; } static set v(x) { this._v = x; } }
Acc.v = 3; console.log(Acc.v, Object.getOwnPropertyDescriptor(Acc, "v").enumerable);
class Fluent { #items = []; add(x) { this.#items.push(x); return this; } get size() { return this.#items.length; } eq(o) { return this.#items === o.#items; } }
const fl = new Fluent().add(1).add(2);
console.log(fl.size, fl.eq(fl), fl.eq(new Fluent()), fl);
class Stamp { static #n = 0; id = ++Stamp.#n; static get n() { return Stamp.#n; } }
new Stamp(); console.log(new Stamp().id, Stamp.n);
class Opt { #p = { q: 1 }; static t(o) { return o?.#p?.q; } }
console.log(Opt.t(new Opt()), Opt.t(null));
class DP { #a; #b; set(v) { ({ x: this.#a, y: this.#b = 9 } = v); return [this.#a, this.#b]; } }
console.log(new DP().set({ x: 1 }));
