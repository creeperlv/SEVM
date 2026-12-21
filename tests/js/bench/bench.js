// Time of typical programs. Not a test: run it with sevm-urt, or with node to compare.
//   sevmjsc tests/js/bench/bench.js -o bench.sevm --urt && sevm-urt --lib-path <directory of jsrt.sevm> bench.sevm
function measure(name, operations, f) {
    let best = Infinity, result;
    for (let i = 0; i < 3; i++) {
        const start = performance.now();
        result = f(operations);
        best = Math.min(best, performance.now() - start);
    }
    console.log(name.padEnd(20) + (best * 1e6 / operations).toFixed(1).padStart(9) + " ns   " + result);
}

function fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }

class Vector {
    constructor(x, y) { this.x = x; this.y = y; }
    add(o) { return new Vector(this.x + o.x, this.y + o.y); }
    get length2() { return this.x * this.x + this.y * this.y; }
}
class Particle extends Vector {
    constructor(x, y) { super(x, y); this.dx = 1; this.dy = 2; }
    step() { this.x += this.dx; this.y += this.dy; if (this.x > 100) this.dx = -this.dx; return this.x; }
}

measure("calls (fib)", 150049, () => fib(24));
measure("number loop", 200000, n => { let s = 0; for (let i = 0; i < n; i++) s += i * 2 % 7; return s; });
measure("untyped numbers", 100000, n => { const id = [x => x, x => x + 1]; let s = 0; for (let i = 0; i < n; i++) s += id[i & 1](i); return s; });
measure("properties", 100000, n => { const p = new Particle(1, 2); let s = 0; for (let i = 0; i < n; i++) s += p.step(); return s; });
measure("new objects", 50000, n => { let v = new Vector(0, 0); const one = new Vector(1, 2); for (let i = 0; i < n; i++) v = v.add(one); return v.length2; });
measure("object literals", 50000, n => { let s = 0; for (let i = 0; i < n; i++) { const o = { a: i, b: 1, c: null }; s += o.a + o.b; } return s; });
measure("array sieve", 100000, n => { const a = new Array(n).fill(true); let c = 0; for (let i = 2; i < n; i++) if (a[i]) { c++; for (let k = i * i; k < n; k += i) a[k] = false; } return c; });
measure("array push/index", 100000, n => { const a = []; for (let i = 0; i < n; i++) a.push(i); let s = 0; for (let i = 0; i < a.length; i++) s += a[i]; return s; });
measure("for…of", 100000, n => { const a = new Array(n).fill(1); let s = 0; for (const x of a) s += x; return s; });
measure("map/filter/reduce", 50000, n => Array.from({ length: n }, (_, i) => i).map(x => x * 2).filter(x => x % 3 === 0).reduce((a, b) => a + b, 0));
measure("sort", 20000, n => { let seed = 1; const a = []; for (let i = 0; i < n; i++) a.push(seed = seed * 16807 % 2147483647); a.sort((x, y) => x - y); return a[0]; });
measure("string building", 50000, n => { let s = ""; for (let i = 0; i < n; i++) s += "ab"; let c = 0; for (let i = 0; i < s.length; i++) if (s[i] === "a") c++; return c; });
measure("Map", 30000, n => { const m = new Map(); for (let i = 0; i < n; i++) m.set("k" + i % 1000, i); let s = 0; for (const v of m.values()) s += v; return s; });
measure("closures", 100000, n => { const counter = () => { let c = 0; return () => ++c; }, f = counter(); let r; for (let i = 0; i < n; i++) r = f(); return r; });
measure("generator", 50000, n => { function* g(k) { for (let i = 0; i < k; i++) yield i; } let s = 0; for (const x of g(n)) s += x; return s; });
measure("exceptions", 20000, n => { let c = 0; for (let i = 0; i < n; i++) try { if (i & 1) throw i; } catch { c++; } return c; });
