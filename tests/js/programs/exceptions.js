// try, catch, finally with every way out.
const log = [];
const say = x => { log.push(x); return x; };
const flush = what => { console.log(what, log.join(",")); log.length = 0; };
function t1() { try { say("try"); return say("ret"); } finally { say("fin"); } }
console.log(t1()); flush("t1");
function t2() { try { return "try"; } finally { return "finally"; } }
console.log(t2());
function t3() { try { throw 1; } catch (e) { return "caught " + e; } finally { say("f"); } }
console.log(t3()); flush("t3");
function t4() { for (let i = 0; i < 5; i++) { try { if (i === 1) continue; if (i === 3) break; say(i); } finally { say("f" + i); } } return "end"; }
console.log(t4()); flush("t4");
function t5() { try { try { throw new Error("inner"); } finally { say("first"); } } catch (e) { say(e.message); try { throw 2; } catch { say("no binding"); } } finally { say("last"); } }
t5(); flush("t5");
function t6() { outer: for (const a of [1, 2, 3]) { for (const b of [1, 2]) { try { try { if (b === 2) continue outer; if (a === 3) break outer; say(a + ":" + b); } finally { say("i"); } } finally { say("o"); } } } }
t6(); flush("t6");
function t7() { try { throw 1; } catch (e) { try { return e; } finally { say("inner"); } } finally { say("outer"); } }
console.log(t7()); flush("t7");
function t8() { let i = 0; try { return i; } finally { i = 5; } }
console.log(t8());
function t9() { while (true) { try { return "loop"; } finally { break; } } return "after"; }
console.log(t9());
function t10() { try { throw "a"; } finally { try { throw "b"; } catch (e) { say(e); } } }
try { t10(); } catch (e) { say(e); } flush("t10");
function t11() { l: try { return "no"; } finally { break l; } return "yes"; }
console.log(t11());
function t12() { try { throw new TypeError("x"); } catch ({ name, message }) { return name + message; } }
console.log(t12());
function t13(n) { try { if (n === 0) throw new RangeError("deep"); return t13(n - 1); } finally { say(n); } }
try { t13(3); } catch (e) { say(e.message); } flush("t13");
let k = 0;
const closures = [];
for (let i = 0; i < 3; i++) try { closures.push(() => i); if (i == 1) continue; k++; } finally { k += 10; }
console.log(k, closures.map(f => f()));
class MyError extends Error { constructor(m, code) { super(m); this.name = "MyError"; this.code = code; } }
try { throw new MyError("mine", 7); } catch (e) { console.log(e.name, e.message, e.code, e instanceof MyError, e instanceof Error, String(e)); }
const cause = new Error("outer", { cause: "why" });
console.log(cause.cause, cause.message, Object.keys(cause), "cause" in new Error("x"));
console.log(new AggregateError([1, 2], "all").errors, new Error().message === "", Error("no new").message, Error.prototype.toString.call({ name: "N", message: "M" }));
for (const E of [EvalError, RangeError, ReferenceError, SyntaxError, TypeError, URIError]) console.log(new E("m").toString(), E.name, Object.getPrototypeOf(E) === Error, new E instanceof Error);
let v = 1;
try { v = 2; throw 0; v = 3; } catch { v += 10; }
console.log(v);
function assignInTry() { let a = 1, b = 2; try { a = 10; b = (() => { throw 1; })(); } catch { } return [a, b]; }
console.log(assignInTry());
try { try { throw 1; } finally { throw 2; } } catch (e) { console.log(e); }
