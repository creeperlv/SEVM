using Acornima;
using Acornima.Ast;

namespace Sevm.Js;

/// <summary>Stable codes of the messages. The list is in docs/Tools/JSCompiler.md.</summary>
public static class Codes
{
    public const string Input = "SJS001", Syntax = "SJS002", Unsupported = "SJS003", Module = "SJS004", Export = "SJS005",
        UndefinedName = "SJS006", TooLarge = "SJS007";
}

public sealed record Diagnostic(string Code, string Message, string File, int Line, int Column, bool IsWarning)
{
    /// <summary>The form that MSBuild and editors understand.</summary>
    public override string ToString() =>
        $"{(Line > 0 ? $"{File}({Line},{Column})" : File)}: {(IsWarning ? "warning" : "error")} {Code}: {Message}";
}

public sealed class Diagnostics
{
    public List<Diagnostic> All { get; } = [];
    public IEnumerable<Diagnostic> Errors => All.Where(d => !d.IsWarning);
    public bool HasErrors => Errors.Any();

    public void Add(string code, string message, string file, Position at = default, bool warning = false) =>
        All.Add(new Diagnostic(code, message, file, at.Line, at.Line > 0 ? at.Column + 1 : 0, warning));
}

/// <summary>Ends the translation of a function at a construct that is not possible.</summary>
public sealed class JsException(string code, string message, Node? at = null) : Exception(message)
{
    public string Code { get; } = code;
    public Node? At { get; } = at;
}
