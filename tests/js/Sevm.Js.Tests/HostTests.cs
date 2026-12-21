namespace Sevm.Js.Tests;

/// <summary>Programs in a host of their own, without sevm-urt: sevm:host, jobs and uncaught exceptions.</summary>
public class HostTests
{
    private static List<string> Run(string source, bool stress = false, Action<SevmVm, List<string>>? prepare = null)
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("sevmjsc").FullName, "main.js");
        try
        {
            File.WriteAllText(path, "import { syscall, syscallExists, createBuffer } from 'sevm:host';\nconst print = x => syscall(0x100, 1, String(x));\n" + source);
            var diagnostics = new Diagnostics();
            var file = Program.Translate(path, new Options { Name = "main" }, [Library.Host], diagnostics);
            Assert.True(file != null, string.Join("\n", diagnostics.All));
            file!.AppendNames();
            using var runtime = new Runtime(stress);
            List<string> output = [];
            runtime.Vm.SetSyscall(0x100, 1, call => output.Add(call.Cpu.ReadCString(call.Argument<ulong>(0))));
            runtime.Vm.SetSyscall(1, 2, call => throw new SevmException(SevmStatus.Trap, call.Cpu.ReadText(call.Argument<ulong>(0), call.Argument<int>(1))));
            prepare?.Invoke(runtime.Vm, output);
            SevmModule program = runtime.Vm.LoadModule(file.ToBytes());
            Assert.Equal(0, runtime.Cpu.Call<int>(program.EntryPoint));
            return output;
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Syscalls(bool stress)
    {
        List<long> numbers = [];
        List<string> output = Run("""
            print([syscallExists(0x100, 1), syscallExists(0x100, 99), syscallExists(0x10100, 1), syscallExists("x"), syscallExists(1.5, 1)]);
            print(syscall(0x100, 2, 1.9, -1.9, 2 ** 53, -(2 ** 63), 2 ** 63, true, null, undefined));
            print(syscall(0x100, 3));
            print(syscall(0x100, 1, "ünïcödé 😀"));
            for (const bad of [() => syscall(0x100, 99), () => syscall(), () => syscall(0x100, 2, {}), () => syscall(0x100, 2, 1, 2, 3, 4, 5, 6, 7, 8, 9)])
                try { bad(); } catch (e) { print(e); }
            const b = createBuffer(8);
            print([b.length, b.get(0), b.get(8), b.get(-1), b.set(1, 300), b.get(1), Object.prototype.toString.call(b)]);
            print([b.write("héllo wörld"), b.text(0, 6), b.text(-2), b.write("zz", 7), b.write("x", 99), b.text().length]);
            print([syscall(0x100, 4, b, b.length), b.text()]);
            for (const bad of [() => createBuffer(-1), () => createBuffer("1"), () => b.set(8, 1), () => b.get.call({}, 1)])
                try { bad(); } catch (e) { print(e.name); }
            """, stress, (vm, _) =>
        {
            vm.SetSyscall(0x100, 2, call =>
            {
                for (int i = 0; i < 8; i++)
                    numbers.Add(call.Argument<long>(i));
                call.Return(-5);
            });
            vm.SetSyscall(0x100, 3, call => call.Return(1L << 40));
            vm.SetSyscall(0x100, 4, call =>
            {
                using SevmPin memory = call.Cpu.Pin(call.Argument<ulong>(0), call.Argument<uint>(1), writable: true);
                "from C#!"u8.CopyTo(memory.Span);
                call.Return(8);
            });
        });
        Assert.Equal([1, -1, 1L << 53, long.MinValue, long.MinValue, 1, 0, 0], numbers);
        Assert.Equal(["true,false,false,false,false", "-5", "1099511627776", "ünïcödé 😀", "0",
            "TypeError: The host has no syscall 256:99", "TypeError: The host has no syscall undefined:undefined", "TypeError: A syscall cannot get #<Object>",
            "RangeError: A syscall can have at most 8 arguments", "8,0,,,,44,[object Buffer]", "8,héllo, w,1,0,7", "8,from C#!",
            "RangeError", "RangeError", "RangeError", "TypeError"], output);
    }

    [Fact]
    public void Jobs() => Assert.Equal(["code", "1", "2"],
        Run("Promise.resolve(1).then(v => { print(v); return v + 1; }).then(print); print('code');"));

    [Theory]
    [InlineData("throw new TypeError('out');", "Uncaught TypeError: out")]
    [InlineData("throw { toString() { return 'mine'; } };", "Uncaught mine")]
    [InlineData("throw { toString() { throw 1; } };", "Uncaught object")]
    [InlineData("Promise.reject('no');", "Uncaught no")]
    [InlineData("throw Symbol('s');", "Uncaught Symbol(s)")]
    public void Uncaught(string source, string message)
    {
        var e = Assert.Throws<SevmException>(() => Run(source));
        Assert.Contains(message, e.Message);
    }
}
