# SEVM Status

**Last updated:** 2026-12-20 · **Current phase:** 0, Foundations (started) · **Next task:** F-01 (in progress)

This file shows only the newest state. Plan and task definitions: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md). Rules for updating this file: [AGENTS.md](AGENTS.md).

## Summary

The design documents and the implementation plan exist. Nothing is executable yet: there is no VM, assembler, runtime or transpiler code. The only code is `src/tools/SevmCore`, a small set of .NET type declarations.

## Phases

| Phase | State | Tasks done |
| :--- | :--- | :--- |
| 0 Foundations | Started | 0 / 5 (F-05 withdrawn) |
| 1 VM | Not started | 0 / 15 |
| 2 ASM | Not started | 0 / 7 |
| 3 URT (POSIX, then FFI) | Not started | 0 / 15 |
| 4 CIL transpiler and limited BCL | Not started | 0 / 14 |
| 5 Bindings | Not started | 0 / 6 |
| 6 URT with .NET Standard BCL | Not planned in this stage | – |

## Tasks of the current phase

States: `todo`, `doing`, `blocked`, `done`.

| Task | State | Notes |
| :--- | :--- | :--- |
| F-01 Write decisions into the specs | doing | In the specs: D-01, D-03, D-04, D-19, D-22, D-23, D-24, D-30. Missing: the rest, including the D-20 API list and `URT-SYSCALLS.md` |
| F-02 CMake project | todo | |
| F-03 C# solution | todo | |
| F-04 Stub check script | todo | Until then compare with `git grep "STUB(S-" -- src` by hand |
| F-05 CI | withdrawn | Owner decision: no GitHub Actions workflow |
| F-06 C test harness | todo | |

## Next steps

1. Owner reviews the remaining proposals below.
2. Finish F-01, then F-02, F-03 and F-06, then F-04.
3. Start VM-01.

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
| S-001 | `src/tools/SevmCore/SystemPrimitives.cs`, `String.Length` | `extern` without an implementation | CIL-06 |
| S-002 | `src/tools/SevmCore/SystemPrimitives.cs`, `Array.Length` | `extern` without an implementation | CIL-06 |
| S-003 | `src/tools/SevmCore/SystemPrimitives.cs`, `RuntimeHelpers.InitializeArray` | Empty body. **Breaks the "fail loudly" rule** | CIL-06, as a transpiler intrinsic |

These three were there before the stub rules and have no `STUB(S-nnn)` markers in the source yet. F-04 adds them.

## Verified platforms

No product code exists, so nothing has been verified.

| Platform | Build | Tests |
| :--- | :--- | :--- |
| Windows x64 | – | – |
| Linux x64 (WSL) | – | – |
| All other Tier-1 platforms | Not verified for now | Not verified for now |

Tools found on the current development machine:

- **Windows:** Visual Studio 2026 with MSVC 14.52 and bundled vcpkg, CMake 4.4.3, .NET SDK 11.0.101, .NET 10 runtime. libffi is not installed (URT-13).
- **WSL Debian 13 (x64):** GCC, Clang, CMake, make, dotnet, libffi 3.4.8 with headers. Not installed: ninja, valgrind.

## Known problems

- `SevmCore` builds with three warnings: CS0626 twice (S-001, S-002) and CS8021, missing `RuntimeMetadataVersion` (F-03).
- Programs compiled against `SevmCore` cannot use string indexing, string `+`, or `foreach` over arrays yet, because the required declarations are missing (CIL-06, CIL-10).
