# Embedding SEVM

How to run SEVM modules inside a C, C++ or .NET program. The exact rules are in [DESIGN.md](DESIGN.md#apis) and in the comments of [sevm.h](../src/SEVM/include/sevm.h). [samples/embedding](../samples/embedding) has one complete program per language, which all run the same module. [samples/stdio](../samples/stdio) is a C# host with its own `fopen`, `fread`, `fwrite` and `fclose`, and C# programs that use them. [samples/files](../samples/files) is a C# host that runs .NET programs and decides where their files are.

## Adding SEVM to your project

**C and C++ with CMake.** `add_subdirectory` brings only the libraries, without the tests and tools:

```cmake
add_subdirectory(third_party/SEVM)
target_link_libraries(my_c_program PRIVATE sevm_static)
target_link_libraries(my_cpp_program PRIVATE sevm_static sevm_cpp)
```

| Target | Content |
| :--- | :--- |
| `sevm_static` | The VM as a static library, with `sevm.h` |
| `sevm` | The VM as a shared library, with `sevm.h` |
| `sevm_cpp` | The header `sevm.hpp` for C++17, and `sevm_bcl.hpp`. Link it together with one of the two above |
| `sevm_bcl_static`, `sevm_bcl` | [SEVM.Bcl](#running-net-programs-with-files) with `sevm_bcl.h`, static with `sevm_static`, shared with `sevm`. Leave it out with `SEVM_BUILD_BCL=OFF` |

Without CMake, compile the files in `src/SEVM/source` as C99 with `SEVM_STATIC` defined and `src/SEVM/include` as include directory. They need only the standard library and libm.

**.NET.** The package `Sevm` supports .NET Standard 2.0 and .NET 10, and contains the native library for Windows x64 and Linux x64 (glibc 2.38 or newer). `Sevm.Bcl` adds [files and more](#running-net-programs-with-files) for .NET programs in the VM, and brings `Sevm` with it. They are not published. Build them as described [below](#building-the-nuget-packages), then add the directory as a package source.

## The steps of a host

1. Create a VM.
2. Set the host functions, and a module resolver if modules import others.
3. Load modules.
4. Create a CPU for each thread that runs guest code.
5. Call exported functions.

| | C | C++ | C# |
| :--- | :--- | :--- | :--- |
| VM | `SEVM_CreateVM` | `sevm::Vm::create()` | `new SevmVm()` |
| VM with [settings](#settings) | `SEVM_CreateVMEx` with `SEVM_Config` | `sevm::Vm::create(config)` | `new SevmVm(config)` |
| Host function for `syscall` | `SEVM_SetSyscall` | `vm.set_syscall` | `vm.SetSyscall` |
| Host function for a native symbol | `SEVM_RegisterNative` | `vm.register_native` | `vm.RegisterNative` |
| Module | `SEVM_LoadModule` | `vm.load`, `vm.load_file` | `vm.LoadModule`, `vm.LoadModuleFile` |
| CPU | `SEVM_PrepareCall` | `vm.cpu()` | `vm.CreateCpu()` |
| Call | registers, then `SEVM_Call` | `cpu.call<int>("f", 1, 2)` | `cpu.Call<int>("f", 1, 2)` |
| Errors | `SEVM_Status`, `SEVM_GetLastErrorCPU` | `sevm::Result<T>`; `value()` throws `sevm::Exception` | `SevmException` |
| Release | `SEVM_DestroyVM_CPU`, then `SEVM_DestroyVM` | destructors | `Dispose`, or the garbage collector |

In C++ and C#, a CPU keeps its VM alive, so the order of release does not matter.

A guest can ask with `SYSCALLT` or `SYSCALLRT` whether a syscall exists, so a host may leave functions out. Calling a missing one is a trap.

## Settings

`SEVM_Config` in C, `sevm::Config` in C++ and the unmanaged struct `SevmConfig` in C# set the limits of a VM when it is created. A member that is 0 has its default.

| C and C++ | C# | Meaning |
| :--- | :--- | :--- |
| `stack_size` | `StackSize` | Bytes of stack memory that each CPU gets. Default: 65536 |
| `max_call_depth` | `MaxCallDepth` | Nested calls before a stack overflow. Default: 4096 |
| `memory_limit` | `MemoryLimit` | Bytes that the guest may allocate. Default: no limit |

```c
SEVM_Config config = { 0 };
config.struct_size = sizeof config;
config.stack_size = 256 * 1024;
SEVM_CreateVMEx(&config, &vm);
```

```csharp
using var vm = new SevmVm(new SevmConfig { StackSize = 256 * 1024 });
```

The stack memory is slot 1 of each CPU and not shared. Calls and registers do not use it. A single CPU can get another size: `SEVM_PrepareCallEx`, `vm.cpu(size)` or `vm.CreateCpu(size)`.

## Arguments and results

An argument must have the type that the guest function expects. In C++ and C#, the type of the value decides: pass `5L` or `std::int64_t{5}` for an `int64`. A pointer is a `uint64` that only the guest and the memory functions understand. It is never an address of the host.

A function can have more than 16 arguments. The C++ and C# bindings handle that. In C, register 15 then points to a block of guest memory with the arguments from the 16th on.

## Host functions

The guest can reach nothing except the functions that you give it. There are two kinds: numbered ones for the `syscall` instruction, and named ones for symbols that a module imports with `native func "library" .name`. Use namespaces from `0x0100` on for your own numbers. `sevm-urt` and the VM itself use those below, and 0 is reserved. The only lower one that is useful in your host is the `panic` function of [C# modules](#modules-written-in-c).

```cpp
vm.set_syscall(0x0100, 1, [](std::int32_t a, double b) { return a * b; }).value();
```

```csharp
vm.SetSyscall(0x0100, 1, call => call.Return(call.Argument<int>(0) * call.Argument<double>(1)));
```

- **Arguments are untrusted.** Check lengths and indices. The memory functions check every pointer, so reading through them is safe with any value.
- **Errors.** A handler in C returns `SEVM_Trap(cpu, status, message)`. In C++ and C#, an exception does the same and never passes through the VM. In C#, it is the `InnerException` of the `SevmException` that the call throws. No guest can catch such an error.
- **Exceptions for the guest.** To let a C# program catch an error, return `SEVM_Throw(cpu, "Game.UnknownItemException", message)` in C, return `sevm::Error{sevm::Status::Trap, message, "Game.UnknownItemException"}` in C++, or throw a `SevmGuestException` in C#. The program gets a [`HostException`](Tools/Exceptions.md#exceptions-from-the-host). If nothing catches it, the call fails as with any other exception. A JavaScript program cannot catch it.
- **Calling back.** A handler may call a function of the guest with `SEVM_CallNested`, `cpu.call_nested` or `cpu.CallNested`.
- **Waiting.** In a coroutine, a handler can suspend the guest: it returns `SEVM_YIELDED` in C, `sevm::Status::Yielded` in C++, or calls `call.Yield()` in C#. The host continues the CPU with `run` later.

## Guest memory

Host and guest can share data in three ways:

| Way | Use |
| :--- | :--- |
| Read and write with copies | The default. Always safe |
| A pin | Direct access from the host to a block. It stays in place until you unpin it |
| A map | Gives the guest access to memory of the host, such as a frame buffer or a `byte[]` |

A raw pointer from `SEVM_GetMemValuePtr` or `cpu.data()` is valid only until the handler returns, calls the guest, enters a blocking section, or the block is freed.

Text has no fixed form. Assembly modules usually pass a pointer and a length, or text that ends with NUL. Strings of modules written in C# have a length in front: use `read_string` and `new_string` in C++, `ReadString` and `NewString` in C#.

## Modules written in C#

A C# method with `[SevmSyscall]` becomes a call of your host function, and `[SevmExport]` makes a method callable:

```csharp
using sevmciltcore;

public static class Plugin
{
    [SevmSyscall(0x0100, 1)] private static extern void Log(string text);

    [SevmExport("greet")]
    public static int Greet(string name)
    {
        Log("Hello, " + name);
        return name.Length;
    }
}
```

```csharp
vm.SetSyscall(0x0100, 1, call => Console.WriteLine(call.Cpu.ReadString(call.Argument<ulong>(0))));
ulong name = cpu.NewString("World");
int length = cpu.Call<int>("greet", name);
```

Such a module uses `SevmCore` and `sevmciltcore`, which need nothing from the host. `Console`, `File` and `Environment` are in `Sevm.Net.Standard`, which needs `sevm-urt` or [SEVM.Bcl](#running-net-programs-with-files) in your host. See [CSHARP-GUIDE.md](Tools/CSHARP-GUIDE.md#which-libraries-to-use) for how to build the module. With the package `Sevm.Sdk`, a library project with `SevmModule` set to `true` is enough.

An error in the module, such as an index out of range, ends the call. To get its .NET message as well, provide the syscall `0x0001:0x0002`, which gets the address and length of the text:

```csharp
vm.SetSyscall(0x0001, 2, call => throw new SevmException(SevmStatus.Trap,
    call.Cpu.ReadText(call.Argument<ulong>(0), call.Argument<int>(1))));
```

### Running .NET programs with files

SEVM.Bcl gives a VM the syscalls behind `Console`, `File`, `Directory`, `Environment` and so on. Your host decides what the program finds: a directory, files in memory, or a file system of your own, each at a path of the guest. Attach it before any CPU runs:

| C | C++ | C# |
| :--- | :--- | :--- |
| `SEVMBcl_Attach(vm, &config, &bcl)` in `sevm_bcl.h` | `sevm::bcl::attach(vm, options)` in `sevm_bcl.hpp` | `vm.Attach(options)` in the package `Sevm.Bcl` |

```csharp
var options = new SevmBclOptions { InheritStdio = true };
options.Mounts["/"] = new SevmDirectoryFileSystem("/home/me/.app/vm/instance"); // "/test" is "test" in it
options.Mounts["/tmp"] = new SevmMemoryFileSystem(limit: 16 << 20);
vm.Attach(options);
```

The program gets nothing else of your process. [BCL.md](Tools/BCL.md) explains file systems and all rules.

### With the garbage collector

A C# program that was translated with `SevmGarbageCollector` needs a host that turns the collector on, before any call: `SEVM_EnableGC` in C, `vm.enable_gc()` in C++, `vm.EnableGC()` in C#.

- **Give the guest an object** that the collector releases with `SEVM_AllocGCObject`, `cpu.alloc_object` or `cpu.AllocateObject`. Memory from `SEVM_AllocMem` stays until somebody frees it.
- **Keep an object** for later with a handle. Without one, the next call into the guest can release it.
- **After a call that failed**, reset the CPU before you use it again.
- **For short pauses**, let the collector work [in steps](Tools/GarbageCollector.md#collections-in-steps), for example `cpu.StepGC(TimeSpan.FromMilliseconds(0.5))` in each turn of a game.

```cpp
std::uint32_t list = vm.new_handle(cpu.call<sevm::Ptr>("create_list").value()).value();
if (!cpu.call("add", vm.handle_target(list), 5))
    cpu.reset_gc_stack().value();
vm.free_handle(list).value();
```

```csharp
uint list = vm.NewHandle(cpu.Call<ulong>("create_list"));
cpu.Call("add", vm.GetHandleTarget(list), 5);
vm.FreeHandle(list);
```

All functions are in [GarbageCollector.md](Tools/GarbageCollector.md#hosts).

## Errors

A call that fails has a status and a message. If an exception ended it, the host can ask for its type and its message separately:

| C | C++ | C# |
| :--- | :--- | :--- |
| `SEVM_GetUncaughtType(cpu)` | `cpu.uncaught_type()` | `SevmException.UncaughtType` |
| `SEVM_GetUncaughtMessage(cpu)` | `cpu.uncaught_message()` | `SevmException.UncaughtMessage` |

They are empty, or `null`, if the reason was something else: a trap from the host, an endless recursion, or an access to `null` or a division by zero without any `try` around it. The type of a program without memory is `System.OutOfMemoryException`, and the status is `SEVM_ERR_TRAP` as for all exceptions.

The stack trace, from `SEVM_GetStackTrace` or `SevmException.GuestStackTrace`, has files and lines if the program was built with [`SevmSourceLines`](Tools/CSHARP-GUIDE.md#build-settings).

## Threads

By default, only one thread at a time may use a VM. Turn on thread support to run several CPUs at once: the mutex hooks of `SEVM_Config` in C, `Config::threads` in C++, `SevmConfig.MultiThreaded` in C#. One CPU still belongs to one thread at a time.

A host function that blocks should enter a blocking section (`SEVM_EnterBlocking`, `cpu.enter_blocking()`, `cpu.EnterBlocking()`). Otherwise, memory that other CPUs release stays allocated until it returns. Inside the section, use only pinned memory.

With the [garbage collector](Tools/GarbageCollector.md#threads), a collection also waits for every host function outside of such a section. A host function that runs *another* CPU of the VM on its thread must therefore enter one first. In C, also set `mutex_wait` and `mutex_wake`, a condition variable for the same mutex, so that waiting threads sleep. The bindings do this.

### Threads of the guest

A program that starts threads needs a host that offers them. The VM can run them all on your thread, in turns:

| Language | Turn on | A loop of your own |
| :--- | :--- | :--- |
| C | `SEVM_EnableEmulatedThreads(vm, &config)` | `SEVM_RunThreads(vm, rounds)` |
| C++ | `vm.enable_emulated_threads()` | `vm.run_threads(rounds)` |
| C# | `vm.EnableEmulatedThreads()` | `vm.RunThreads(rounds)` |
| With `SEVM.Bcl` | `SEVMBCL_EMULATED_THREADS`, `Options::emulated_threads`, `SevmBclOptions.EmulatedThreads` | as above |

A normal call then runs the threads of the guest too, until the function returns. With a loop of your own, begin calls on several CPUs, and each `run_threads(1)` gives every one of them a turn:

```csharp
using var vm = new SevmVm();
vm.EnableEmulatedThreads(slice: 500);
/* load a module */
foreach (SevmCpu cpu in actors)
    cpu.Begin(vm.FindSymbol("think"));
while (vm.RunThreads(1) != SevmStatus.Halted)
    DrawFrame();
```

In C#, `call.Cpu` of a host function that a guest thread calls is valid only until the function returns. `call.EndProgram(code)` ends the program from any thread. All rules are in [DESIGN.md](DESIGN.md#emulated-threads).

## Running untrusted modules

A module cannot access memory of the host, and an error in it ends only its call. You still have to limit what it uses:

- **Time.** Run the guest in portions with `SEVM_Run(cpu, count)`, or stop all CPUs of the VM from another thread with `SEVM_RequestStop`. After a stop, use a new VM.
- **Memory.** Set `memory_limit` of `SEVM_Config`, `Config::memory_limit` in C++, or `SevmConfig.MemoryLimit` in C#. It limits the blocks that the guest and the host allocate in the memory of the guest. Beyond it, `ALLOC` and `REALLOC` give a null pointer, which ends a C# program with `System.OutOfMemoryException`. Modules, stacks and call frames do not count.
- **Origin.** Signed modules load only if a signature verifier accepts them, or you allow unverified ones. Unsigned modules always load, so check for yourself whether a file must be signed.

## Building the NuGet packages

Each platform builds its native libraries. Then one of them makes the packages in `build/packages`:

```text
cmake -P scripts/package-native.cmake
wsl -- cmake -P scripts/package-native.cmake
dotnet pack src/bindings/csharp/Sevm -c Release -o build/packages
dotnet pack src/bindings/csharp/Sevm.Bcl -c Release -o build/packages
```

`scripts/test-package.cmake` installs the packages into fresh projects and runs the samples with them. Its first lines show how to run it on both platforms.

`Sevm.Bcl` needs exactly the version of `Sevm` that it was built with.

The assembly of `Sevm` is named `Sevm.Binding.dll`, because Windows cannot hold `Sevm.dll` and the native `sevm.dll` in one directory.
