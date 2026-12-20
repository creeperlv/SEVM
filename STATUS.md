# SEVM Status

**Last updated:** 2026-12-21 · **Current phase:** 3, URT · **Next task:** URT-06

This file shows only the newest state. Plan and task definitions: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md). Rules for updating this file: [AGENTS.md](AGENTS.md).

## Summary

The VM core and the assembler tools work. `sevmasm` assembles, links, disassembles and inspects modules, and its programs run in the real VM. `sevm-urt` runs programs with files, processes, threads and sockets. There is no FFI and no transpiler yet.

## Phases

| Phase | State | Tasks done |
| :--- | :--- | :--- |
| 0 Foundations | Done | 5 / 5 (F-05 withdrawn) |
| 1 VM | Done | 15 / 15 |
| 2 ASM | Done | 7 / 7 |
| 3 URT (POSIX, then FFI) | Started | 5 / 15 |
| 4 CIL transpiler and limited BCL | Not started | 0 / 14 |
| 5 Bindings | Not started | 0 / 6 |
| 6 URT with .NET Standard BCL | Not planned in this stage | – |

## Tasks of the current phase

States: `todo`, `doing`, `blocked`, `done`.

| Task | State | Notes |
| :--- | :--- | :--- |
| URT-01 to URT-05 | done | |
| URT-06 | doing | SEVM parent and child still to be tested |
| URT-07, URT-08 | doing | Tests with several threads are missing |
| URT-09, URT-10 | doing | C tests pass, SEVM client and server are missing |
| URT-11 | doing | `std.sevmasm` exists, samples do not |
| URT-12 to URT-15 | todo | |

## Next steps

1. URT-06 to URT-11: samples and programs with several threads and processes.
2. URT-13 to URT-15: FFI.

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
| D-24 | Assembler and linker are written in C# |
| D-27 | No garbage collector for transpiled C# in this stage |
| D-28 | In the limited BCL, string length and indexing count UTF-8 bytes |
| D-30 | FFI passing rules: the transpiler, not the runtime, skips length headers; native pointers are mapped explicitly with a length; closures can be freed |
| – | No GitHub Actions workflow. Only Windows x64 and Linux x64 (WSL) are verified for now |

**Still proposed:** all others. They settle smaller details, and work continues with their defaults.

## Stub registry

Rules: [AGENTS.md](AGENTS.md#stubs). Next free ID: **S-004**.

| ID | Location | Missing | Replaced by |
| :--- | :--- | :--- | :--- |
| S-001 | `src/tools/SevmCore/SystemPrimitives.cs`, `String.Length` | Declaration only, rejected by any real use | CIL-06 |
| S-002 | `src/tools/SevmCore/SystemPrimitives.cs`, `Array.Length` | Declaration only, rejected by any real use | CIL-06 |
| S-003 | `src/tools/SevmCore/SystemPrimitives.cs`, `RuntimeHelpers.InitializeArray` | Declaration only | CIL-06, as a transpiler intrinsic |

## Verified platforms

| Platform | Build | Tests |
| :--- | :--- | :--- |
| Windows x64 | MSVC 14.52 | All C and C# tests pass |
| Linux x64 (WSL) | GCC 14.2, Clang 19 | All C and C# tests pass, the C tests also with ASan/UBSan and TSan |
| All other Tier-1 platforms | Not verified for now | Not verified for now |

Tools found on the current development machine:

- **Windows:** Visual Studio 2026 with MSVC 14.52 and bundled vcpkg, CMake 4.4.3, .NET SDK 11.0.101, .NET 10 runtime. libffi is not installed (URT-13).
- **WSL Debian 13 (x64):** GCC, Clang, CMake, make, dotnet, libffi 3.4.8 with headers. Not installed: ninja, valgrind.

## Benchmark baseline (VM-15)

`bench_vm`, nanoseconds per instruction on the current development machine. No target is set.

| Loop | MSVC | GCC | Clang |
| :--- | :--- | :--- | :--- |
| Integer arithmetic | 6.4 | 3.2 | 3.5 |
| Call and return | 5.7 | 4.1 | 4.1 |
| Load and store | 4.7 | 3.3 | 4.0 |
| Alloc and free | 19.8 | 8.7 | 8.5 |

## Known problems

- Programs compiled against `SevmCore` cannot use string indexing, string `+`, or `foreach` over arrays yet, because the required declarations are missing (CIL-06, CIL-10).
