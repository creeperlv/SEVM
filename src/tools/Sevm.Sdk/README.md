# Sevm.Sdk

Builds C# and JavaScript projects to modules for SEVM, the Simple Embeddable VM.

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
| `SevmSourceLines` | `true` adds files and lines to stack traces |
| `SevmGarbageCollector` | `true` releases unused objects. The program then needs a host with the garbage collector of the VM, such as `sevm-urt` |

JavaScript needs no C# in the project. Each item is the main file of a module, and the imported files become a part of it. `docs/Tools/JAVASCRIPT-GUIDE.md` in the repository tells more.

```xml
<Project Sdk="Sevm.Sdk/0.1.0">
  <ItemGroup>
    <SevmJavaScript Include="main.js" Urt="true" />
  </ItemGroup>
</Project>
```

`SevmCore`, with the basic types, and `sevmciltcore`, with `Memory` and attributes such as `[SevmSyscall]`, are always there. `docs/Tools/CSHARP-GUIDE.md` in the repository of SEVM describes the supported part of C# and all other properties.
