using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Sevm.Cil;

/// <summary>Finds the source of the code for the stack traces of a program. The names of the files do not depend on where
/// the sources are on this machine.</summary>
public sealed class SourceLines(string root)
{
    private static readonly HashSet<string> libraries = ["SevmCore", "sevmciltcore", "Sevm.Net.Standard"];
    private readonly string root = Path.GetFullPath(root);
    private readonly Dictionary<string, string> names = [];

    /// <summary>The visible lines of a method in the order of the instructions. None for the libraries of SEVM: their methods
    /// are known by name, and lines would make every program larger.</summary>
    public static SequencePoint[] Points(MethodDefinition method)
    {
        method = Generics.Source(method);
        return libraries.Contains(method.Module.Assembly.Name.Name) || !method.DebugInformation.HasSequencePoints ? []
            : [.. method.DebugInformation.SequencePoints.Where(p => !p.IsHidden).OrderBy(p => p.Offset)];
    }

    /// <summary>The last point at or before an instruction, or the first of all.</summary>
    public static SequencePoint? At(SequencePoint[] points, int offset)
    {
        int low = 0, high = points.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (points[middle].Offset <= offset)
                low = middle + 1;
            else
                high = middle;
        }
        return points.Length == 0 ? null : points[Math.Max(low - 1, 0)];
    }

    /// <summary>A path relative to the root with `/`. A file that is not below it, or that the build generated, has only its
    /// name, because the rest differs between machines.</summary>
    public string Name(string document)
    {
        if (names.TryGetValue(document, out string? name))
            return name;
        string path = (Path.IsPathRooted(document) ? Path.GetRelativePath(root, document) : document).Replace('\\', '/');
        string[] parts = path.Split('/');
        if (Path.IsPathRooted(path) || (path.Length > 1 && path[1] == ':') || parts.Contains("..") || (parts.Length > 1 && parts[0] is "obj" or "bin"))
            path = parts[^1];
        return names[document] = path;
    }
}
