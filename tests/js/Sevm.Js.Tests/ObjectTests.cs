using static Sevm.Js.Tests.Runtime;

namespace Sevm.Js.Tests;

/// <summary>Objects and operators of jsrt through the functions that compiled code calls. Expected results are from Node.</summary>
public sealed class ObjectTests
{
    private static ulong Global(Runtime r, string name) => r.Keep(r.Call("js_get_global", r.Call("js_to_key", r.Text(name))));

    private static ulong Get(Runtime r, ulong target, string key) => r.Keep(r.Call("js_get", target, r.Text(key)));

    private static ulong Array(Runtime r, params ulong[] values)
    {
        ulong a = r.Keep(r.Call("js_array", 4u));
        foreach (ulong v in values)
            r.Call("js_push", a, v);
        return a;
    }

    /// <summary>target[method](…arguments)</summary>
    private static ulong Method(Runtime r, ulong target, string method, params ulong[] arguments) =>
        r.Keep(r.Call("js_call_array", Get(r, target, method), target, Array(r, arguments)));

    private static ulong Object(Runtime r) => r.Keep(r.Call("js_object"));

    private static void Set(Runtime r, ulong target, string key, ulong value) =>
        Assert.NotEqual(Runtime.Exception, r.Call("js_set", target, r.Text(key), value));

    private static string Keys(Runtime r, ulong target) => r.Text(Method(r, Global(r, "Object"), "keys", target));

    [Theory, InlineData(false), InlineData(true)]
    public void PropertiesKeepTheirOrder(bool stressed)
    {
        using var r = new Runtime(stressed);
        ulong o = Object(r);
        foreach (string key in (string[])["b", "10", "a", "2", "-1", "01", "4294967294", "4294967295"])
            Set(r, o, key, Number(1));
        Assert.Equal("2,10,4294967294,b,a,-1,01,4294967295", Keys(r, o));
        Assert.Equal(True, r.Call("js_delete", o, r.Text("a")));
        Set(r, o, "a", Number(2));
        Assert.Equal("2,10,4294967294,b,-1,01,4294967295,a", Keys(r, o));

        /* Many names, of which most go away again */
        o = Object(r);
        int n = stressed ? 40 : 300;
        for (int i = 0; i < n; i++)
            Set(r, o, "k" + i, Number(i));
        for (int i = 0; i < n; i++)
            if (i % 5 != 0)
                Assert.Equal(True, r.Call("js_delete", o, r.Text("k" + i)));
        Assert.Equal(string.Join(",", Enumerable.Range(0, n).Where(i => i % 5 == 0).Select(i => "k" + i)), Keys(r, o));
        for (int i = 0; i < n; i++)
            Assert.Equal(i % 5 == 0 ? Number(i) : Undefined, Get(r, o, "k" + i));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void PropertiesAreInherited(bool stressed)
    {
        using var r = new Runtime(stressed);
        ulong a = Object(r);
        Set(r, a, "x", Number(1));
        ulong b = Method(r, Global(r, "Object"), "create", a), c = Method(r, Global(r, "Object"), "create", b);
        Assert.Equal(Number(1), Get(r, c, "x"));
        Set(r, b, "x", Number(2));
        Assert.Equal(Number(2), Get(r, c, "x"));
        Assert.Equal(Number(1), Get(r, a, "x"));
        Assert.Equal("", Keys(r, c));
        Assert.Equal(True, r.Call("js_in", r.Text("x"), c));
        Assert.Equal(False, Method(r, c, "hasOwnProperty", r.Text("x")));
        r.Call("js_delete", b, r.Text("x"));
        Assert.Equal(Number(1), Get(r, c, "x"));
        Method(r, Global(r, "Object"), "setPrototypeOf", b, Null);
        Assert.Equal(Undefined, Get(r, c, "x"));
        Assert.Equal(Undefined, Get(r, c, "hasOwnProperty"));
        Assert.Equal(Runtime.Exception, r.Call("js_call_array", Get(r, Global(r, "Object"), "setPrototypeOf"), Undefined, Array(r, b, c)));
        Assert.Equal("TypeError: Cyclic __proto__ value", r.Text(r.Keep(r.Call("js_catch"))));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void AccessorsRun(bool stressed)
    {
        using var r = new Runtime(stressed);
        /* A getter that is a function of the library: the text of `this` */
        ulong text = Get(r, Get(r, Global(r, "Object"), "prototype"), "toString"), type = Object(r), o = Object(r);
        Set(r, type, "get", text);
        Set(r, type, "configurable", True);
        Method(r, Global(r, "Object"), "defineProperty", o, r.Text("t"), type);
        Assert.Equal("[object Object]", r.Text(Get(r, o, "t")));
        /* Of an object that inherits it, `this` is that object */
        ulong child = Method(r, Global(r, "Object"), "setPrototypeOf", Array(r), o);
        Assert.Equal("[object Array]", r.Text(Get(r, child, "t")));
        Assert.Equal(Runtime.Exception, r.Call("js_set", o, r.Text("t"), Number(1)));
        Assert.Equal("TypeError: Cannot set property t of #<Object> which has only a getter", r.Text(r.Keep(r.Call("js_catch"))));
        ulong found = Method(r, Global(r, "Object"), "getOwnPropertyDescriptor", o, r.Text("t"));
        Assert.Equal("get,set,enumerable,configurable", Keys(r, found));
        Assert.Equal(text, Get(r, found, "get"));
        Method(r, Global(r, "Object"), "freeze", o);
        Assert.Equal(Runtime.Exception, r.Call("js_set", o, r.Text("u"), Number(1)));
        Assert.Equal("TypeError: Cannot add property u, object is not extensible", r.Text(r.Keep(r.Call("js_catch"))));
    }

    /* Each of these is compared with each, and added to it. */
    private static readonly string[] names = ["undefined", "null", "true", "false", "0", "1", "NaN", "''", "'1'", "'a'", "symbol", "{}", "[]", "[1]"];

    private static ulong[] Values(Runtime r) =>
    [
        Undefined, Null, True, False, Number(0), Number(1), Number(double.NaN) & 0x7FFFFFFFFFFFFFFF, r.Text(""), r.Text("1"), r.Text("a"),
        r.Keep(r.Call("js_call_array", Global(r, "Symbol"), Undefined, Array(r))), Object(r), Array(r), Array(r, Number(1))
    ];

    [Fact]
    public void EveryPairOfTypesCanBeComparedAndAdded()
    {
        using var r = new Runtime();
        ulong[] v = Values(r);
        string?[] text = ["undefined", "null", "true", "false", "0", "1", "NaN", "", "1", "a", null, "[object Object]", "", "1"];
        double[] number = [double.NaN, 0, 1, 0, 0, 1, double.NaN];
        for (int i = 0; i < v.Length; i++)
            for (int k = 0; k < v.Length; k++)
            {
                string what = names[i] + ", " + names[k];
                Assert.True((Equal(i, k) ? 1UL : 0) == r.Call("js_equals", v[i], v[k]), what);
                Assert.True((i == k && i != 6 ? 1UL : 0) == r.Call("js_strict_equals", v[i], v[k]), what);
                ulong sum = r.Keep(r.Call("js_add", v[i], v[k]));
                if (i == 10 || k == 10)
                {
                    Assert.Equal(Runtime.Exception, sum);
                    Assert.Equal(i >= 7 && i != 10 || k >= 7 && k != 10 ? "TypeError: Cannot convert a Symbol value to a string" : "TypeError: Cannot convert a Symbol value to a number",
                        r.Text(r.Keep(r.Call("js_catch"))));
                }
                else if (i < 7 && k < 7)
                    Assert.True(Number(sum).Equals(number[i] + number[k]), what);
                else
                    Assert.True(text[i] + text[k] == r.Text(sum), what);
            }
    }

    /* The rules of ==, by the groups of values that are equal to each other. */
    private static bool Equal(int i, int k)
    {
        if (i == 6 || k == 6)
            return false;
        if (i == k)
            return true;
        if (i > k)
            (i, k) = (k, i);
        return (names[i], names[k]) switch
        {
            ("undefined", "null") => true,
            ("true", "1" or "'1'" or "[1]") => true,
            ("false", "0" or "''" or "[]") => true,
            ("0", "''" or "[]") => true,
            ("1", "'1'" or "[1]") => true,
            ("''", "[]") => true,
            ("'1'", "[1]") => true,
            _ => false
        };
    }

    [Fact]
    public void TheLibraryIsComplete()
    {
        using var r = new Runtime();
        foreach (string name in (string[])["Object", "Function", "Array", "String", "Number", "Boolean", "Symbol", "Math", "JSON", "Map", "Set", "Promise",
            "Error", "TypeError", "RangeError", "SyntaxError", "ReferenceError", "globalThis", "parseInt", "parseFloat", "isNaN", "isFinite"])
            Assert.NotEqual(Undefined, Global(r, name));
        Assert.Equal(Runtime.Exception, r.Call("js_get_global", r.Call("js_to_key", r.Text("nothing"))));
        Assert.Equal("ReferenceError: nothing is not defined", r.Text(r.Keep(r.Call("js_catch"))));
    }
}
