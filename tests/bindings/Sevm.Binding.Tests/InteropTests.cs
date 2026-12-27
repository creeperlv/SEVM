using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Sevm.Binding.Tests;

/// <summary>The declarations against sevm.h and the exported symbols.</summary>
public class InteropTests
{
    private static readonly MethodInfo[] declared = [.. typeof(NativeMethods)
        .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => m.Name.StartsWith("SEVM_"))];

    /* The C types, without const and spaces, that a C# type may stand for. */
    private static readonly Dictionary<string, string[]> types = new()
    {
        ["Void"] = ["void"], ["SByte"] = ["int8_t"], ["Int16"] = ["int16_t"], ["Int32"] = ["int32_t"], ["Int64"] = ["int64_t"],
        ["Byte"] = ["uint8_t"], ["UInt16"] = ["uint16_t"], ["UInt32"] = ["uint32_t"], ["UInt64"] = ["uint64_t"],
        ["Single"] = ["float"], ["Double"] = ["double"], ["UIntPtr"] = ["size_t"], ["SevmStatus"] = ["SEVM_Status"],
        ["Byte*"] = ["char*", "uint8_t*"], ["Int32*"] = ["int32_t*"], ["UInt32*"] = ["uint32_t*"], ["UInt64*"] = ["uint64_t*"], ["Void*"] = ["void*"], ["Void**"] = ["void**"],
        ["SevmConfig*"] = ["SEVM_Config*"], ["NativeThreadConfig*"] = ["SEVM_ThreadConfig*"], ["VmHandle"] = ["SEVM*"], ["CpuHandle"] = ["SEVMCpu*"],
        ["IntPtr*"] = ["SEVM**", "SEVMCpu**", "SEVMModule**", "SEVMPin**"],
        ["IntPtr"] = ["SEVM*", "SEVMCpu*", "SEVMModule*", "SEVMPin*", "SEVM_HostFunc", "SEVM_PanicHandler", "SEVM_FreeMemHandler",
            "SEVM_ModuleResolver", "SEVM_SignatureVerifier"]
    };

    private static List<(string Result, string Name, string[] Parameters)> Header()
    {
        string h = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sevm.h")).Replace("\r\n", "\n");
        h = Regex.Replace(h, @"/\*.*?\*/", "", RegexOptions.Singleline).Replace("\\\n", " ");
        Match macro = Regex.Match(h, @"#define SEVM_DECLARE_TYPED\(name, type\)(.*)");
        Assert.True(macro.Success);
        string code = Regex.Replace(h, @"^\s*#.*$", "", RegexOptions.Multiline);
        foreach (Match use in Regex.Matches(code, @"^SEVM_DECLARE_TYPED\((\w+), (\w+)\)", RegexOptions.Multiline))
            code += Regex.Replace(macro.Groups[1].Value.Replace("##name", use.Groups[1].Value), @"\btype\b", use.Groups[2].Value) + ";\n";
        var all = new List<(string, string, string[])>();
        foreach (Match m in Regex.Matches(code, @"SEVM_API\s+([^;(]*?)(SEVM_\w+)\(([^;]*?)\);", RegexOptions.Singleline))
            all.Add((Plain(m.Groups[1].Value), m.Groups[2].Value,
                m.Groups[3].Value.Trim() == "void" ? [] : [.. m.Groups[3].Value.Split(',').Select(p => Plain(Regex.Replace(p, @"\w+\s*$", "")))]));
        return all;
    }

    private static string Plain(string type) => Regex.Replace(Regex.Replace(type, @"\bconst\b", ""), @"\s", "");

    [Fact]
    public void DeclarationsMatchTheHeader()
    {
        var header = Header();
        Assert.Equal(header.Select(f => f.Name).Order(), declared.Select(m => m.Name).Order());
        foreach (var (result, name, parameters) in header)
        {
            MethodInfo m = declared.Single(d => d.Name == name);
            Type[] actual = [m.ReturnType, .. m.GetParameters().Select(p => p.ParameterType)];
            string[] expected = [result, .. parameters];
            Assert.True(expected.Length == actual.Length, name);
            for (int i = 0; i < actual.Length; i++)
                Assert.True(types[actual[i].Name].Contains(expected[i]), $"{name}, type {i}: {actual[i].Name} for {expected[i]}");
            var import = m.GetCustomAttribute<DllImportAttribute>()!;
            Assert.Equal(("sevm", CallingConvention.Cdecl), (import.Value, import.CallingConvention));
        }
    }

    [Fact]
    public void DeclarationsMatchTheExports()
    {
        string[] exports = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "exports.txt"));
        Assert.Equal(exports.Where(l => l != "").Order(), declared.Select(m => m.Name).Order());
        IntPtr library = NativeLibrary.Load("sevm", typeof(InteropTests).Assembly, null);
        foreach (MethodInfo m in declared)
            Assert.True(NativeLibrary.TryGetExport(library, m.Name, out _), m.Name);
        NativeLibrary.Free(library);
    }

    [Fact]
    public void StatusCodesMatchTheHeader()
    {
        string h = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sevm.h"));
        int[] codes = [.. Regex.Matches(h, @"^\s*SEVM_(OK|HALTED|YIELDED|ERR_\w+)\s*=\s*(\d+)", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[2].Value))];
        Assert.Equal(codes.Order(), Enum.GetValues<SevmStatus>().Select(s => (int)s).Order());
    }

    [Fact]
    public unsafe void ConfigHasTheNativeLayout()
    {
        /* The offsets that test_abi.c checks in SEVM_Config. sizeof and & need an unmanaged type. */
        SevmConfig c = default;
        Assert.Equal(16 + 10 * sizeof(IntPtr), sizeof(SevmConfig));
        Assert.Equal(4, (byte*)&c.StackSize - (byte*)&c);
        Assert.Equal(8, (byte*)&c.MaxCallDepth - (byte*)&c);
        Assert.Equal(16 + 7 * sizeof(IntPtr), (byte*)&c.MemoryLimit - (byte*)&c);
        c.MultiThreaded = true;
        for (int i = 0; i < 10; i++) /* user, alloc, free, four hooks for the mutexes, memory_limit, two more hooks */
            Assert.Equal(i is >= 3 and not 7, ((IntPtr*)((byte*)&c + 16))[i] != IntPtr.Zero);
        c.MultiThreaded = false;
        Assert.False(c.MultiThreaded);
    }

    [Fact]
    public unsafe void ThreadConfigHasTheNativeLayout()
    {
        NativeThreadConfig c = default;
        Assert.Equal(16 + 3 * sizeof(IntPtr), sizeof(NativeThreadConfig));
        Assert.Equal(4, (byte*)&c.Slice - (byte*)&c);
        Assert.Equal(8, (byte*)&c.MaxThreads - (byte*)&c);
        Assert.Equal(16 + sizeof(IntPtr), (byte*)&c.Clock - (byte*)&c);
        Assert.Equal(16 + 2 * sizeof(IntPtr), (byte*)&c.Sleep - (byte*)&c);
    }

    [Fact]
    public void TheIntendedBuildIsTested()
    {
        string framework = typeof(SevmVm).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;
#if SEVM_NETSTANDARD
        Assert.StartsWith(".NETStandard,", framework);
#else
        Assert.StartsWith(".NETCoreApp,", framework);
#endif
    }
}
