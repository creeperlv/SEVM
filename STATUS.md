# SEVM Status

**Last updated:** 2026-12-21 · **Current phase:** 9, native collector, finished · **Next task:** JS-01

This file shows only the newest state. Plan and task definitions: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md). Rules for updating this file: [AGENTS.md](AGENTS.md).

## Summary

The VM core and the assembler tools work. `sevmasm` assembles, links, disassembles and inspects modules, and its programs run in the real VM. `sevm-urt` runs programs with files, processes, threads and sockets. It calls native libraries through libffi when started with `--allow-ffi`. `sevmciltc` translates C# programs and signs modules, and runs as a part of `dotnet build`. The NuGet package `Sevm.Sdk` brings this to projects outside of the repository. C# programs can use the garbage collector [sevmgc](docs/Tools/SEVMGC.md), which is off by default. Where the host allows it, a native collector in the VM does its work, about 10 to 20 times faster in a collection. Programs in native code can then use threads. The limited BCL is `SevmCore` for every host and `Sevm.Net.Standard` for `sevm-urt`. `sevm.hpp` is the C++ wrapper, and `Sevm.Binding` the C# binding, with a NuGet package that contains the native libraries. `samples/stdio` shows both sides in C#: a host with its own stdio syscalls, and programs that use them.

## Phases

| Phase | State | Tasks done |
| :--- | :--- | :--- |
| 0 Foundations | Done | 5 / 5 (F-05 withdrawn) |
| 1 VM | Done | 16 / 16 |
| 2 ASM | Done | 7 / 7 |
| 3 URT (POSIX, then FFI) | Done | 15 / 15 |
| 4 CIL transpiler and limited BCL | Done | 17 / 17 |
| 5 Bindings | Done | 8 / 8 |
| 7 `sevmgc`, garbage collector | Done | 7 / 7 |
| 9 Native collector, before Phase 8 | Done | 7 / 7 |
| 8 JavaScript: `sevmjsc`, `jsrt` | Planned | 0 / 14 |
| 6 URT with .NET Standard BCL | Not planned in this stage | – |

## Tasks of the current phase

States: `todo`, `doing`, `blocked`, `done`.

| Task | State | Notes |
| :--- | :--- | :--- |
| NGC-01 | done | The VM has the collector and `SEVM_EnableGC`. See [SEVMGC.md](docs/Tools/SEVMGC.md#native-collector) |
| NGC-02 | done | `tests/gc/fuzz`. A minute with 6 processes, 1.5 million runs, found nothing |
| NGC-03 | done | `sevmgc.sevm` forwards to the VM. `sevm-urt` turns the native collector on; `--no-native-gc` is for tests of the other one |
| NGC-04 | done | Off until a module asks for it with `gc_configure(5, 1)`. A frame costs about 250 ns in a collection |
| NGC-05 | done | `sevmciltc --gc-native`. With half of the registers ignored on purpose, 17 tests fail |
| NGC-06 | done | All CPUs stop for a collection. Tested with threads in every kind of blocking call of `sevm-urt` |
| NGC-07 | done | `SevmGarbageCollector` is `true` or `native`. Sample `palindromes`. Programs translated in Phase 7 run unchanged with both collectors |
| GC-01 to GC-07 | done | The package `Sevm.Sdk` with `sevmgc.sevm` is built locally and not published |
| BND-01 to BND-08 | done | The NuGet package is built locally and not published |

## Next steps

1. Phase 8, starting with JS-01. Design: [JSCompiler.md](docs/Tools/JSCompiler.md). The owner must decide on the parser (D-37) before JS-04.

Phase 6, the URT with a .NET Standard BCL, needs a plan from the owner first.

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
| D-32 | `sevmgc`: garbage collector as a guest module with a shadow stack, for JavaScript and C# |
| D-38 | Before the JavaScript compiler: an optional native collector in the VM, reached through syscalls. `sevmgc.sevm` stays as the fallback. Threads come last, by stopping all CPUs (D-40) |
| D-34 | After it, a JavaScript compiler with a limited runtime library `jsrt` |
| D-35 | JavaScript modules can be bundled or separate |
| D-28 | In the limited BCL, string length and indexing count UTF-8 bytes |
| D-30 | FFI passing rules: the transpiler, not the runtime, skips length headers; native pointers are mapped explicitly with a length; closures can be freed |
| – | No GitHub Actions workflow. Windows x64 and Linux x64 (WSL) are verified for every task, Linux arm64 and macOS arm64 from time to time |

**Open, needs the owner:** D-37, the parser for JavaScript.

**Still proposed:** all others. They settle smaller details, and work continues with their defaults.

## Stub registry

Rules: [AGENTS.md](AGENTS.md#stubs). Next free ID: **S-005**.

| ID | Location | Missing | Replaced by |
| :--- | :--- | :--- | :--- |

## Verified platforms

| Platform | Build | Tests |
| :--- | :--- | :--- |
| Windows x64 | MSVC 14.52 | All C and C# tests pass |
| Linux x64 (WSL) | GCC 14.2, Clang 19 | All C and C# tests pass, the C tests also with ASan/UBSan and TSan |
| Linux arm64 (Debian 12) | GCC 12.2 | Basic tests pass on 2026-12-21: CTest without the differential, fuzz replay, MSBuild and CMake project tests. The C# unit tests were not run |
| macOS arm64 (15) | Apple Clang 17 | All C and C# tests pass on 2026-12-21, on .NET 11 with `DOTNET_ROLL_FORWARD=Major` |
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

`tests/gc/bench`, nanoseconds without a collector → with `sevmgc.sevm` alone → with the native collector, on the same machine. More in [SEVMGC.md](docs/Tools/SEVMGC.md#cost).

| Operation | MSVC | GCC |
| :--- | :--- | :--- |
| Call with a frame | 69 → 109 → 108, in native code 65 | 46 → 76 → 76, in native code 56 |
| Small object that is dropped | 144 → 514 → 205 | 106 → 298 → 103 |
| Collection, for each object in use | 387 → 19 | 239 → 19 |

In native code, a small object that is dropped takes 162 (MSVC) and 90 (GCC). `tests/gc/bench_threads`: with 8 threads instead of 1, a program that only allocates takes 1.5 (MSVC) and 2.8 (GCC) times as long, and one with other work 0.24 and 0.32 times.

## Known problems

- Threads with the native collector wait for each other when they allocate, because the VM has one lock.
- The repository has no license file, so the NuGet package names no license.
- The Linux library in the package needs glibc 2.38, because it is built on the development machine.
- The `netstandard2.0` build of the C# binding is tested on .NET 10 only, not on .NET Framework.
- A native pointer returned through FFI is declared as `uint64`. On 32-bit platforms this does not match the native type. These are not verified for now.
- `$module_init` of transpiled modules is not safe if two host threads make the first calls at the same time. The host makes its first call alone.
