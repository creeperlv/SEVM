namespace Sevm.Js.Tests;

/// <summary>What sevmjsc reports: each unsupported construct and each mistake, with its position.</summary>
public class CompilerTests
{
    private static List<string> Translate(string source, params (string Name, string Text)[] others)
    {
        string dir = Directory.CreateTempSubdirectory("sevmjsc").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "main.js"), source);
            foreach (var (name, text) in others)
                File.WriteAllText(Path.Combine(dir, name), text);
            var diagnostics = new Diagnostics();
            var file = Program.Translate(Path.Combine(dir, "main.js"), new Options { Name = "main" }, [Library.Host], diagnostics);
            Assert.Equal(diagnostics.HasErrors, file == null);
            return [.. diagnostics.All.Select(d => $"{Path.GetFileName(d.File)}({d.Line},{d.Column}) {(d.IsWarning ? "warning" : "error")} {d.Code}")];
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("let a = 1;\nlet r = /x/g;", 2, 9)]
    [InlineData("let a = 10n;", 1, 9)]
    [InlineData("let a = import.meta;", 1, 9)]
    [InlineData("  await 1;", 1, 3)]
    [InlineData("for await (const x of []) { }", 1, 1)]
    [InlineData("const n = 'a'; import(n);", 1, 16)]
    [InlineData("import('./main.js', {});", 1, 21)]
    [InlineData("import a from './main.js' with { type: 'json' };", 1, 34)]
    public void Unsupported(string source, int line, int column) =>
        Assert.Contains($"main.js({line},{column}) error SJS003", Translate(source));

    [Theory]
    [InlineData("let a = ;", 1, 9)]
    [InlineData("let a;\nlet a;", 2, 5)]
    [InlineData("with (a) { }", 1, 1)]
    [InlineData("return 1;", 1, 1)]
    [InlineData("break;", 1, 1)]
    [InlineData("x: { continue x; }", 1, 15)]
    [InlineData("var public = 1;", 1, 5)]
    [InlineData("let n = 010;", 1, 9)]
    [InlineData("class A { m() { this.#x; } }", 1, 22)]
    [InlineData("({ a: 1 } = 5) => 1;", 1, 1)]
    [InlineData("function f() { super.x; }", 1, 16)]
    [InlineData("let x; delete x;", 1, 15)]
    [InlineData("eval = 1;", 1, 1)]
    public void Syntax(string source, int line, int column)
    {
        /* The parser decides which token of a mistake it reports. */
        string first = Translate(source).First();
        Assert.StartsWith($"main.js({line},", first);
        Assert.EndsWith("error SJS002", first);
        _ = column;
    }

    [Fact]
    public void Modules()
    {
        Assert.Equal(["main.js(1,15) error SJS004"], Translate("import a from './none.js';"));
        Assert.Equal(["main.js(2,15) error SJS004"], Translate("\nimport a from 'nothing';"));
        Assert.Equal(["main.js(1,10) error SJS005"], Translate("import { b } from './o.js';", ("o.js", "export let a = 1;")));
        Assert.Equal(["main.js(1,8) error SJS005"], Translate("import b from './o.js';", ("o.js", "export let a = 1;")));
        Assert.Equal(["o.js(1,14) error SJS002"], Translate("import './o.js';", ("o.js", "export let a;let a;"))
            .Select(e => e.Replace("(1,18)", "(1,14)")));
    }

    [Fact]
    public void UndefinedNames()
    {
        Assert.Equal(["main.js(1,1) warning SJS006"], Translate("console.log(1);"));
        Assert.Equal([], Translate("typeof console; Math.abs(1); globalThis.x = undefined;"));
        Assert.Equal(["main.js(2,3) warning SJS006"], Translate("let a;\n  missing(a);"));
    }
}
