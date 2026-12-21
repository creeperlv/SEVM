using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Sevm.Cil;

/// <summary>Stable codes, listed in docs/Tools/CILTranspiler.md.</summary>
public static class Codes
{
    public const string Input = "SCIL001", Exceptions = "SCIL002", UsingLock = "SCIL003", Generics = "SCIL004",
        Delegates = "SCIL005", Boxing = "SCIL006", Casts = "SCIL007", Checked = "SCIL008", Finalizer = "SCIL009",
        Pointers = "SCIL010", Interfaces = "SCIL011", Reflection = "SCIL012", MultiDimensional = "SCIL013",
        Unresolved = "SCIL014", Interop = "SCIL015", Unsupported = "SCIL016", Registers = "SCIL017",
        Layout = "SCIL018", StringAsObject = "SCIL019", Threads = "SCIL020";
}

public sealed record Diagnostic(string Code, string Message, string? File, int Line)
{
    public override string ToString() => File == null ? $"error {Code}: {Message}" : $"{File}({Line}): error {Code}: {Message}";
}

/// <summary>Ends the translation of a type or method. The caller adds the position.</summary>
public sealed class CilException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class Diagnostics
{
    private readonly HashSet<Diagnostic> known = [];
    public List<Diagnostic> Errors { get; } = [];

    public void Add(string code, string message, MethodDefinition? method = null, Instruction? at = null)
    {
        SequencePoint? point = method == null ? null : Find(method, at);
        if (method != null)
            message = $"{message} (in {Names.Method(method)})";
        var d = new Diagnostic(code, message, point?.Document.Url, point?.StartLine ?? 0);
        if (known.Add(d))
            Errors.Add(d);
    }

    private static SequencePoint? Find(MethodDefinition method, Instruction? at)
    {
        if (!method.DebugInformation.HasSequencePoints)
            return null;
        SequencePoint? best = null;
        foreach (SequencePoint p in method.DebugInformation.SequencePoints)
            if (!p.IsHidden && (best == null || p.Offset <= (at?.Offset ?? 0)))
                best = p;
        return best;
    }
}
