# SEVM Status

**Last updated:** 2026-12-27 · **Current phase:** 10, wishes of hosts, finished · **Next task:** the owner decides

This file shows only the newest state. Plan and task definitions: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md). Rules for updating this file: [AGENTS.md](AGENTS.md).

## Summary

The VM core and the assembler tools work. The VM can run guest threads in turns, without threads of the system. `sevmasm` assembles, links, disassembles and inspects modules, and its programs run in the real VM. `sevm-urt` runs programs with files, processes, threads and sockets. It calls native libraries through libffi when started with `--allow-ffi`. `sevmciltc` translates C# programs and signs modules, and runs as a part of `dotnet build`. The NuGet package `Sevm.Sdk` brings this to projects outside of the repository. C# programs can use the [garbage collector](docs/Tools/GarbageCollector.md) of the VM, also with threads. It is off by default. The limited BCL is `SevmCore` for every host and `Sevm.Net.Standard` for `sevm-urt` and hosts with [SEVM.Bcl](docs/Tools/BCL.md). This native library gives a VM files, console and more, and the host decides what is behind every path. It has bindings for C++ (`sevm_bcl.hpp`) and C# (`Sevm.Bcl`). `sevm.hpp` is the C++ wrapper, and `Sevm.Binding` the C# binding, with a NuGet package that contains the native libraries. `sevmjsc` translates JavaScript modules, with the runtime `jsrt` and, for `sevm-urt`, `jsrt-urt`. `samples/files` is a C# host with a directory, a compressed directory and memory as the files of a .NET program. `samples/stdio` shows both sides in C#: a host with its own stdio syscalls, and programs in C# and JavaScript that use them.

## Phases

| Phase | State | Tasks done |
| :--- | :--- | :--- |
| 0 Foundations | Done | 5 / 5 (F-05 withdrawn) |
| 1 VM | Done | 16 / 16 |
| 2 ASM | Done | 7 / 7 |
| 3 URT (POSIX, then FFI) | Done | 15 / 15 |
| 4 CIL transpiler and limited BCL | Done | 17 / 17 |
| 5 Bindings | Done | 8 / 8 |
| 7 Garbage collector, first as a guest module | Done | 7 / 7 |
| 9 Native collector, before Phase 8 | Done | 9 / 9 |
| 8 JavaScript: `sevmjsc`, `jsrt` | Done | 14 / 14 |
| 6 .NET BCL as a library for every host | Done | 17 / 17 |
| 10 Wishes of hosts | Done | 5 / 5 |

## Tasks of the current phase

States: `todo`, `doing`, `blocked`, `done`.

| Task | State | Notes |
| :--- | :--- | :--- |
| HOST-01 | done | `SEVM_AllocGCHandle` collects before it gives up |
| HOST-02 | done | `SEVM_Throw` for exceptions that a guest can catch, `System.HostException`, and type and message of an exception that nothing catches |
| HOST-03 | done | `sevmciltc --source-lines` and `SevmSourceLines`: files and lines in stack traces |
| HOST-04 | done | `GetType()` with names, `NoInlining` |
| HOST-05 | done | `SEVM_StepGC` and `SEVM_GC_WORK`: collections in steps. Without them, everything is as before |
| BCL-01 | done | `sevmbcl` with file systems for directories and memory, and tests with a C host |
| BCL-02 | done | `sevm-urt --root`, `--mount`, `--memory` |
| BCL-05 | done | `System.IO`, `StringBuilder`, dates and more; compared with .NET, and one program runs in several hosts |
| BCL-03 | done | `sevm_bcl.hpp` |
| BCL-04 | done | `Sevm.Bcl` for .NET Standard 2.0 and .NET 10, files as `Stream` |
| BCL-06 | done | `samples/files`; the NuGet package is built locally and not published |
| BCL-10 | done | Interfaces, `is`, `as`, casts and boxes, in `sevmciltc` and `SevmCore`. Strings and arrays are in a box while they are an `object` ([D-44](docs/IMPLEMENTATION_PLAN.md#2-decisions-on-spec-gaps)) |
| BCL-19 | done | [Emulated threads](docs/DESIGN.md#emulated-threads): the VM runs its CPUs in turns on one thread of the host. In `sevmbcl`, `sevm-urt --emulate-threads` and both bindings |
| BCL-11 | done | [Exceptions](docs/Tools/Exceptions.md): the instruction `EXC`, `try`, `catch`, `when`, `finally`, `throw`, `using`, `lock` and `foreach` over `IEnumerable` in C#, exceptions from `SevmCore` and `Sevm.Net.Standard`, and stack traces. |
| BCL-12 | done | Generic types and methods, one copy for each set of arguments, with `in` and `out`, `T?`, `ValueTuple` and `Tuple`. `SCIL004` stays for virtual methods with type parameters of their own |
| BCL-13 | done | Delegates, lambdas, closures and events, `Func`, `Action`, `Predicate`, `EventHandler`. `in` and `out` also between strings and objects |
| BCL-14 | done | Collections, arrays and strings as `IEnumerable<T>`, `yield`, and LINQ |
| BCL-16 | done | Numbers with all formats and back, `string.Format`, interpolated strings, `Regex`, and all of Unicode in `Rune`, `ToUpper` and comparisons. Results equal those of .NET |
| BCL-15 | done | Threads, tasks, `async` and `await`, async streams, `Parallel`, concurrent collections, and what threads wait for. Also in hosts with emulated threads and without threads |
| BCL-18 | done | Strings stay UTF-8 (D-53) |
| BCL-17 | done | Sockets, `Uri` and `HttpClient` with HTTP/1.1, compared with .NET, also in hosts with emulated threads and without threads |
| BCL-20 | done | `https` in `HttpClient`, and `SslStream` for clients, with TLS 1.2 and 1.3 from Schannel on Windows and from an installed OpenSSL elsewhere (D-55). Compared with .NET against servers with good and bad certificates. No checks for revoked certificates |
| JS-01 | done | `sevmciltc`: function pointers, `[SevmTagged]`, `[SevmReinterpret]`, exports without a check for the initialisation |
| JS-02 | done | `jsrt` in C#: values, strings, exact conversion of numbers to text and back |
| JS-03 | done | Objects, functions, operators |
| JS-04 to JS-09 | done | `sevmjsc` with the whole language of the design, and the library in `jsrt`. `tests/js/programs` compares programs with recorded output of Node.js: normal, with a collection at every allocation, and without optimisations |
| JS-10, JS-11 | done | Bundles, separate modules, exports passed on between them, and `import()` of bundled files |
| JS-12 | done | `sevm:host`, `jsrt-urt`, and the programs of `samples/stdio` in JavaScript in the same C# host |
| JS-13 | done | Promises, asynchronous functions and generators, `for await`, timers |
| JS-14 | done | Caches for properties and global names, small methods inlined by `sevmciltc`, benchmarks, `SevmJavaScript` items in projects and in the package `Sevm.Sdk`, `samples/javascript`, and the [guide](docs/Tools/JAVASCRIPT-GUIDE.md) |
| NGC-01 to NGC-07 | done | The collector in the VM, its fuzzer, registers as roots, threads, sample `palindromes` |
| NGC-08 | done | `sevmgc.sevm` is removed, and so is the code that needed it. Hosts have functions for handles, collections and shadow stacks |
| NGC-09 | done | Hosts can allocate objects of the collector |
| GC-01 to GC-07 | done | The package `Sevm.Sdk` is built locally and not published |
| BND-01 to BND-08 | done | The NuGet package is built locally and not published |

## Next steps

All planned phases are done.

## Decisions

Full text: [section 2 of the plan](docs/IMPLEMENTATION_PLAN.md#2-decisions-on-spec-gaps).

**Decided by the owner:**

| ID | Decision |
| :--- | :--- |
| D-01 | Memory id 1 is the CPU's stack. Id 0 is the null slot and always traps |
| D-03 | Two memory ids per module (code and data) |
| D-04 | Symbol table entries grow from 24 to 32 bytes, adding `Size` |
| D-19, D-20 | `SEVM_Call` does not destroy the CPU. The caller reads the results, then destroys it |
| D-22 | FFI is part of this stage, after the POSIX features, using libffi |
| D-23 | The runtime is `sevm-urt`. `sevmciltcore` is the transpiler's SDK, separate from `SevmCore` |
| D-31 | `SevmCore` has only what works in every host. What needs `sevm-urt`, such as `Console`, `File`, `Posix` and FFI, is in `Sevm.Net.Standard` |
| D-24 | Assembler and linker are written in C# |
| D-27 | No garbage collector for transpiled C# in this stage. Replaced by D-32 for programs that turn it on |
| D-32 | A garbage collector with a shadow stack, for JavaScript and C#. Now a part of the VM (D-41) |
| D-38, D-41 | Before the JavaScript compiler: a native garbage collector in the VM, reached through syscalls. It is the only one; the guest module `sevmgc` is removed. Threads work by stopping all CPUs (D-40) |
| D-34 | After it, a JavaScript compiler with a limited runtime library `jsrt` |
| D-35 | JavaScript modules can be bundled or separate |
| D-37 | `sevmjsc` parses JavaScript with the NuGet package Acornima |
| D-45 to D-48 | Exceptions: one opcode with which the VM drops frames, null pointers and division by zero can be caught, stack traces through two optional syscalls, and `lock` that can be ignored in hosts without threads |
| D-49 | The VM can emulate threads by running its CPUs in turns |
| D-50 | Generics: one copy for each set of arguments |
| D-28 | In the limited BCL, string length and indexing count UTF-8 bytes |
| D-30 | FFI passing rules: the transpiler, not the runtime, skips length headers; native pointers are mapped explicitly with a length; closures can be freed |
| – | No GitHub Actions workflow. Windows x64 and Linux x64 (WSL) are verified for every task, Linux arm64 and macOS arm64 from time to time |

| D-60 | The collector can work in steps. The VM watches the stores for it, not the compiled code |
| D-56 to D-59 | Hosts can throw exceptions that a guest catches, and learn type and message of one that nothing catches. Source lines are a table in the data of the module. `GetType()` has only names |

**Decided during the work on the BCL, open to changes by the owner:**

| ID | Decision |
| :--- | :--- |
| D-51 | Tasks: one lock for all, and in a host without threads a wait runs the work of the pool |
| D-52 | `Regex` matches characters and counts bytes |
| D-53 | Strings stay UTF-8 |
| D-54 | `HttpClient` takes a TLS from the program |
| D-55 | TLS comes from Windows or from an installed OpenSSL, which the owner approved. Sessions work on buffers, so macOS uses OpenSSL too and not Network.framework |

**Still proposed:** all others. They settle smaller details, and work continues with their defaults.

## Stub registry

Rules: [AGENTS.md](AGENTS.md#stubs). Next free ID: **S-006**.

| ID | Location | Missing | Replaced by |
| :--- | :--- | :--- | :--- |
| – | – | No open stubs | – |

## Verified platforms

| Platform | Build | Tests |
| :--- | :--- | :--- |
| Windows x64 | MSVC 14.52 | All C and C# tests pass |
| Linux x64 (WSL) | GCC 14.2, Clang 19 | All C and C# tests pass, the C tests also with ASan/UBSan and TSan |
| Linux arm64 (Debian 12) | GCC 12.2 | Basic tests pass on 2026-12-27, before phase 10, with TLS: CTest without the comparisons with .NET (except network and TLS), fuzz replay, stress, Debug, MSBuild and CMake project tests. The C# unit tests were not run |
| macOS arm64 (15) | Apple Clang 17 | CTest without the fuzz replay and all C# tests pass on 2026-12-27, before phase 10, on .NET 10. TLS uses OpenSSL 3 from Homebrew; 1.3 was checked by hand, because servers of .NET have only 1.2 there |
| All other Tier-1 platforms | Not verified for now | Not verified for now |

Tools found on the current development machine:

- **Windows:** Visual Studio 2026 with MSVC 14.52 and bundled vcpkg, CMake 4.4.3, .NET SDK 11.0.101, .NET 10 runtime. libffi 3.8.0 comes from the pinned `vcpkg.json`; the first configuration took 7 minutes, later ones use vcpkg's cache.
- **WSL Debian 13 (x64):** GCC, Clang, CMake, make, dotnet, libffi 3.4.8 with headers. Not installed: ninja, valgrind.

## Benchmark baseline (VM-15)

`bench_vm`, nanoseconds per instruction on the current development machine. No target is set.

| Loop | MSVC | GCC | Clang |
| :--- | :--- | :--- | :--- |
| Integer arithmetic | 6.4 | 3.2 | 3.5 |
| Call and return | 5.7 | 4.1 | 4.1 |
| Load and store | 4.7 | 3.3 | 4.0 |
| Alloc and free | 19.8 | 8.7 | 8.5 |

`tests/gc/bench`, nanoseconds without → with the garbage collector, on a fast core of the same machine. More in [GarbageCollector.md](docs/Tools/GarbageCollector.md#cost).

| Operation | MSVC | GCC |
| :--- | :--- | :--- |
| Call with a frame | 66 → 64 | 52 → 53 |
| Small object that is dropped | 130 → 162 | 115 → 87 |
| Collection, for each object in use | 18 | 18 |

`tests/gc/bench_threads`: with 8 threads instead of 1, a program that only allocates takes 1.5 (MSVC) and 2.8 (GCC) times as long, and one with other work 0.24 and 0.32 times.

`tests/js/bench` (JS-14), nanoseconds. MSVC on a fast core, without → with caches and inference; GCC in WSL; Node.js 26 with its native compiler for comparison.

| Operation | MSVC | GCC | Node.js |
| :--- | :--- | :--- | :--- |
| Call of a small function | 115 → 116 | 83 | 3.6 |
| Loop with numbers only | 58 → 35 | 17 | 2.0 |
| Methods and properties, 7 for each step | 3853 → 604 | 433 | 3.6 |
| New object with 2 properties, by a method | 5410 → 1479 | 1034 | 6.7 |
| Object literal with 3 properties | 2400 → 546 | 348 | 9.4 |
| Add and read an array element | 1317 → 597 | 421 | 9.9 |
| `for…of`, each element | 724 → 726 | 536 | 16 |
| Sorting 20000 numbers, each | 8339 → 7694 | 5720 | 284 |
| Generator, each value | 465 → 452 | 363 | 17 |

## Known problems

- JavaScript is 15 to 220 times slower than in Node.js, because the VM is an interpreter.
- Differences between `jsrt` and other engines are listed in [JSCompiler.md](docs/Tools/JSCompiler.md#differences-to-other-engines).
- Threads with the garbage collector wait for each other when they allocate, because the VM has one lock.
- The repository has no license file, so the NuGet package names no license.
- The Linux library in the package needs glibc 2.38, because it is built on the development machine.
- The `netstandard2.0` build of the C# binding is tested on .NET 10 only, not on .NET Framework.
- A native pointer returned through FFI is declared as `uint64`. On 32-bit platforms this does not match the native type. These are not verified for now.
- `$module_init` of transpiled modules is not safe if two host threads make the first calls at the same time. The host makes its first call alone.
