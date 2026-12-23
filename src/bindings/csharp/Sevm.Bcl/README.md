# Sevm.Bcl

Runs .NET programs for SEVM, the Simple Embeddable VM, inside a .NET program. `Console`, `File`, `Directory`, `Environment` and so on work in the guest, and the host decides what is behind them. The package contains the native library for Windows x64 and Linux x64 (glibc 2.38 or newer).

```csharp
using Sevm;

var options = new SevmBclOptions { InheritStdio = true };
options.Mounts["/"] = new SevmDirectoryFileSystem("/home/me/.app/vm/instance"); // the guest opens "/test"
options.Mounts["/tmp"] = new SevmMemoryFileSystem(limit: 16 << 20);
options.Arguments.Add("one");

using var vm = new SevmVm();
vm.Attach(options);
SevmModule program = vm.LoadModuleFile("program.sevm");
using SevmCpu cpu = vm.CreateCpu();
int exitCode = cpu.Call<int>(program.EntryPoint);
```

The guest finds nothing else: no other files, no variables of the process, no network. `EmulatedThreads = true` lets it start threads, which take turns on the thread of the host.

For everything else, derive from `SevmFileSystem`. Files are ordinary streams, so `GZipStream`, `CryptoStream` or an archive can be behind them:

```csharp
class Greeting : SevmFileSystem
{
    public override Stream Open(string path, SevmOpenFlags flags, int permissions) =>
        path == "/hello" && !flags.CanWrite() ? new MemoryStream("Hello!"u8.ToArray(), writable: false)
            : throw new FileNotFoundException();
}
```

Exceptions such as `FileNotFoundException` become errors of the guest. Any other exception ends the program, and is the inner exception of the `SevmException`.
