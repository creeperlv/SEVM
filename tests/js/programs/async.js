// Promises, async functions, async iteration and the order of jobs.
const log = [];
const say = x => { console.log(x); return x; };
const wait = (ms, v) => new Promise(r => setTimeout(() => r(v), ms));
say("start");
setTimeout(() => say("timeout 0"), 0);
Promise.resolve().then(() => say("job 1")).then(() => say("job 2"));
queueMicrotask(() => say("microtask"));
(async () => { say("async starts"); await null; say("after await"); })();
Promise.reject(new Error("r")).catch(e => say("caught " + e.message)).finally(() => say("finally"));
say("end of code");

async function order() {
    const p = Promise.resolve("p"), out = [];
    const a = (async () => { out.push(await p + 1); out.push(await p + 2); })();
    const b = p.then(v => out.push("t1")).then(v => out.push("t2")).then(() => out.push("t3"));
    const c = (async () => { try { await Promise.reject("rej"); } catch (e) { out.push(e); } finally { out.push("fin"); } return p; })().then(v => out.push("ret " + v));
    const d = new Promise(r => r(p)).then(() => out.push("nested"));
    const e = Promise.resolve({ then(f) { out.push("thenable"); f("x"); } }).then(v => out.push(v));
    await Promise.all([a, b, c, d, e]);
    return out.join(" ");
}

async function combinators() {
    say(await Promise.all([1, Promise.resolve(2), wait(2, 3)]));
    say(await Promise.all([]));
    try { await Promise.all([wait(1), Promise.reject("no")]); } catch (e) { say("all: " + e); }
    say(await Promise.allSettled([1, Promise.reject("x"), wait(1, "w")]));
    say(await Promise.race([wait(20, "slow"), wait(1, "fast")]));
    say(await Promise.any([Promise.reject(1), wait(1, "any")]));
    try { await Promise.any([Promise.reject(1), Promise.reject(2)]); } catch (e) { say([e.name, e.errors]); }
    const { promise, resolve } = Promise.withResolvers(); setTimeout(resolve, 1, "outside"); say(await promise);
    say(await Promise.resolve(5).finally(() => 6)); try { await Promise.resolve(5).finally(() => { throw 7; }); } catch (e) { say(e); }
    say(await Promise.try(() => 1)); say(await Promise.reject(2).then(1, x => x + 1));
    try { Promise(); } catch (e) { say(e.name); } try { new Promise(); } catch (e) { say(e.name); }
    say(await new Promise((r, j) => { r(1); j(2); throw 3; })); try { await new Promise(() => { throw 4; }); } catch (e) { say(e); }
    let self; self = Promise.resolve().then(() => self); try { await self; } catch (e) { say(e.name); }
    say(await Promise.resolve(8).then(null).then(undefined, undefined)); say(Promise.resolve(self) === self);
}

async function* numbers(n) { try { for (let i = 0; i < n; i++) { await wait(1); yield i; } return "r"; } finally { say("numbers done"); } }
async function iteration() {
    for await (const x of numbers(3)) say(x);
    for await (const x of numbers(9)) { if (x === 1) break; say("x" + x); }
    for await (const x of [1, Promise.resolve(2), wait(1, 3)]) say(x);
    try { for await (const x of [Promise.reject("bad")]) say(x); } catch (e) { say(e); }
    const g = numbers(5); say(await Promise.all([g.next(), g.next(), g.return("out"), g.next()]));
    async function* deleg() { const r = yield* numbers(2); yield r; yield* ["s", Promise.resolve("t")]; } const all = []; for await (const x of deleg()) all.push(x); say(all);
    const t = numbers(2); await t.next(); try { await t.throw("thrown"); } catch (e) { say(e); } say(await t.next());
    async function* y() { yield Promise.resolve("awaited"); try { yield Promise.reject("rejected"); } catch (e) { yield e; } } for await (const x of y()) say(x);
}
class K { #v = 5; async m(x = 1) { return this.#v + x + await x; } static async s() { return this.name; } get a() { return (async () => this.#v)(); } async *g() { yield this.#v; yield super.toString(); } }
async function misc() {
    const k = new K(); say(await k.m()); say(await K.s()); say(await k.a); for await (const x of k.g()) say(x);
    say(await (async (a, { b }, ...c) => [a, b, c])(1, { b: 2 }, 3, 4)); async function bad({ a }) { } try { await bad(); } catch (e) { say(e.name); }
    const f = async () => { }; say(f); say(f()); say(Promise.reject(1).catch(() => { }) instanceof Promise); say(Object.prototype.toString.call(f())); say(f.constructor.name);
    const results = []; for (let i = 0; i < 3; i++) results.push((async () => { await wait(3 - i); return i; })()); say(await Promise.all(results));
    let r = 0; for (let i = 0; i < 100; i++) r += await i; say(r); say([await 1, await 2, `${await 3}`]); const o = { a: await 1, ...await { b: 2 } }; say(o);
    async function rec(n) { return n ? 1 + await rec(n - 1) : 0; } say(await rec(50)); say(await (async () => { try { return await wait(1, "tr"); } finally { say("f"); await wait(1); say("g"); } })());
    outer: for (const a of [1, 2]) for await (const b of [1, 2]) { if (b == 2) continue outer; say([a, b]); }
}
async function timers() {
    let n = 0; await new Promise(r => { const id = setInterval(() => { say("tick " + ++n); if (n === 3) { clearInterval(id); r(); } }, 1); });
    const c = setTimeout(() => say("never"), 5); clearTimeout(c); clearTimeout(undefined); clearTimeout({}); await wait(8);
    const o = []; await new Promise(r => { setTimeout(() => o.push(20), 20); setTimeout((...a) => o.push(...a), 1, "a", "b"); setTimeout(() => { o.push("end"); r(); }, 30); }); say(o);
    await new Promise(r => setImmediate(x => r(say("immediate " + x)), 1)); setTimeout(() => { Promise.resolve().then(() => say("job between")); }, 0); setTimeout(() => say("second"), 0); await wait(10);
}
setTimeout(async () => { say(await order()); await combinators(); await iteration(); await misc(); await timers(); say("all done"); }, 5);
