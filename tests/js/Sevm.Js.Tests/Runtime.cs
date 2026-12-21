using System.Reflection;
using System.Text;
using Sevm.Cil;

namespace Sevm.Js.Tests;

/// <summary>jsrt in a VM. The tests are a host that uses its exports.</summary>
public sealed class Runtime : IDisposable
{
    public const ulong Undefined = 0xFFF9000000000000, Null = Undefined | 1, False = Undefined | 2, True = Undefined | 3, Exception = 0xFFFA000000000000;

    private static readonly byte[] normal = Translate(false), stress = Translate(true);

    public SevmVm Vm { get; } = new();
    public SevmCpu Cpu { get; }
    private readonly Dictionary<string, ulong> symbols = [];

    public Runtime(bool stressed = false)
    {
        Vm.EnableGC();
        Vm.PanicHandler = null;
        Vm.LoadModule(stressed ? stress : normal);
        Cpu = Vm.CreateCpu();
        Call("js_start");
    }

    public void Dispose()
    {
        Cpu.Dispose();
        Vm.Dispose();
    }

    private static byte[] Translate(bool stressed)
    {
        string path = typeof(Runtime).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Runtime").Value!;
        var diagnostics = new Cil.Diagnostics();
        var file = Cil.Program.Translate(path, diagnostics, true, stressed);
        Assert.True(file != null, string.Join("\n", diagnostics.Errors));
        file!.Name = "jsrt";
        file.AppendNames();
        return file.ToBytes();
    }

    public ulong Call(string name, params SevmValue[] arguments)
    {
        if (!symbols.TryGetValue(name, out ulong function))
            symbols[name] = function = Vm.FindSymbol("jsrt!" + name);
        return Cpu.Call<ulong>(function, arguments);
    }

    /// <summary>The value stays, because nothing else keeps it between two calls.</summary>
    public ulong Keep(ulong value)
    {
        if (value >= 0xFFFC000000000000)
            Vm.NewHandle(value << 32);
        return value;
    }

    public ulong Text(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        ulong block = Cpu.Allocate((uint)utf8.Length + 1);
        Cpu.Write(block, utf8);
        ulong value = Keep(Call("js_from_text", block, (uint)utf8.Length));
        Cpu.Free(block);
        return value;
    }

    public static ulong Number(double d) => BitConverter.DoubleToUInt64Bits(d);
    public static ulong Number(int i) => Number((double)i);
    public static double Number(ulong v) => BitConverter.UInt64BitsToDouble(v);

    public string Text(ulong value)
    {
        ulong text = Call("js_to_text", value);
        return text != 0 ? Cpu.ReadString(text)! : "exception " + Text(Keep(Call("js_catch")));
    }
}
