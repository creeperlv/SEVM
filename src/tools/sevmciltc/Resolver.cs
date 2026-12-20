using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Sevm.Cil;

/// <summary>
/// Finds assemblies only next to the input file. The resolver of Cecil would also take them from
/// .NET, whose types have the same names as those of SevmCore.
/// </summary>
public sealed class Resolver(string directory) : IAssemblyResolver
{
    private readonly Dictionary<string, AssemblyDefinition> assemblies = [];

    public AssemblyDefinition Resolve(AssemblyNameReference name) => Resolve(name, new ReaderParameters());

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
    {
        /* Cecil assumes that types with a short form in metadata, such as string, are in mscorlib. */
        string file = name.Name == "mscorlib" ? "SevmCore" : name.Name;
        if (assemblies.TryGetValue(file, out AssemblyDefinition? known))
            return known;
        string path = Path.Combine(directory, file + ".dll");
        if (!File.Exists(path))
            throw new AssemblyResolutionException(name);
        parameters.AssemblyResolver = this;
        parameters.ReadSymbols = true;
        parameters.SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false);
        return assemblies[file] = AssemblyDefinition.ReadAssembly(path, parameters);
    }

    public void Dispose()
    {
        foreach (AssemblyDefinition a in assemblies.Values)
            a.Dispose();
    }
}
