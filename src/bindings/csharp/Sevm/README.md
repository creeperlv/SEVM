# Sevm

Embeds SEVM, the Simple Embeddable VM, in .NET programs. The package contains the native library for Windows x64 and Linux x64 (glibc 2.38 or newer).

```csharp
using Sevm;

using var vm = new SevmVm();
vm.RegisterNative("app", "log", call =>
    Console.WriteLine(call.Cpu.ReadText(call.Argument<ulong>(0), call.Argument<int>(1))));
vm.LoadModuleFile("plugin.sevm");

using SevmCpu cpu = vm.CreateCpu();
int quotient = cpu.Call<int>("divide", 6, 3);
```

Errors of the guest, such as a division by zero or an access outside of its memory, throw a `SevmException`. The VM stays usable. A host function can throw a `SevmGuestException`, which the guest can catch.
