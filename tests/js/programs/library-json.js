// JSON
const n = f => { try { return f(); } catch (e) { return e.name; } };
const S = JSON.stringify, R = JSON.parse;
console.log(S(1), S("a\"\\\n\u0001\u2028é"), S(null), S(undefined), S(() => { }), S(Symbol()), S(NaN), S(-0), S(Infinity), S(true), S([undefined, () => { }, Symbol(), NaN]), S({ a: undefined, b: () => { }, c: null, [Symbol()]: 1 }), S(new Number(3)), S(new String("s")), S(Object(true)), S("\ud83d"), S("😀"));
console.log(S({ a: [1, { b: 2 }], c: "x" }), S([]), S({}), S([[]]), S({ a: {} }, null, 2), S([], null, 2));
console.log(S({ a: [1, 2, { b: [] }], c: { d: 1 } }, null, 2)); console.log(S({ a: [1] }, null, "--")); console.log(S({ a: 1 }, null, 20) === S({ a: 1 }, null, 10), S({ a: 1 }, null, 0), S({ a: 1 }, null, ""), S([1], null, "12345678901234"));
console.log(S({ a: 1, b: 2, c: { a: 3, d: 4 } }, ["a", "c"]), S({ a: 1, 5: 2 }, [5, "a", "a"]), S({ a: 1, b: "x" }, (k, v) => typeof v === "number" ? v + 1 : v), S({ a: 1, b: 2 }, (k, v) => k === "a" ? undefined : v), S([1, 2], function (k, v) { return Array.isArray(this) ? k + v : v; }));
console.log(S({ toJSON(k) { return "json" + k; } }), S({ k: { toJSON(k) { return { from: k }; } } }), S(new Map([[1, 2]])), S(new Set([1])), S({ get g() { return 1; } }), S(Object.create({ inherited: 1 })));
const cyc = {}; cyc.a = cyc; console.log(n(() => S(cyc)), n(() => S({ toJSON() { throw new RangeError("x"); } })));
console.log(R("1"), R("-1.5e3"), R("\"a\\u0041\\n\\/\""), R("null"), R("true"), R(" [1, 2 , {\"a\" : [ ] } ] "), R("{\"a\":1,\"a\":2,\"b\":{\"c\":null}}"), R("{}"), R("\"\\ud83d\\ude00\""), R("{\"1\":1,\"b\":2,\"0\":0}"));
for (const bad of ["", "{", "[1,]", "{\"a\":1,}", "01", "1.", ".5", "+1", "'a'", "{a:1}", "\"\n\"", "nul", "1 2", "[1 2]", "\"\\x\"", "\"\\u12\"", "NaN", "undefined", "[", "\"abc", "- 1", "1e", "tru", "{\"a\"}", "{\"a\":}", "]"]) console.log(bad.replaceAll("\n", "~"), n(() => R(bad)));
console.log(R("[1,2,{\"a\":3}]", (k, v) => typeof v === "number" ? v * 2 : v), R("{\"a\":1,\"b\":2}", (k, v) => k === "a" ? undefined : v), R("[1,2,3]", (k, v) => k === "1" ? undefined : v)); const seen = []; R("{\"a\":[1,2],\"b\":{\"c\":3}}", function (k, v) { seen.push(k); return v; }); console.log(seen);
console.log(R(S({ s: "é\u2028😀\t", n: [1.5, -0, 1e300] })), n(() => R(undefined)), R(null), R("{\"__proto__\": 1}").__proto__, JSON[Symbol.toStringTag]);
let deep = "", close = ""; for (let i = 0; i < 100; i++) { deep += "["; close += "]"; } console.log(S(R(deep + close)) === deep + close);
const data = []; for (let i = 0; i < 200; i++) data.push({ id: i, name: "n" + i, tags: ["a", "b"], ok: i % 2 === 0 }); const text = S(data); console.log(text.length, R(text)[150].name, S(R(text)) === text);
