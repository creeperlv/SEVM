// Operators, conversions and the order of evaluation.
const log = [];
function f(name, value) { log.push(name); return value; }
function order(what) { console.log(what, log.join(" ")); log.length = 0; }

console.log(1 + 2 * 3 - 4 / 8 % 3, 2 ** 3 ** 2, (-2) ** 3, 7 % -3, -7 % 3, 5 / 0, -5 / 0, 0 / 0);
console.log(1 + "2", "3" * "4", "a" - 1, null + 1, undefined + 1, true + true, [] + {}, [1, 2] + [3], "5" - - "2");
console.log(5 & 3, 5 | 3, 5 ^ 3, ~5, 1 << 31, 1 << 32, -1 >> 1, -1 >>> 1, -1 >>> 0, 2 ** 32 | 0, 2 ** 31 | 0, "7" & 3, 1.9 | 0, -1.9 | 0);
console.log(1 < 2, "a" < "b", "10" < "9", "10" < 9, null >= 0, undefined == 0, null == undefined, null === undefined, NaN == NaN, "1" == 1, true == 1, [1] == 1);
console.log(typeof 1, typeof "", typeof undefined, typeof null, typeof {}, typeof f, typeof Symbol(), typeof true, typeof missing);
console.log(!0, !"", !"0", !!NaN, !!{}, void 0, -"3", +"0x10", +"", +" 12 ", +"1e3", +"x", -0 === 0, Object.is(-0, 0));
console.log(0 || "a", 0 ?? "a", null ?? "b", "" && "c", 1 && 2, null?.x, null?.x.y.z, undefined?.[f("never", 1)], (0, 5));
order("optional");

f("a", 1) + f("b", 2) * f("c", 3);
order("binary");
f("o", {})[f("k", "x")] = f("v", 1);
order("assign");
f("fn", (...a) => a.length)(f("x", 1), f("y", 2));
order("call");
let i = 5;
console.log(i++ + ++i, i, i-- - --i, i);
let arr = [10, 20, 30], n = 0;
arr[n++] = n;
arr[n++] += n;
console.log(arr, n);
n = 1;
n += n++ + n;
console.log(n);
let s = "5";
s++;
console.log(s, typeof s);
let o = { a: 1, get b() { return this.a + 1; }, set b(v) { this.a = v; } };
o.b = 10; o.b += 5; o["a"] **= 2; o.c ??= 7; o.c ||= 8; o.c &&= 9;
console.log(o.a, o.b, o.c, "a" in o, "z" in o, delete o.a, "a" in o, delete o.none);
let x = 1;
x = (x = 2) + x;
console.log(x);
x = 3;
console.log(x + (x = 4) + x, x * (x += 1));
let q = null;
q ??= "set"; q &&= q + "!"; q ||= "no";
console.log(q);
console.log(1 ? 2 ? "a" : "b" : "c", (i > 100) ? "big" : i < 0 ? "neg" : "mid");
console.log(`a${1 + 1}b${"c"}${null}${[1, 2]}`, `x
y`, `\u{1F600}`.length, "\x41\u0042\
C");
console.log({}.toString(), String({ toString() { return "T"; } }), `${{ valueOf() { return 1; }, toString() { return "S"; } }}`, { valueOf() { return 1; } } + 1);
console.log([..."añ😀"].length, "añ😀".length, 0.1 + 0.2, 1e21, 1e-7, 123456789012345680000, 0xff, 0b101, 0o17, 1_000);
console.log(2147483647 + 1, -2147483648 - 1, 4294967295 >> 0, 4294967296 >>> 1, 1 / 3, 100 / 10, 5e-324, 1.7976931348623157e308 * 10);
function g() { return arguments.length; }
console.log(g(), g(1, 2, 3), g(...[1, 2], 3, ..."ab"));
console.log([1, , 3].length, [1, , 3], [, ], [...[1, , 2]]);
var self = { v: 1, m() { return this?.v; } };
console.log(self.m(), (self.m)(), (0, self.m)(), self?.m(), self.none?.(), self?.["m"]());
console.log([1, 2, 3].at(-1), "abc"[1], "abc"[5], "abc".length, "abc"["length"]);
for (const v of [0, -0, 1.5, "1", "", "x", null, undefined, true, false, NaN, Infinity])
    console.log(v, +v, v | 0, !v, `${v}`, v == 0, v == "", v == null, v < 1, v >= 1);
let big = 0;
for (let k = 0; k < 100; k++) big = (big * 31 + k) | 0;
console.log(big);
console.log(((a, b = a + 1, ...c) => [a, b, c])(1, undefined, 3, 4), ((a, b) => a + b).length);
console.log("b" + -1 + +"3" + - -1, 3 > 2 > 1, 1 < 2 < 3, !(1 > 2) === true);
