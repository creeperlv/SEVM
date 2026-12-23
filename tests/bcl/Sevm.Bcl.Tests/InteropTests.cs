using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Sevm.Bcl.Tests;

/// <summary>The declarations against sevm_bcl.h and the exported symbols.</summary>
public class InteropTests
{
    private static readonly MethodInfo[] declared = [.. typeof(BclMethods)
        .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => m.Name.StartsWith("SEVMBcl_"))];
    private static readonly string header = Regex.Replace(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sevm_bcl.h")).Replace("\r", ""), @"/\*.*?\*/", "", RegexOptions.Singleline);

    /* The C types, without const and spaces, that a C# type may stand for. */
    private static readonly Dictionary<string, string[]> types = new()
    {
        ["Void"] = ["void"], ["UInt32"] = ["uint32_t"], ["UInt64"] = ["uint64_t"], ["Int64"] = ["int64_t"], ["UIntPtr"] = ["size_t"],
        ["SevmStatus"] = ["SEVM_Status"], ["Byte*"] = ["char*"], ["Void*"] = ["void*"], ["Void**"] = ["void**"],
        ["NativeConfig*"] = ["SEVMBcl_Config*"], ["VmHandle"] = ["SEVM*"], ["FileSystemHandle"] = ["SEVMBcl_FileSystem*"],
        ["IntPtr"] = ["SEVMBcl*", "SEVMBcl_FileSystem*"], ["IntPtr*"] = ["SEVMBcl**", "SEVMBcl_FileSystem**"]
    };

    private static string Plain(string type) => Regex.Replace(Regex.Replace(type, @"\bconst\b", ""), @"\s", "");

    [Fact]
    public void DeclarationsMatchTheHeader()
    {
        Match[] functions = [.. Regex.Matches(header, @"^SEVMBCL_API\s+([^;(]*?)(SEVMBcl_\w+)\(([^;]*?)\);", RegexOptions.Multiline | RegexOptions.Singleline).Cast<Match>()];
        Assert.Equal(functions.Select(f => f.Groups[2].Value).Order(), declared.Select(m => m.Name).Order());
        foreach (Match f in functions)
        {
            MethodInfo m = declared.Single(d => d.Name == f.Groups[2].Value);
            string list = f.Groups[3].Value.Trim();
            string[] expected = [Plain(f.Groups[1].Value), .. list == "void" ? [] : list.Split(',').Select(p => Plain(Regex.Replace(p, @"\w+\s*$", "")))];
            Type[] actual = [m.ReturnType, .. m.GetParameters().Select(p => p.ParameterType)];
            Assert.True(expected.Length == actual.Length, m.Name);
            for (int i = 0; i < actual.Length; i++)
                Assert.True(types[actual[i].Name].Contains(expected[i]), $"{m.Name}, type {i}: {actual[i].Name} for {expected[i]}");
            var import = m.GetCustomAttribute<DllImportAttribute>()!;
            Assert.Equal(("sevmbcl", CallingConvention.Cdecl), (import.Value, import.CallingConvention));
        }
    }

    [Fact]
    public void DeclarationsMatchTheExports()
    {
        string[] exports = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "bcl-exports.txt"));
        Assert.Equal(exports.Where(l => l != "").Order(), declared.Select(m => m.Name).Order());
        Assert.Equal(BclMethods.AbiVersion, BclMethods.SEVMBcl_GetAbiVersion());
    }

    /// <summary>The names and sizes of the members of a structure, in the order of the header.</summary>
    private static List<(string Name, int Size)> Members(string name)
    {
        string body = Regex.Match(header, @"typedef struct " + name + @" \{(.*?)\n\} " + name + ";", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEqual("", body);
        var members = new List<(string, int)>();
        foreach (string declaration in body.Split(';').Select(d => d.Trim()).Where(d => d != ""))
        {
            if (Regex.Match(declaration, @"\(\*(\w+)\)") is { Success: true } function)
            {
                members.Add((function.Groups[1].Value, IntPtr.Size));
                continue;
            }
            if (declaration == "SEVMBcl_File stdio[3]")
            {
                members.AddRange([("in", 2 * IntPtr.Size), ("out", 2 * IntPtr.Size), ("error", 2 * IntPtr.Size)]);
                continue;
            }
            int size = declaration.Contains('*') ? IntPtr.Size : declaration.StartsWith("uint32_t") ? 4 : declaration.Contains("int64_t") ? 8
                : throw new InvalidOperationException(declaration);
            string names = declaration.Contains('*') ? declaration[(declaration.LastIndexOf('*') + 1)..] : declaration[(declaration.IndexOf(' ') + 1)..];
            members.AddRange(names.Split(',').Select(n => (n.Trim().Split(' ')[^1], size)));
        }
        return members;
    }

    [Theory]
    [InlineData("SEVMBcl_Stat", typeof(NativeStat))]
    [InlineData("SEVMBcl_FileOps", typeof(NativeFileOps))]
    [InlineData("SEVMBcl_File", typeof(NativeFile))]
    [InlineData("SEVMBcl_FileSystem", typeof(NativeFileSystem))]
    [InlineData("SEVMBcl_Mount", typeof(NativeMount))]
    [InlineData("SEVMBcl_Config", typeof(NativeConfig))]
    public void StructuresMatchTheHeader(string name, Type type)
    {
        var expected = Members(name);
        FieldInfo[] fields = [.. type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => Marshal.OffsetOf(type, f.Name))];
        Assert.Equal(expected.Select(m => m.Name.Replace("_", "")), fields.Select(f => f.Name.ToLowerInvariant()));
        int offset = 0;
        for (int i = 0; i < fields.Length; i++)
        {
            Assert.Equal(offset, (int)Marshal.OffsetOf(type, fields[i].Name));
            offset += expected[i].Size;
        }
        Assert.Equal(offset, Marshal.SizeOf(type));
    }

    [Fact]
    public void NumbersMatchTheHeader()
    {
        int[] errors = [.. Regex.Matches(header, @"SEVMBCL_E[A-Z]+ = (\d+)").Select(m => int.Parse(m.Groups[1].Value))];
        Assert.Equal(errors.Where(e => e != 0).Order() /* 0 is the start of SEVMBCL_EXCL = 0x80 */, Enum.GetValues<SevmFileError>().Select(e => (int)e).Order());
        int Flag(string name) => Convert.ToInt32(Regex.Match(header, $@"\bSEVMBCL_{name} = (\w+)").Groups[1].Value is var v && v.StartsWith("0x") ? v[2..] : v, v.StartsWith("0x") ? 16 : 10);
        Assert.Equal(new[] { Flag("RDONLY"), Flag("WRONLY"), Flag("RDWR"), Flag("CREAT"), Flag("EXCL"), Flag("TRUNC"), Flag("APPEND") },
            Enum.GetValues<SevmOpenFlags>().Select(f => (int)f));
        Assert.Equal((1, 2, 4, 8, 1), (Flag("INHERIT_STDIO"), Flag("NET"), Flag("PROCESS"), Flag("EMULATED_THREADS"), Flag("READ_ONLY")));
    }

    [Fact]
    public void TheIntendedBuildIsTested()
    {
        foreach (Assembly a in new[] { typeof(SevmBcl).Assembly, typeof(SevmVm).Assembly })
#if SEVM_NETSTANDARD
            Assert.StartsWith(".NETStandard,", a.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName);
#else
            Assert.StartsWith(".NETCoreApp,", a.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName);
#endif
    }
}
