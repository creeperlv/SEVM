# Sevm.Sdk

Builds C# projects to modules for SEVM, the Simple Embeddable VM.

```xml
<Project Sdk="Sevm.Sdk/0.1.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <UseSevmNetStandard>true</UseSevmNetStandard>
  </PropertyGroup>
</Project>
```

```csharp
using System;

public static class Program
{
    public static void Main() => Console.WriteLine("Hello, World!");
}
```

`dotnet build` writes the `.sevm` file next to the `.dll`. Run it with `sevm-urt`, or load it in your own program. The package contains neither the VM nor `sevm-urt`. It needs the .NET SDK 10 or newer.

| Property | Effect |
| :--- | :--- |
| `OutputType` | `Exe` makes a module. Other projects are libraries, which become a part of the modules that use them |
| `SevmModule` | `true` makes a module of a library, for a host or for other modules |
| `UseSevmNetStandard` | `true` adds `Console`, `File`, `Environment`, `Posix` and `DllImport`. They work only in `sevm-urt`, so leave it out for your own host |
| `SevmGarbageCollector` | `true` releases unused objects. Puts the module `sevmgc.sevm`, which the program then needs, next to it. `native` uses the collector of the VM instead, which `sevm-urt` has. It is faster and allows threads |

`SevmCore`, with the basic types, and `sevmciltcore`, with `Memory` and attributes such as `[SevmSyscall]`, are always there. `docs/Tools/CSHARP-GUIDE.md` in the repository of SEVM describes the supported part of C# and all other properties.
