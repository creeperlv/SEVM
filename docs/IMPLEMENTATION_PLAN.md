# SEVM Implementation Plan

This is the working plan for building SEVM. It turns [GOAL.md](../GOAL.md), [DESIGN.md](DESIGN.md), [INSTRUCTIONS.md](INSTRUCTIONS.md), [ASSEMBLY.md](ASSEMBLY.md), [SEVM-URT.md](Tools/SEVM-URT.md) and [CILTranspiler.md](Tools/CILTranspiler.md) into ordered tasks with acceptance criteria.

- Progress lives in [STATUS.md](../STATUS.md), not here.
- Working rules (no mocks, stub handling, commits) live in [AGENTS.md](../AGENTS.md).
- Task IDs (`VM-03`, `URT-07`, …) are stable. Use them in commits and in STATUS.md. Never renumber; append.

## Contents

1. [Scope and order](#1-scope-and-order)
2. [Decisions on spec gaps](#2-decisions-on-spec-gaps)
3. [Repository layout, toolchain, platforms](#3-repository-layout-toolchain-platforms)
4. [Phase 0: Foundations](#4-phase-0-foundations)
5. [Phase 1: VM](#5-phase-1-vm)
6. [Phase 2: ASM](#6-phase-2-asm)
7. [Phase 3: URT (POSIX)](#7-phase-3-urt-posix)
8. [Phase 4: CIL transpiler and limited BCL](#8-phase-4-cil-transpiler-and-limited-bcl)
9. [Phase 5: Bindings](#9-phase-5-bindings)
10. [Phase 6: .NET BCL as a library for every host](#10-phase-6-net-bcl-as-a-library-for-every-host)
11. [Test strategy](#11-test-strategy)
12. [Risks](#12-risks)
13. [Phase 7: Garbage collector](#13-phase-7-garbage-collector)
14. [Phase 8: JavaScript](#14-phase-8-javascript)
15. [Phase 9: Native collector (before Phase 8)](#15-phase-9-native-collector-before-phase-8)
16. [Phase 10: Wishes of hosts](#16-phase-10-wishes-of-hosts)

---

## 1. Scope and order

```text
Phase 0        Phase 1     Phase 2     Phase 3        Phase 4                 Phase 5        Phase 6
Foundations -> VM       -> ASM      -> URT (POSIX) -> CIL transpiler       -> Bindings    -> .NET BCL for all hosts
specs, build   libsevm     sevmasm     sevm-urt       sevmciltc + BCL         C++, C#        sevmbcl
```

By owner decision, three more phases come after Phase 5 and before Phase 6: **Phase 7**, a garbage collector for C# and JavaScript as a guest module, then **Phase 9**, a native collector in the VM with support for threads, which has replaced it, then **Phase 8**, the JavaScript compiler `sevmjsc` with the runtime `jsrt`. Phase 9 was planned last and keeps its number, although it comes before Phase 8.

| In this stage | Not in this stage |
| :--- | :--- |
| Portable C99 core library `libsevm` | JIT or AOT to native code |
| Assembler, linker, disassembler; since 2026-12-24 also the .NET BCL as a library (Phase 6) | Tier-2 and Tier-3 platforms |
| `sevm-urt` with POSIX features: IO, file system, processes, time, threading, networking, runtime information; then FFI through libffi | GUI (`OpenRTS.Net.UI`), in any form |
| `sevmciltc` and a limited BCL that maps onto URT syscalls (enough for Hello World and small programs), with P/Invoke | Variadic native functions and structs passed by value through FFI |
| C++ wrapper and C# binding | Java binding; Tier-2 (Android) and Tier-3 (iOS) platforms |

The limited BCL in Phase 4 is guest code inside transpiled programs. Phase 6 extends it, and makes the native part a library for every host.

### Phase gates

A phase starts only when the previous phase's exit criteria pass on **Windows x64 and Linux x64**, the two platforms verified for now (owner decision). All other platforms are recorded as *unverified*, never as passing, and block nothing.

---

## 2. Decisions on spec gaps

Reading the documents together exposed contradictions and missing definitions. Each has a default below so that work is not blocked. The owner has decided D-01, D-03, D-04, D-19, D-20, D-22, D-23, D-24, D-27, D-28 and D-30. The others are **proposed** until the owner accepts or vetoes them; STATUS.md tracks this. Task `F-01` writes them into the spec documents. After that, the specs win over this section.

Entries marked **★** change an on-disk format or a documented API and deserve the owner's attention first.

### Memory model

| ID | Problem in the current docs | Decision |
| :--- | :--- | :--- |
| D-01 ★ | `MemPtr` value `0` means null, but slot `0` is the CPU's stack, so null is also "stack offset 0". `LOAD [null + 24]` would silently read the stack. | **Slot 1 is the CPU's stack. Slot 0 is the null slot:** it never exists, so any access through it traps with `SEVM_ERR_OUT_OF_BOUNDS`, whatever the offset. Stack offsets start at 0. |
| D-02 | Slot 1 is called "stack memory", but the ISA has no stack pointer. | Slot 1 is flat, per-CPU scratch memory that the guest addresses explicitly. Call frames and registers live in VM-internal memory, not in slot 1. No new opcode. |
| D-03 ★ | "Later modules get last id − 1" gives one id per module, but relocations use a separate `DataSlotID` while function pointers need a code slot. | Each module takes **two** descending ids: code, then data. Module *k* (from 0): code `0xFFFFFFFF − 2k`, data `0xFFFFFFFE − 2k`. The first module's code therefore stays at `0xFFFFFFFF`. Heap and mapped slots ascend from 2. Allocation fails if the ranges meet. |
| D-04 ★ | `SYM_FLAG_READONLY` must be enforced, but a symbol has no size, so the protected range is unknown. | Append `Size` (`uint64`) to the symbol table entry: 24 → **32 bytes**. At load, the read-only globals of a module become a sorted range list checked on every write to its data slot. `Size = 0` with `READONLY` is an invalid binary. |
| D-05 | `ALLOC` takes a `uint64` size, but offsets are 32-bit and `SEVM_AllocMem` takes `uint32_t`. Failure behaviour is undefined. | Sizes above `UINT32_MAX`, or failed host allocations, return null `0` (like `malloc`). Size 0 gives a valid empty slot. New memory is zero-filled. |
| D-06 | `REALLOC`: does the slot id change? | The slot id is kept, so existing pointers stay valid. Added bytes are zero. Null input behaves as `ALLOC`. A non-zero offset, or a static or mapped slot, traps. On failure the result is null and the old block is untouched. |
| D-07 | `MEMCPY` with overlapping ranges is undefined. | `memmove` semantics. Both ranges are checked completely before any byte is written. Length 0 never traps. |
| D-08 | `memptr − int` and `memptr − memptr` share one encoding and cannot be told apart. | `sub memptr` always means `memptr − int`. A pointer difference is written `sub int64`: for equal slots the high halves cancel and the result is the exact signed offset difference. |
| D-29 | Relocations describe the stored pointer as `(SlotID, Offset)`, which reads as slot first. The CIL document defines `MemPtr` as `(slot << 32) \| offset`. | A `MemPtr` in memory is a little-endian `uint64` of `(slot << 32) \| offset`: **offset in bytes 0–3, slot in bytes 4–7**. `(SlotID, Offset)` is notation only. |

### Instructions

| ID | Problem | Decision |
| :--- | :--- | :--- |
| D-09 | `RET` says it copies `val_reg`; the calling convention says it copies `r0`. | The VM copies `val_reg`. Compilers conventionally use `r0`. A void function returns with `val_reg = 0`, and the caller treats its `ret_reg` as clobbered. |
| D-10 | The register contents above a narrow value are undefined. | **Canonical form:** signed types sign-extended, unsigned types zero-extended, `single` in the low 32 bits with the rest zero. Instructions read only the low `size(dtype)` bytes and always write canonical results. `SET` zero-fills bytes beyond `length`, and `length > 8` traps. The assembler always emits canonical 8-byte payloads. |
| D-11 | Integer corner cases are undefined. | Wrap-around arithmetic. `MIN / −1 = MIN`, `MIN % −1 = 0`. Division or modulo by zero traps. Shift counts are masked to the type width. Integer `pow` uses wrap-around; a negative exponent gives 0, except for bases 1 and −1. |
| D-12 | Float corner cases are undefined. | `round` is half-to-even. Float → integer truncates and saturates; NaN → 0. Any comparison with NaN is false except `neq`. `min`/`max` propagate NaN. `sin`, `pow` and other libm functions are not required to be bit-identical across platforms. |
| D-13 | Illegal op/dtype pairs (for example `and double`, `atan2 int32`, dtype `void`) and non-zero padding. | Illegal pairs trap. Non-zero padding is ignored at run time and reported by `sevmasm inspect`. |
| D-14 | PC validity is not specified. | PC must be 8-byte aligned and inside the code section, checked on every fetch. Falling off the end traps. |
| D-15 | No instruction can raise a trap, but compilers need one (bounds checks, unreachable code). | Syscall `0x0001:0x0002` `panic(ptr, len)`. No new opcode. |

### Binary format and linking

| ID | Problem | Decision |
| :--- | :--- | :--- |
| D-16 | The format is called `SEF`, files are called `.sevm`. The object format is undefined. | Executables and libraries: `.sevm`. Objects: `.sevo`, the same SEF layout where an external symbol has `IMPORT` set and `ModuleIndex = 0xFFFFFFFF` ("not bound to a library yet"). The linker binds them. The VM loader rejects any that remain with `SEVM_ERR_UNRESOLVED_SYMBOL`. |
| D-17 | The field table lists `WEAK` and `CONST`; the enumeration has `ENTRY` and `READONLY` instead. | The enumeration is authoritative. `CONST` is `READONLY`. `WEAK` is not in format version 1. |
| D-18 | Signature contents and the verifier are undefined, and the core may not depend on a crypto or OS library. | Signature data is a detached CMS `SignedData` (SHA-256) over all bytes before the signature section's length field. The core calls a host-supplied verifier. A signed module with no verifier installed fails with `SEVM_ERR_INVALID_SIGNATURE` unless the host explicitly allows unverified signatures. |

### Host API

| ID | Problem | Decision |
| :--- | :--- | :--- |
| D-19 ★ | `SEVM_Call` destroys the CPU when done, so the return value, and anything it points to on the stack, is lost. There is no way to pass arguments (only `GetRegValue` exists). | `SEVM_Call` **never destroys the CPU**. The caller reads the results, then calls `SEVM_DestroyVM_CPU`. Every CPU has a *host frame*: `SEVM_SetRegValue_<T>` (new) sets arguments in its `r0`–`r15`, and on return the result is in its `r0`, read with `SEVM_GetRegValue_<T>(cpu, 0)`. Slot 1 stays readable until the CPU is destroyed or reused. The documented signature does not change. |
| D-20 ★ | Handle ownership, return types, `SEVM_LoadModule`, `SEVM_SetSyscall`, `SYM_NATIVE` registration, and the yield path are unspecified. | See the API table in [section 5.1](#51-public-api). All handles are opaque and returned through `T**`. `SEVM_CallCorroutine` is spelled `SEVM_CallCoroutine`. |
| D-21 | Syscall handlers that return an error status trap, so ordinary failures such as `ENOENT` would kill the program. | Ordinary failures are **values**: URT syscalls return `int64`, negative meaning `−errno` in a fixed portable numbering. A non-`OK` handler status is only for contract violations (bad pointer, unknown function). |

### Tools

| ID | Problem | Decision |
| :--- | :--- | :--- |
| D-22 | DESIGN.md names libffi or dyncall for FFI, and this stage focuses on POSIX features. | **FFI is part of this stage and uses libffi** (tasks URT-13 to URT-15 and CIL-14). It comes after the POSIX work and stays off unless `--allow-ffi` is given. Only `sevm-urt` links libffi, never the core. |
| D-23 | `sevm-pc-rt` vs. `SEVM-URT`; `sevmciltcore` vs. `SevmCore`. | The runtime is `sevm-urt`. `sevmciltcore` and `SevmCore` are separate assemblies: `sevmciltcore` belongs to the transpiler (attributes, intrinsics), `SevmCore` has the basic `System.*` types. D-31 adds a third one. See [section 8.4](#84-sevmciltcore-sevmcore-and-sevmnetstandard). |
| D-24 | The assembler's implementation language is not stated. | C# (`net10.0`), sharing one `Sevm.Format` library with the transpiler, so there is exactly one SEF writer and one disassembler on the tools side. |
| D-25 | ASSEMBLY.md has no way to declare function symbols, imports, exports or an entry, and does not define `%` or string termination. | See the grammar in [section 6.1](#61-language). It is additive: the existing example must assemble unchanged. |
| D-26 | CILTranspiler §7.1 keeps incoming arguments in `r0`–`r15`, but marshalling **any** call overwrites those registers, so `ldarg` after a call would read garbage. | The method prologue copies incoming arguments (and the overflow pointer) to registers from `r16` up. Locals follow, then the evaluation stack. |
| D-27 | CILTranspiler does not cover static constructors, object lifetime, struct passing, generics, delegates, boxing, or `checked` arithmetic. | See [section 8.3](#83-semantics-the-spec-leaves-open). |
| D-28 | Strings are UTF-8 with a byte length, but C# `char` is UTF-16. | Keep the documented UTF-8 layout. In the limited BCL, `Length` and the indexer work on **bytes**, so they match .NET only for ASCII. Documented as a deviation. Confirmed in D-53. |
| D-30 ★ | FFI marshalling has four gaps. (a) "Add 4 for length-prefixed strings" cannot work in the runtime: dtype `0x0B` does not say whether a pointer is a string or a raw buffer. (b) The parameter dtype array has no length. (c) Returned native pointers are to be wrapped with `SEVM_MemMap`, but their size is unknown. (d) Closures can never be freed. | (a) The runtime passes a `MemPtr` exactly as given; the **transpiler** adds 4 for `string` and `T[]` arguments. (b) The dtype array ends with `0x00`. Library and symbol names are NUL-terminated. (c) Native pointers are returned as `uint64`. The guest maps them explicitly with a known length through the new `ffi_map`; return dtype `0x0B` is rejected at bind time. (d) Add `ffi_free_closure`. |
| D-31 | `SevmCore` contained `Console`, `File`, `Environment` and the FFI binding, which only work in `sevm-urt`. | Decided by the owner: `SevmCore` has only what works in every host that embeds the VM: primitives, `String`, types and `Math`. Everything that needs `sevm-urt` is in a third assembly, **`Sevm.Net.Standard`**. It is part of Phase 4 and not the .NET Standard BCL of Phase 6. That includes the raw syscall declarations, `Posix`, which were in `sevmciltcore`. The only syscall of `SevmCore` is `core.panic`, which a host may leave out. See [section 8.4](#84-sevmciltcore-sevmcore-and-sevmnetstandard). |
| D-32 | D-27 excludes a garbage collector in this stage, but JavaScript cannot work without one. | Decided by the owner: a guest module `sevmgc` with a **shadow stack**, used by JavaScript and C#. It replaces the row *Object lifetime* of D-27 for programs that turn it on. The VM does not change. Changed by D-38 and D-41. |
| D-33 | How the collector finds references is open: C# strings and arrays have no header, and a host may use several CPUs in turn. | A side table by memory id holds the layout of each block, so object layouts stay as they are. The shadow stack is a block of its own, and slot 1 has its address at offset 0. Collection for C# is **off by default**. One thread at a time. |
| D-34 | The language level of the JavaScript compiler is open. | Decided by the owner: a compiler with a **limited** `jsrt`. Proposed: real dynamic semantics, compiled ahead of time, ES modules in strict mode only, no `eval`. The library list is in [JSCompiler.md](Tools/JSCompiler.md#language). |
| D-35 | JavaScript modules could become one file or several. | Decided by the owner: **both**. Relative imports are bundled; plain names are separate `.sevm` modules, named with `-r` when compiling. |
| D-36 | `jsrt` could be written in C#, assembly or JavaScript. | C#, translated with the collector turned on. Phase 7 therefore includes the support in `sevmciltc`, and `jsrt` tests it thoroughly. |
| D-37 | `sevmjsc` needs a parser for JavaScript. A dependency needs the owner's approval. | **Decided by the owner:** the NuGet package Acornima (BSD-3-Clause), used only by `sevmjsc`. Nothing of it is in compiled programs. |
| D-38 ★ | The collector of Phase 7 is guest code, so marking and allocating take the time of the interpreter. | Decided by the owner: an optional **native collector** in the VM core, which programs reach through syscalls. It replaces "The VM does not change" of D-32 and, where it is present, the side table of D-33. `sevmgc.sevm` stays: it forwards to the VM if the host turned the native collector on, and otherwise collects by itself. The last sentence is replaced by D-41. |
| D-39 | Protecting references on the shadow stack costs time in every call, and other threads cannot do it at any moment. | The native collector also reads the registers of all CPUs. A register counts as a reference if its value looks like one, which is safe because objects never move. Proposed: compilers can produce *portable* code, as in Phase 7, or *native* code without stores for registers. Native code needs a host with the native collector. Since D-41, there is only native code. |
| D-40 ★ | D-33 allows only one thread with the collector. A lock in `gc_alloc` is not enough: other threads would go on changing references during a collection. | All CPUs **stop** at their next safepoint while one collects. No global lock, because it would leave only one core for guest code. Only programs in native code can use threads. |
| D-41 ★ | With the native collector, `sevmgc.sevm` is slower in everything and allows no threads. Its only use is a host without the collector. Keeping it means two collectors and two kinds of code to maintain and test. | Decided by the owner, before anyone used it: **remove `sevmgc.sevm`** and portable code. The collector is a part of the VM, and programs that need it do not run on hosts without it. Registers are always roots. Hosts get functions for handles, collections and shadow stacks, which they reached through the module before. |
| D-42 ★ | SEVM-URT.md describes the .NET library as a feature of `sevm-urt`, so other hosts could not run .NET programs with files. | Decided by the owner: a **portable extension library** with bindings, which `sevm-urt` uses too. It offers the existing syscalls under their numbers instead of a new interface, so all compiled programs and the libraries for C# and JavaScript work in every host without changes. |
| D-43 ★ | Hosts need other paths, and other storage such as compressed files or memory. | Decided by the owner: IO can be replaced completely. The host mounts file systems, which are tables of functions; the library passes them clean absolute paths. An embedded program gets nothing from the process by default: no files, variables or streams. |
| D-44 | `object`, interfaces and casts need to know the type of a value, but strings and arrays have no vtable, because hosts read their layout. | The transpiler writes the type information in front of the vtables, and `SevmCore` has the functions for tests and casts, as the owner proposed. The VM and `sevmbcl` do not change. Strings and arrays keep their layout and get a box when they become an `object` or an interface. Array types are therefore only as exact as the code that converts them. |
| D-45 ★ | Exceptions need a way from `throw` to the handler. Checks after every call make small calls about 25–40% slower, and cannot catch null references. | Accepted by the owner: one opcode, `EXC`, with the operations `HANDLER` and `THROW`, with which the VM drops call frames. They share an opcode at the wish of the owner, to keep the others free. Calls stay as fast as they are. [Exceptions.md](Tools/Exceptions.md) |
| D-46 | Null references and division by zero are traps, which end the program. | Accepted by the owner: with a handler, the VM delivers these two to it. All other traps, and those of the host, cannot be caught |
| D-47 | A stack trace must survive the search for a handler, but `SevmCore` may use no syscall except `core.panic`. | Accepted by the owner: two optional syscalls of the VM itself, `trace` and `symbol` |
| D-48 | `lock` needs threads and atomic operations, which not every host has. | Accepted by the owner: `Monitor` is in `Sevm.Net.Standard`. Without the syscalls, `lock` ends the program, or does nothing if the option `--lock-without-threads ignore` of `sevmciltc` says so. The option is a wish of the owner |
| D-49 ★ | Hosts without threads of the system, such as small ones, could not run programs with threads. | Decided by the owner: the VM can **emulate threads** by running its CPUs in turns on the thread of the host. It offers the thread and atomic syscalls of `sevm-urt` under their numbers, so programs need no change. Off by default, and can be left out of the build. [DESIGN.md](DESIGN.md#emulated-threads) |
| D-50 | Generics: .NET shares the code of `List<string>` and `List<Cat>` and looks types up at run time. | One copy for each set of arguments, also for classes. It needs no type information at run time, and strings and arrays, which are not objects here, need code of their own anyway. Programs grow with the number of instances, but only by the methods that they call. Virtual methods with type parameters of their own are left out, because every subclass would need a slot for every argument. |
| D-51 | Tasks: .NET needs threads, and SEVM also runs in hosts without them. One lock for each object would be faster with many threads. | One mutex and one condition variable for all tasks, events and semaphores. The operations are short, and allocations wait for one lock anyway. In a host without threads, a wait runs the work of the thread pool, so programs with `async` work everywhere. A wait that can never end throws an exception there. |
| D-52 | `Regex`: .NET counts and matches UTF-16 units, strings here are UTF-8 (D-28). | It matches whole characters and gives positions in bytes, which fit `Substring` and `IndexOf`. A matcher with a stack of its own runs the pattern, so a long text cannot exhaust the calls of the VM. It is in `Sevm.Net.Standard`, because time limits need a clock. The tables of Unicode are in `SevmCore`, made from those of .NET by `scripts/unicode-table.cs`. |
| D-53 | Strings with UTF-16 would match .NET in `Length` and `s[i]`. BCL-18 asks again. | They stay UTF-8. Hosts read them without a copy, the syscalls take them, files and HTTP contain them, and ASCII text takes half the memory. UTF-16 would need a conversion at every call of the host, and break every existing module and host. What was missing without UTF-16 now exists: `Rune`, `Encoding`, and methods that know all of Unicode. |
| D-54 | `HttpClient` needs TLS for `https`, and the runtime has none. A TLS library would be a new dependency, and one of our own a security risk. | BCL-17 has HTTP/1.1 without TLS. `https` fails with `SecureConnectionError`, unless the program sets `Sevm.Net.Standard.Tls.Connect` to a function that turns a connection into an encrypted stream. A later task can add syscalls for the TLS of the system: Schannel, OpenSSL, Network.framework. The owner decides whether and when. |
| D-55 | The owner wants `https` in `HttpClient` (D-54). | BCL-20: syscalls `tls` for the client side of TLS 1.2 and 1.3, with Schannel on Windows and OpenSSL elsewhere, which the owner approved as a dependency. It is loaded when a program first needs it, so it is not needed to build or to run other programs. A session works on buffers and not on sockets: it does not wait, works over any stream, and suits hosts with emulated threads. That is also why macOS uses an installed OpenSSL and not Network.framework, which wants to own the connection. Without OpenSSL, `open` gives `ENOSYS`. The guest library checks the certificate through the system; nothing checks for revocation. `Tls.Connect` stays for programs with a TLS of their own |
| D-56 ★ | A guest cannot catch an error of a host function, because limits of the host rely on `SEVM_Trap`. | Wish of the owner: `SEVM_Throw` next to it. The VM gives the handler the number 3, as for the traps of D-46, and keeps the texts, because only the guest can make its own objects. In C#, it is always a `HostException`: a type with the name that the host gives may not exist in the program, or be left out of it. |
| D-57 ★ | Hosts had to read the type of an exception from the text of the panic, which can change. | Wish of the owner: type and message separately. The guest reports them with a syscall of the VM before `panic`, so hosts without `panic` get them too. The status stays `SEVM_ERR_TRAP`, also without memory: the exception can come from a `throw` of the program, and the type tells the rest. |
| D-58 ★ | Stack traces have only offsets. Lines need a new part of the binary format, or a second file. | Wish of the owner: optional, and the same module on every machine. The table is a global with the name `$lines`, so the format, old modules and signatures do not change, and there is no second file to lose. Paths are relative to a directory; those outside of it keep only their name. |
| D-59 ★ | There is no reflection, but logs need the name of a type. | Wish of the owner: `GetType()` with names and comparison. The names exist anyway, for `ToString` and casts. |
| D-60 ★ | A collection stops the program for its whole length. In steps, the program can hide a reference in a place that was already read. HOST-05 expected code for that at every store in `sevmciltc` and `sevmjsc`. | Wish of the owner: a budget of time or work for each call. The VM does it instead, because all writes to guest memory go through it: modules do not change, and a guest cannot forget it. It keeps what was in use at the beginning, so nothing has to be read again at the end, and the length of every step is known. Steps are off by default. The core counts work, because it has no clock; the bindings also take a time. |

---

## 3. Repository layout, toolchain, platforms

```text
CMakeLists.txt, CMakePresets.json      C build entry point                              (F-02)
Sevm.slnx, Directory.Build.props       C# build entry point                             (F-03)
src/SEVM/include/sevm.h                the only public header of the core
src/SEVM/source/                       core implementation and internal headers
src/tools/Sevm.Format/                 C#: SEF model, reader, writer, instruction codec, disassembler
src/tools/asm/                         C#: `sevmasm` (asm, link, disasm, inspect)
src/tools/sevm-urt/                    C: the runtime; OS code only in pal/{posix,win32}
src/tools/sevmciltc/                   C#: the CIL transpiler
src/tools/sevmciltcore/                C#: transpiler SDK: attributes, intrinsics; for every host
src/tools/SevmCore/                    C#: basic `System.*` types, for every host
src/tools/Sevm.Net.Standard/           C#: the part of the limited BCL that needs sevm-urt
src/bindings/cpp/, src/bindings/csharp/
tests/{vm,asm,urt,cil,bindings}/       one directory per component
tests/vectors/                         hand-checked golden binaries shared by the C and C# tests
scripts/                               repository checks, run with `cmake -P`
```

`.gitignore` already excludes `bin/`, `obj/`, `build/`, `out/` and `temp/`. Never use those names for source directories.

### Toolchain rules

- **Core:** C99 (`CMAKE_C_EXTENSIONS OFF`), only the C standard library and libm. No OS headers. Warnings are errors: `-Wall -Wextra -Wpedantic -Wconversion` or `/W4`.
- **x86 (32-bit):** build with SSE2 (`-msse2 -mfpmath=sse`). x87 excess precision would break D-12.
- **C# tools:** `net10.0` (LTS). **SevmCore, sevmciltcore and Sevm.Net.Standard:** `netstandard2.0` without the standard library, as today.

### Platforms and how each is verified

| Platform | Verification |
| :--- | :--- |
| **Windows x64** | Verified. Visual Studio 2026 (MSVC 14.52) with CMake |
| Linux x64 | Local: WSL Debian 13, GCC and Clang |
| Linux arm64, macOS arm64 | Basic tests on machines of the owner, from time to time. They block no task or phase |
| Windows x86, arm64; Linux x86, arm32; macOS x64 | **Not verified for now.** They remain Tier-1 targets: code must stay portable to them (pointer size, alignment, OS differences), but they block no task or phase |

---

## 4. Phase 0: Foundations

| ID | Task | Done when |
| :--- | :--- | :--- |
| F-01 | Write the accepted decisions from section 2 into the spec documents. Fix: the `RET` conflict, flag list, the API list, `SEVM_CallCorroutine` spelling, CIL register map. Add `docs/Tools/URT-SYSCALLS.md` from section 7.2. | No spec contradicts another; each decision links to the spec section that now holds it |
| F-02 | Root CMake project with presets `msvc-x64`, `gcc`, `clang`, `asan-ubsan`, `tsan`, `fuzz`. Builds `libsevm` static and shared. Symbol visibility through one `SEVM_API` macro. CTest enabled. | Configure, build and `ctest` succeed on Windows x64 and Linux x64 with one real test: `SEVM_GetVersion()` |
| F-03 | C# solution, `Directory.Build.props`, test project setup. Set `RuntimeMetadataVersion` in `SevmCore.csproj` to remove warning CS8021. | `dotnet build` and `dotnet test` succeed at the root |
| F-04 | `scripts/check-stubs.cmake`: collect every `STUB(S-nnn)` marker in `src/`, compare with the stub registry in STATUS.md, fail on differences in either direction. Add the missing markers for the existing stubs S-001 to S-003. | Runs as a CTest test and demonstrably fails for an unregistered stub and for a stale registry row |
| F-05 | **Withdrawn by the owner.** No GitHub Actions workflow. Verification runs locally | – |
| F-06 | `tests/support/`: a minimal C test harness (assertions, non-zero exit on failure). No third-party framework. | Used by the F-02 test |

**Exit criteria:** a clean checkout builds and tests on Windows x64 and Linux x64 using only the documented commands.

---

## 5. Phase 1: VM

### 5.1 Public API

`<T>` expands as defined in DESIGN.md. Every function returns `SEVM_Status` unless stated. **New** marks additions to DESIGN.md.

| Function | Contract |
| :--- | :--- |
| `SEVM_CreateVM(SEVM** out)` | Uses `malloc`/`free` and no locks, so it is limited to one CPU running at a time |
| `SEVM_CreateVMEx(const SEVM_Config*, SEVM** out)` **New** | `SEVM_Config`: struct size, allocator hooks, mutex hooks, stack size, maximum call depth, `user` pointer, memory limit |
| `SEVM_DestroyVM(SEVM*)` | Destroys remaining CPUs, frees slots, runs `free_mem_handler`s |
| `SEVM_LoadModule(vm, const void* bytes, size_t len, SEVMModule** out)` | Copies what it needs; `bytes` can be freed afterwards |
| `SEVM_SetModuleResolverFunc(vm, fn, user)` | `fn(user, name, &bytes, &len, &release)` supplies dependencies by module name |
| `SEVM_SetSignatureVerifier(vm, fn, user, allow_unverified)` **New** | D-18 |
| `SEVM_SetSyscall(vm, ns, fn, handler, user)` | Rejects `ns = 0`. Must be called before any CPU runs |
| `SEVM_RegisterNative(vm, lib, name, handler, user)` **New** | Resolves `SYM_NATIVE` symbols. Same handler type as syscalls |
| `SEVM_CreateVM_CPU(vm, SEVMCpu** out)` | CPU without a stack |
| `SEVM_DestroyVM_CPU(cpu)` | Releases the CPU, its frames and its stack. **Always the caller's responsibility**, also after `SEVM_Call` |
| `SEVM_PrepareCall(vm, SEVMCpu** out)` | CPU plus default stack |
| `SEVM_SetRegValue_<T>(cpu, id, value)` **New** | Used to pass arguments before a call |
| `SEVM_Call(cpu, name)` | Runs to completion. Never destroys the CPU, neither on success nor on error. `SEVM_OK` on a clean finish; result in `r0` of the host frame (D-19). The CPU can be reused for another call. A yield traps, because only coroutines can resume |
| `SEVM_CallPtr(cpu, memptr)` **New** | The same for a function pointer (thread entry points) |
| `SEVM_CallNested(cpu, memptr, args, argc, ret)` **New** | Calls back into the guest from inside a handler, on the same CPU and stack |
| `SEVM_CallCoroutine(cpu, name)` | Sets up the frame and runs until yield or finish. The CPU is kept |
| `SEVM_Step(cpu)`, `SEVM_Run(cpu, uint64_t budget)` (**New**) | `SEVM_OK`: can continue. `SEVM_HALTED`: finished. `SEVM_YIELDED`: a handler yielded |
| `SEVM_GetExitCode(cpu)` **New** | `r0` at `HALT`, or the value of the top-level `RET` |
| `SEVM_RequestStop(vm, int64_t code)` **New** | Every CPU halts at its next safepoint |
| `SEVM_SetPanicHandler(vm, handler, user)` | Called once with CPU, status and message before a trap is returned. Cannot resume |
| `SEVM_GetLastError(vm)`, `SEVM_GetLastErrorCPU(cpu)` | Return `const char*`, never `NULL` |
| `SEVM_GetStackTrace(cpu, buf, cap)` **New** | Function names where symbols exist, otherwise module and offset |
| `SEVM_AllocMem`, `SEVM_ReAllocMem`, `SEVM_FreeMem`, `SEVM_GetMemSize`, `SEVM_MemMap`, `SEVM_GetMemSlotCount`, `SEVM_GetMemNextSlotID` | As in DESIGN.md, with D-05 and D-06 |
| `SEVM_GetMemValuePtr(cpu, ptr)` | Read-only raw pointer, or `NULL`. The caller checks length with `SEVM_GetMemSize` |
| `SEVM_GetMemValuePtrMut(cpu, ptr, uint32_t len)` **New** | Writable raw pointer after bounds and read-only checks |
| `SEVM_GetMemValuePtrWrite(cpu, ptr, uint32_t len, uint8_t* rec_ptr)` | Copies guest memory to `rec_ptr`. Length widened from `uint16` |
| `SEVM_WriteMemValuePtr`, `SEVM_GetMemValue_<T>` | Checked copies |
| `SEVM_GetRegValuePtr`, `SEVM_GetRegValue_<T>` | Current frame. Before and after a call this is the host frame; after a trap it is the frame that trapped |
| `SEVM_PinMem(cpu, ptr, len, writable, &host, &pin)`, `SEVM_UnpinMem(cpu, pin)` **New** | Checks the range and keeps its host address valid during a blocking operation |
| `SEVM_BeginCall`, `SEVM_FindSymbol`, `SEVM_GetEntryPoint`, `SEVM_PrepareCallEx`, `SEVM_SetUserData`, `SEVM_GetUserData`, `SEVM_StatusName`, `SEVM_GetAbiVersion` **New** | See `sevm.h` |
| `SEVM_EnterBlocking(cpu)`, `SEVM_ExitBlocking(cpu)` **New** | Tell the VM that this CPU will not touch guest memory except pinned blocks |

```c
typedef SEVM_Status (*SEVM_HostFunc)(SEVMCpu* cpu, uint16_t ns, uint16_t fn,
                                     const uint64_t* args, uint8_t argc,
                                     uint64_t* ret, void* user);
```

New status codes, appended so existing values do not move: `8 SEVM_YIELDED`, `9 SEVM_ERR_OUT_OF_MEMORY`, `10 SEVM_ERR_INVALID_ARGUMENT`.

Function lookup by name: `"module!symbol"` searches one module; a bare name searches exported functions in load order, then the entry module's local functions.

### 5.2 Internal design

**Instruction fetch.** Code is copied to an 8-byte-aligned buffer at load, because the 1-byte `IsCodeSigned` field leaves the file content unaligned. Immediates are read with byte-wise little-endian helpers that compilers reduce to plain loads. Dispatch is one `switch`; computed goto is considered only after benchmarks exist.

**Arithmetic.** Integer operations run on unsigned 64-bit values and are then canonicalised, which avoids signed overflow and integer-promotion undefined behaviour. Op and dtype handlers are generated by macros; tests iterate the full op × dtype matrix.

**Frames.** A frame holds 256 registers (2 KiB), module, return PC, and `ret_reg`. Frames live in a chunked list that grows on demand and never moves, so `SEVM_GetRegValuePtr` stays valid while the frame exists. Exceeding the maximum depth (default 4096) traps as stack overflow.

**Memory table.** A two-level table: a directory of fixed-size chunks that never move. Each entry is a pointer to an immutable descriptor `{base, size, kind, free handler}`. `ALLOC`, `REALLOC` and `FREE` publish or remove a whole descriptor, so a reader can never see a base from one state and a size from another. Freed slot ids are reused first-in-first-out to make stale pointers fail early.

**Thread safety.** Non-stack slots are shared between CPUs (DESIGN.md), and the URT runs CPUs on OS threads, so:

- Table changes take the host-supplied mutex. Reads take no lock.
- `sevm_atomic.h` wraps compiler builtins (`__atomic_*`, MSVC interlocked intrinsics). These are compiler features, not OS features. Unknown compilers get `SEVM_NO_THREADS`, where creating a VM with mutex hooks fails.
- `FREE` and `REALLOC` do not release host memory while another CPU may be using it. Retired blocks are tagged with an epoch and released once every running CPU has passed a safepoint (calls, returns, backward jumps, every 1024 instructions) or is in a blocking section. Pinned blocks wait for their unpin. With a single CPU, release is immediate.
- Guest data races produce unspecified *guest* values. They must never corrupt the host.

### 5.3 Tasks

| ID | Task | Main files | Done when |
| :--- | :--- | :--- | :--- |
| VM-01 | Public header: types, status codes, opcodes, dtypes, SEF constants, function declarations | `include/sevm.h` | Compiles as C99 and as C++11 without warnings on MSVC, GCC, Clang |
| VM-02 | VM, config, hooks, error text, panic handler | `vm.c`, `error.c` | Create/destroy cycles are leak-free under ASan; an allocator hook that fails the *n*-th request never crashes the VM, for every *n* |
| VM-03 | Memory table, stack slot, alloc/realloc/free/map, checked access | `memory.c` | Tests cover D-01 and D-03 to D-07, mapped slot handler called exactly once, out-of-bounds at each edge, id reuse |
| VM-04 | Test support: bytecode builder and SEF builder in C; first golden vectors, with bytes derived by hand from INSTRUCTIONS.md | `tests/support/`, `tests/vectors/` | Builder output equals the vectors byte for byte |
| VM-05 | Loader: header, sections, symbols, relocations. All counts and lengths checked for overflow and against the file size before allocation | `loader.c` | Every truncation of a valid file fails cleanly; every field corruption gives the expected status |
| VM-06 | Interpreter core: fetch, frames, `NOP`, `HALT`, `SET`, `MOV`, `JMP`, `JMP_IF`, `RET`, `Step`, `Run` | `interp.c`, `frame.c` | A loop computes a sum; misaligned and out-of-range PCs trap |
| VM-07 | `MATH2`, `MATH1`, `CVT`, `CMP` | `ops_math.c` | Full op × dtype matrix including illegal pairs; all D-08, D-11, D-12 edge cases; UBSan clean |
| VM-08 | `LOAD_SYM`, `LOAD`, `STORE`, `ALLOC`, `FREE`, `REALLOC`, `MEMCPY` | `ops_mem.c` | All dtypes, negative `offset16`, unaligned access, read-only range edges, `FREE` of static slots traps |
| VM-09 | `CALL_SYM`, `CALL_PTR`, `SYSCALL`, natives, nested calls, 16+ argument convention | `ops_call.c` | Recursion; 17- and 40-argument calls; stack overflow traps; `CALL_PTR` to data, or to a misaligned offset, traps; nested guest → host → guest calls work |
| VM-10 | Multiple modules: resolver, imports of functions and globals, cycles, missing dependencies | `loader.c`, `symbols.c` | A diamond and a cyclic dependency load once each; a failed load leaves the VM as it was |
| VM-11 | `SEVM_Call` family, host frame, coroutines, stack trace, stop request | `api.c` | Register result and data in slot 1 are readable after `SEVM_Call`; one CPU runs several calls in a row, also after a trap; two interleaved coroutines |
| VM-12 | Signature section parsing and verifier callback | `loader.c` | Covered range is exactly D-18; behaviour with and without verifier |
| VM-13 | Concurrency: atomics layer, safepoints, retirement, pins, blocking sections | `sevm_atomic.h`, `memory.c` | Stress test with 8 OS threads allocating, reallocating, freeing and reading shared slots; clean under TSan (guest races excluded through atomics in the access path or a documented annotation) and ASan |
| VM-14 | Fuzzing of the loader and interpreter, with a budget limit | `tests/vm/fuzz/` | A run of a few minutes with libFuzzer, ASan and UBSan finds nothing; corpus committed |
| VM-15 | Benchmarks: integer loop, calls, memory access, allocation | `tests/vm/bench/` | Baseline recorded in STATUS.md. No target yet |
| VM-16 | `SYSCALLT`, `SYSCALLR` and `SYSCALLRT`: test whether a syscall exists, and take the IDs from registers. In the format library, the assembler and the disassembler too | `interp.c`, `Sevm.Format`, `asm` | Golden vector and encodings agree in C and C#; IDs above `0xFFFF` are unknown syscalls; a guest finds, calls and misses real host functions |

Order: VM-01 to VM-09 in sequence. VM-10 to VM-13 can then be done in any order, with VM-14 and VM-15 last.

Implementing only part of an opcode group is fine as long as the rest is a registered stub that traps. VM-06 introduces stubs for the opcodes of VM-07 to VM-09; each of those tasks must remove its own.

**Exit criteria:** every opcode and API function is implemented; no stub remains under `src/SEVM`; no OS header is included there; the suite passes on Windows x64 (MSVC) and Linux x64 (GCC, Clang, sanitizers).

---

## 6. Phase 2: ASM

One executable, `sevmasm`:

```text
sevmasm asm <in.sevmasm> -o <out.sevo>
sevmasm link <in.sevo>... -o <out.sevm> [--name --author --version --license --url --entry --strip-locals]
sevmasm build <in.sevmasm>... -o <out.sevm>      asm + link
sevmasm disasm <file> [-o <out.sevmasm>]
sevmasm inspect <file> [--verify]                headers, symbols, relocations, warnings, signature
```

### 6.1 Language

The sketch this phase started from. [ASSEMBLY.md](ASSEMBLY.md) is authoritative.

Operands follow the byte order of INSTRUCTIONS.md, as the existing example does. `float` is an alias of `single`. Registers are `$0`–`$255`. Integers are decimal or `0x` hex. `;` starts a comment.

```asm
symbols:                                  ; new section, optional
library  io "std.io"                      ; SYM_LIBRARY
import   func   io .puts                  ; import [func|global] <library> <name>
extern   func   .helper                   ; defined in another .sevo, bound by the linker
native   func   "host" .now               ; SYM_NATIVE
entry    .main                            ; SYM_FLAG_ENTRY
export   .main                            ; SYM_FLAG_EXPORT
func     .util                            ; local function symbol
readonly msg

data:
msg      "Hello\n"                        ; UTF-8 bytes + a NUL that is not counted by %
raw      x"FF 90 EF 00"
file     $"./file"                        ; file content, path relative to this source file
msg_len  %msg                             ; uint64 global holding the byte length of msg
table    @.main @msg+2                    ; 8-byte pointers, emitted with relocations
buf      zero 256

code:
.main:
set.uint64 $1 %msg                        ; %name is also allowed as an immediate
call 2 $0 .puts
ret $0
```

| Mnemonic | Instruction |
| :--- | :--- |
| `nop`, `halt` | `0x00`, `0x0F` |
| `math2 <op> <dtype> $l $r $v` | `0x01` |
| `math1 <op> <dtype> $src $tgt` | `0x02` |
| `cvt <src_dtype> <dst_dtype> $src [$dst]` | `0x03`; one register converts in place |
| `mov $src $dst` | `0x10` |
| `set.<dtype> $dst <imm>` | `0x11` |
| `sym $dst <name>` | `0x12` |
| `load <dtype> $ptr $dst [offset]` | `0x13` |
| `store <dtype> $ptr $src [offset]` | `0x14` |
| `alloc $size $dst`, `free $ptr` | `0x15`, `0x16` |
| `memcpy $src $dst $len` | `0x17` |
| `realloc $src $size $dst` | `0x18` |
| `cmp <op> <dtype> $l $r $dst` | `0x20` |
| `jmp .label`, `jnz $c .label`, `jz $c .label` | `0x21`, `0x22` |
| `call <argc> $ret <name>`, `callptr <argc> $ret $fn` | `0x23`, `0x24` |
| `ret $val` | `0x25` |
| `syscall <argc> $ret <ns> <fn>` | `0x26` |
| `syscallt $dst <ns> <fn>` | `0x27`; 1 if the syscall exists, otherwise 0 |
| `syscallr <argc> $ret $ns $fn` | `0x28` |
| `syscallrt $dst $ns $fn` | `0x29` |

Rules: labels are local jump targets unless the `symbols:` section (or use as a `call`/`sym`/`@` operand) makes them functions. Without any `entry`, `.main` is the entry point. This keeps the ASSEMBLY.md example valid. Every data name becomes a local `SYM_GLOBAL` with its size.

### 6.2 Tasks

| ID | Task | Done when |
| :--- | :--- | :--- |
| ASM-01 | `Sevm.Format`: SEF model, writer, reader, instruction codec | Reads and reproduces all `tests/vectors/` byte for byte |
| ASM-02 | Update ASSEMBLY.md with the full grammar | Each construct has an example, and the examples are test inputs |
| ASM-03 | Lexer and parser with positions. Several errors per run, `file:line:column: error ASMnnn: …` | Tests for each error code |
| ASM-04 | Encoder, data section, symbols, relocations, range checks on every field | The existing ASSEMBLY.md example assembles; hand-computed bytes match for each mnemonic |
| ASM-05 | Linker. Merge code and data, rebase symbols and relocations, rewrite `sym_idx` inside instructions (walk from offset 0; `SET` is 16 bytes, all others 8), bind `extern`, merge equal libraries, reject duplicates and missing symbols, keep 8-byte alignment | Two- and three-object programs run in the VM; object order does not change behaviour; output is deterministic |
| ASM-06 | Disassembler and `inspect` | assemble → disassemble → assemble is byte-identical for the whole corpus |
| ASM-07 | Conformance suite: `.sevmasm` programs with expected exit code or trap status, run by a small C runner over `libsevm` | Covers every opcode; replaces hand-built VM tests only where it is clearer |

**Exit criteria:** every instruction, flag and relocation form can be written in assembly, linked, disassembled and executed.

---

## 7. Phase 3: URT (POSIX)

### 7.1 Structure

```text
main.c            CLI, exit codes
host.c            VM setup, module search, syscall registration
guestmem.c        checked access to guest buffers, strings, structs
fdtable.c         guest file descriptor -> native object
sys_*.c           one file per namespace; portable logic only
pal/pal.h         the OS interface
pal/posix/, pal/win32/   the only places that include OS headers
```

Windows is implemented directly on Win32 and Winsock. No Cygwin or MSYS layer.

**CLI:** `sevm-urt [options] <program.sevm> [args…]` with `--lib-path <dir>` (repeatable), `--stack-size`, `--max-depth`, `--trace`, `--version`. Module search order: the program's directory, `--lib-path` entries, then `SEVM_PATH`. Module names containing path separators or `..` are rejected.

**Process exit code:** the program's exit value truncated to what the OS supports. A trap prints status, message and stack trace to stderr and exits with 134; load and usage errors exit with 126.

### 7.2 Syscall ABI

These rules and tables are the first content of `docs/Tools/URT-SYSCALLS.md`. Once released, numbers are never reused.

- Result: `int64`; negative is `−errno` with the portable numbering (Linux generic values) on every host. `ENOSYS` marks a function that a platform cannot offer.
- Values that can be negative or use all 64 bits go through an out pointer. Exception: the atomic operations, which return raw values and trap on a bad pointer.
- Input strings are `(ptr, byte_len)` in UTF-8, without a terminator. Embedded NUL gives `EINVAL`. On Windows, paths are converted to UTF-16, and `/` is accepted as separator.
- Output strings are `(buf, cap)`. The result is the full length in bytes, so a result larger than `cap` means "retry with more".
- Structures have fixed little-endian layouts, independent of the host.
- Guest descriptors are indexes into the URT's table. 0, 1 and 2 are the standard streams.
- A bad guest pointer is a program bug and traps. `EFAULT` is not returned.

| Namespace | Functions (`fn_id` in hex) |
| :--- | :--- |
| `0x0001` core | `01 abi_version()` · `02 panic(ptr,len)` · `03 exit(code)` · `04 args_count()` · `05 arg_get(i,buf,cap)` |
| `0x0002` io | `01 read(fd,buf,len)` · `02 write(fd,buf,len)` · `03 pread(fd,buf,len,off)` · `04 pwrite(fd,buf,len,off)` · `05 lseek(fd,off,whence)` · `06 close(fd)` · `07 dup(fd)` · `08 dup2(old,new)` · `09 fsync(fd)` · `0A ftruncate(fd,len)` · `0B isatty(fd)` · `0C pipe(out_fds)` · `0D poll(fds,count,timeout_ms)` · `0E set_nonblock(fd,on)` |
| `0x0003` fs | `01 open(path,len,flags,mode)` · `02 stat(path,len,out)` · `03 lstat(path,len,out)` · `04 fstat(fd,out)` · `05 mkdir(path,len,mode)` · `06 rmdir(path,len)` · `07 unlink(path,len)` · `08 rename(a,alen,b,blen)` · `09 link(a,alen,b,blen)` · `0A symlink(target,tlen,path,plen)` · `0B readlink(path,len,buf,cap)` · `0C chmod(path,len,mode)` · `0D access(path,len,mode)` · `0E opendir(path,len)` · `0F readdir(dir,buf,cap)` · `10 closedir(dir)` · `11 utimens(path,len,times)` · `12 realpath(path,len,buf,cap)` · `13 chown(path,len,uid,gid)` · `14 umask(mode)` |
| `0x0004` process | `01 getpid()` · `02 getppid()` · `03 getenv(name,len,buf,cap)` · `04 setenv(name,nlen,val,vlen)` · `05 unsetenv(name,len)` · `06 env_count()` · `07 env_get(i,buf,cap)` · `08 getcwd(buf,cap)` · `09 chdir(path,len)` · `0A spawn(desc)` · `0B waitpid(pid,out_status,options)` · `0C kill(pid,sig)` · `0D sig_open(mask)` · `0E getuid()` · `0F getgid()` |
| `0x0005` time | `01 clock_gettime(clock,out_ns)` · `02 clock_getres(clock,out_ns)` · `03 nanosleep(ns)` · `04 utc_offset(unix_seconds,out_seconds)` |
| `0x0006` thread | `01 create(fn,arg,stack_size)` · `02 join(tid,out_value)` · `03 detach(tid)` · `04 self()` · `05 yield()` · `06 exit(value)` · mutex `10 create(flags)` `11 lock` `12 trylock` `13 timedlock(m,ns)` `14 unlock` `15 destroy` · condition `20 create` `21 wait(c,m)` `22 timedwait(c,m,ns)` `23 signal` `24 broadcast` `25 destroy` · rwlock `30 create` `31 rdlock` `32 wrlock` `33 unlock` `34 destroy` · semaphore `40 create(initial)` `41 wait` `42 timedwait(s,ns)` `43 post` `44 destroy` · TLS `50 key_create` `51 get(key,out)` `52 set(key,value)` `53 key_delete` |
| `0x0007` atomic | all take `(ptr, dtype, …)` for 32- and 64-bit integers, sequentially consistent: `01 load` · `02 store` · `03 exchange` · `04 compare_exchange(ptr,dtype,expected,desired)` · `05 fetch_add` · `06 fetch_and` · `07 fetch_or` · `08 fetch_xor` · `09 fence()` |
| `0x0008` net | `01 socket(domain,type,proto)` · `02 bind(fd,addr)` · `03 listen(fd,backlog)` · `04 accept(fd,out_addr)` · `05 connect(fd,addr)` · `06 send(fd,buf,len,flags)` · `07 recv(fd,buf,len,flags)` · `08 sendto(fd,buf,len,flags,addr)` · `09 recvfrom(fd,buf,len,flags,out_addr)` · `0A shutdown(fd,how)` · `0B getsockname(fd,out)` · `0C getpeername(fd,out)` · `0D setsockopt(fd,level,opt,ptr,len)` · `0E getsockopt(fd,level,opt,ptr,cap)` · `0F resolve(host,hlen,port,family,type,out,cap_entries)` · `10 gethostname(buf,cap)` |
| `0x0009` info | `01 os()` · `02 arch()` · `03 cpu_count()` · `04 page_size()` · `05 total_memory()` · `06 os_version(buf,cap)` · `07 urt_version(buf,cap)` · `08 heap_stats(out)` · `09 stack_size()` |
| `0x0010` FFI | Only with `--allow-ffi`, otherwise traps. `01 ffi_load_lib(path)` · `02 ffi_bind_fn(lib,name,ret_dtype,param_dtypes)` · `03 ffi_invoke(call_id,args…)` · `04 ffi_create_closure(fn,ret_dtype,param_dtypes)` · `05 ffi_free_lib(lib)` · `06 ffi_map(address,len)` · `07 ffi_unmap(ptr)` · `08 ffi_free_closure(address)`. Details in DESIGN.md. Unlike the other namespaces, these keep the documented "0 on failure" results |

| Structure | Layout (offset: type name) |
| :--- | :--- |
| `stat`, 64 bytes | `0: u64 dev`, `8: u64 ino`, `16: u32 mode`, `20: u32 nlink`, `24: u32 uid`, `28: u32 gid`, `32: i64 size`, `40: i64 atime_ns`, `48: i64 mtime_ns`, `56: i64 ctime_ns` |
| `pollfd`, 8 bytes | `0: i32 fd`, `4: i16 events`, `6: i16 revents` |
| `sockaddr`, 32 bytes | `0: u16 family`, `2: u16 port` (as a number, not network order), `4: u32 flowinfo`, `8: u8[16] address`, `24: u32 scope_id`, `28: u32 reserved` |

Deliberate limits:

- **No `fork`/`exec`.** A VM with running threads cannot be forked safely, and Windows has no equivalent. `spawn` covers starting programs, with arguments, environment, working directory and descriptor redirection.
- **Signals are data.** `sig_open` returns a descriptor that yields `int32` signal numbers and works with `read` and `poll`. No guest code ever runs inside a signal handler. Windows offers interrupt and terminate only.
- **Platform gaps** (`chown`, `getuid`, permission bits on Windows) return `ENOSYS` or a documented approximation, never a pretended success.

### 7.3 Threads

One guest thread is one `SEVMCpu` on one OS thread, with its own slot 1. Pointers into slot 1 are meaningless to other threads, so shared data must come from `ALLOC` or globals. Every syscall that can block pins its buffers and uses the blocking section (VM-13), otherwise one waiting thread would hold back memory reclamation for all. `exit` requests a VM stop and ends the process without waiting for threads blocked in the OS. Returning from the entry function does the same.

### 7.4 Tasks

| ID | Task | Done when |
| :--- | :--- | :--- |
| URT-01 | PAL interface, guest memory helpers, portable errno mapping for POSIX, Win32 and Winsock errors | Mapping tables tested; unmapped codes become `EIO` and are logged under `--trace` |
| URT-02 | CLI, module loading and search, traps, exit codes; core namespace | **Milestone: a Hello World in assembly prints and exits 0 on Windows and Linux.** Arguments with non-ASCII characters arrive intact |
| URT-03 | Descriptor table and io namespace, except `poll` | Binary-exact round trips, short writes, use after close gives `EBADF`, concurrent close is safe |
| URT-04 | fs namespace | Run in a real temporary directory, with Unicode names, long Windows paths, and symlinks (skipped with a message where the OS denies them) |
| URT-05 | time and info namespaces | Monotonic clock never goes back; values agree with the OS |
| URT-06 | process namespace: environment, working directory, `spawn`, `waitpid`, `kill` | Parent and child are both SEVM programs connected by pipes; no handle leaks; argument quoting on Windows is round-trip tested |
| URT-07 | Threads, TLS and the main-exit rules | 64 threads created and joined repeatedly; a trap in one thread ends the process with its trace |
| URT-08 | Mutex, condition, rwlock, semaphore, atomics | Producer/consumer and counter tests; timeouts within tolerance; TSan clean |
| URT-09 | Sockets, IPv4 and IPv6, TCP and UDP, name resolution | Real loopback client and server, both as SEVM programs. No external network in tests |
| URT-10 | `poll`, non-blocking mode, signal descriptor | One loop multiplexes sockets, pipes and a signal. On Windows, sockets use `WSAPoll`, pipes `PeekNamedPipe` with backoff |
| URT-11 | Guest-side assembly library `std.sevmasm` with named wrappers, and sample programs: `cat`, `ls`, `echo-server`, `parallel-sum` | Samples run as part of the test suite and are compared with expected output |
| URT-12 | Verification sweep on Windows x64 and Linux x64 | The complete suite passes on both; the state of the other platforms in STATUS.md is correct |
| URT-13 | libffi dependency: system package through CMake on Linux, vcpkg manifest with a pinned version on Windows. CMake option `SEVM_URT_FFI`. Dynamic library loading in the PAL | Both platforms build from a clean checkout and pass a call through libffi to a test library. Licence text included |
| URT-14 | FFI load, bind, invoke, map, unmap, `--allow-ffi` | Calls into a **real** C test library built by the suite: every dtype as argument and result, 0, 14, 15 and 30 arguments, NUL-terminated strings, writable buffers. Guest buffers are pinned during the call. Without the flag every function traps. Invalid handles and dtypes fail cleanly |
| URT-15 | FFI closures | A native sort calls a SEVM comparison function; a closure called from a native thread runs on its own CPU; a trap inside a closure ends the process with its trace, because native frames cannot be unwound safely |

URT-01 to URT-03 in sequence. Afterwards URT-04, URT-05, URT-07 and URT-09 are independent; URT-06 needs URT-03, URT-08 needs URT-07, URT-10 needs URT-06 and URT-09. The FFI tasks URT-13 to URT-15 come last, in sequence, because POSIX features have priority. URT-12 is the final check after them.

**Exit criteria:** every function in the tables is implemented or returns a documented `ENOSYS` on specific platforms; no stub remains under `src/tools/sevm-urt`; samples pass on Windows x64 and Linux x64.

---

## 8. Phase 4: CIL transpiler and limited BCL

### 8.1 Pipeline

As in CILTranspiler.md §7, using **Mono.Cecil** for reading and `Sevm.Format` (ASM-01) for writing:

1. **Load and collect.** Start at the entry point and exports, follow calls, and collect reachable methods and types. Needed methods of `SevmCore`, `sevmciltcore` and `Sevm.Net.Standard` are compiled into the output module, so a program is one self-contained `.sevm`.
2. **Validate.** Report *all* unsupported constructs in reachable code, with file and line when a PDB exists: `error SCILnnn: …`.
3. **Layout.** Fields, vtables, static fields, string literals, symbols.
4. **Generate.** Typed simulation of the evaluation stack onto registers. Stack slots map to registers by depth, so control-flow merges need no moves; merged types must agree.
5. **Patch and write.**

Corrected register map (D-26): `r0`–`r15` outgoing call registers only; from `r16` up: copies of incoming arguments, then locals, then evaluation stack; `r254`, `r255` scratch. A method that does not fit is an error naming the method and its need.

### 8.2 Supported CIL

| Group | Opcodes |
| :--- | :--- |
| Constants, locals, arguments | `ldc.*`, `ldstr`, `ldnull`, `ldloc*`, `stloc*`, `ldloca*`, `ldarg*`, `starg*`, `ldarga*`, `dup`, `pop`, `nop` |
| Arithmetic | `add`, `sub`, `mul`, `div(.un)`, `rem(.un)`, `neg`, `and`, `or`, `xor`, `not`, `shl`, `shr(.un)`, `conv.*` without overflow checks |
| Comparison, branches | `ceq`, `cgt(.un)`, `clt(.un)`, all conditional branches, `br`, `switch` |
| Objects | `newobj`, `ldfld`, `stfld`, `ldflda`, `ldsfld`, `stsfld`, `ldsflda`, `initobj`, `ldobj`, `stobj`, `ldind.*`, `stind.*`, `sizeof` |
| Arrays | `newarr`, `ldlen`, `ldelem*`, `stelem*`, `ldelema`; `ldtoken` only as part of `RuntimeHelpers.InitializeArray` |
| Calls | `call`, `callvirt`, `constrained.` on known types, `ret` |

Easy to get wrong, each with its own tests:

- Values stored to `byte`, `short`, `char` and similar locals, arguments and fields must be truncated to canonical form, because CIL computes in 32 bits.
- `cgt.un` and `clt.un` on floats are *true* for NaN, as are the negated branches such as `bge.un`.
- `callvirt` on a non-virtual method still requires a null check.
- `cgt.un` on references is the common "is not null" test.

### 8.3 Semantics the spec leaves open

| Topic | Decision (D-27) |
| :--- | :--- |
| Static constructors | Dependencies first, all run once by a generated `$module_init`. The entry thunk calls it; exported functions check an "initialised" flag |
| Object lifetime | **No garbage collector.** Memory is released when the process ends, or explicitly with `sevmciltcore.Memory.Free(object)`. Long-running programs must manage this themselves. A collector is a Phase 6 prerequisite |
| Struct values | Up to 4 primitive fields: registers when local. As arguments: pointer to a caller-owned copy. As return values: hidden pointer to caller storage as the first argument (after `this`) |
| Array access | Explicit bounds check using an unsigned comparison, then `panic`. The slot bounds check alone would miss index −1, which lands on the length field |
| Null | Guaranteed to trap through D-01 |
| Rejected, beyond the existing list | Generics, delegates and lambdas, boxing, `isinst`/`castclass`, `checked` arithmetic, finalizers, `stackalloc`, function pointers |
| `foreach`, `using`, `lock` | `foreach` over arrays works (it compiles to a loop). `using` and `lock` compile to `try`/`finally` and are rejected with a message naming the statement |
| Strings | D-28 |

### 8.4 sevmciltcore, SevmCore and Sevm.Net.Standard

**`sevmciltcore`** is the transpiler's SDK. It references `SevmCore` for the base types.

| Area | Content |
| :--- | :--- |
| Attributes | `SevmEntry`, `SevmExport`, `SevmImport`, `SevmSyscall`, `SevmDllImport`, `SevmReadOnly`, `SevmIntrinsic` (internal) |
| Intrinsics | `MemPtr` struct, typed load/store, `Memory.Alloc`, `Free`, `Copy`, address of string or array data, the math opcodes |

**`SevmCore`** is the part of the limited BCL that works in every host. It must define `System.Object` and therefore cannot reference `sevmciltcore`, but its own code needs the attributes and intrinsics. It compiles the same source files as `internal` types, and the transpiler recognises them by full name. User programs reference both assemblies.

**`Sevm.Net.Standard`** is the part of the limited BCL that needs `sevm-urt`. It references the other two. Programs for an embedded VM do not use it.

Verified against the current project with the installed SDK: `SevmCore` builds, but programs referencing it cannot yet use the string indexer, `+` on strings (`String.Concat` is missing), or `foreach` over arrays (Roslyn requires `IEnumerable`/`IEnumerator` to *exist*, though it emits a plain loop).

| Area of `SevmCore` | Content |
| :--- | :--- |
| Compiler needs | `IEnumerable`, `IEnumerator`, `IDisposable` (declarations only; interface dispatch stays rejected), `DefaultMemberAttribute`, `String.Chars`, `String.Concat`, `op_Equality`, `op_Inequality` |
| `System.String` | `Length`, indexer, `Concat` (2–4), `Equals`, `Substring`, `IndexOf`, `StartsWith`, `EndsWith`, `IsNullOrEmpty` |
| Primitives | `ToString()` and `Parse` for integer types and `bool` |
| Other | `System.Math`, `System.BitConverter` |

| Area of `Sevm.Net.Standard` | Content |
| :--- | :--- |
| `System.Console` | `Write`/`WriteLine` for `string`, `bool`, `char`, all integer types; `ReadLine`; `Error` output |
| `Sevm.Net.Standard.Posix` | Thin `[SevmSyscall]` declarations for all URT namespaces except FFI, which is used through P/Invoke |
| Other | `System.Environment` (`Exit`, `GetEnvironmentVariable`, `NewLine`, arguments), `[DllImport]` and the binding of native functions, `System.IO.File` (`Exists`, `ReadAllText`, `WriteAllText`, `ReadAllBytes`, `WriteAllBytes`, `Delete`) |

Float formatting is not in the list. A correct shortest-round-trip algorithm is separate work, so those overloads are simply absent and give a compile error.

Errors without exceptions: BCL functions that would throw call `panic` with the .NET exception name and message. `Sevm.Net.Standard.Posix` returns raw results for programs that need to handle errors.

### 8.5 Tasks

| ID | Task | Done when |
| :--- | :--- | :--- |
| CIL-01 | CLI, Cecil loading, reachability, validator, diagnostics | Each rejected construct has a test asserting code and source line |
| CIL-02 | `sevmciltcore` with attributes and intrinsics; layout of types, literals, statics, vtables | Offsets tested against §4.2 of the spec |
| CIL-03 | Codegen: constants, arithmetic, conversions, branches, locals, static calls | Programs return the expected exit codes in `sevm-urt` |
| CIL-04 | Syscalls, entry thunk, `Console.Write(string)` | **Milestone: `Console.WriteLine("Hello, World!")`, built with `dotnet build`, transpiled, prints on Windows and Linux** |
| CIL-05 | Classes, constructors, fields, static constructors, virtual calls | Three-level override chain, base calls, initialisation order |
| CIL-06 | Arrays, array initialisers, strings | Bounds failures panic with a useful message |
| CIL-07 | Structs, `ref`/`out`/`in`, address-taken locals and their release | Slot count is the same before and after each test method |
| CIL-08 | Calls with more than 16 arguments, for methods and syscalls | 17 and 30 arguments, mixed types, nested |
| CIL-09 | Imports and exports between modules | C# calls an assembly module and the reverse |
| CIL-10 | Remaining limited BCL | Differential tests: the same source runs on .NET and on SEVM with identical output, for ASCII strings |
| CIL-11 | `--dump-asm`, `--strip-locals`, metadata options | Dumped assembly reassembles to the same binary |
| CIL-12 | Signing (`--sign`) in the transpiler. Verification tool: `sevmasm inspect --verify` | A signed file verifies, any changed byte fails. The URT has no built-in verifier in this stage and refuses signed modules unless `--allow-unverified-signature` is given |
| CIL-13 | Samples and a short user guide, including the limits from 8.3 | Samples run as part of the test suite |
| CIL-14 | P/Invoke: `[SevmDllImport]` and `[DllImport]` with lazy binding, as in the spec and D-30 | C# calls the URT-14 test library with strings, arrays, `ref`/`out` and more than 14 arguments; each function is bound once; a missing library or symbol panics with its name |
| CIL-15 | MSBuild integration: `dotnet build` of a project that imports `Sevm.Program.props` makes the `.sevm` file | Programs, library modules and all options work with `dotnet build` only; nothing is translated again without a change; errors have the source line |
| CIL-16 | NuGet package `Sevm.Sdk`, an MSBuild SDK with the integration, `sevmciltc` and the guest libraries | Fresh projects that use only the package build a program, a library and a module; they run in `sevm-urt` |
| CIL-17 | A project with another SDK can import `Sevm.Program.props` from the package `Sevm.Sdk` | The package test builds such a project, and it runs in `sevm-urt` |

The differential tests in CIL-10 use real .NET as the reference, so expected outputs are not written by hand.

**Exit criteria:** all of section 8.2 implemented; samples pass on the platforms verified for Phase 3; no stub remains in `sevmciltc`, `sevmciltcore`, `SevmCore` or `Sevm.Net.Standard`.

---

## 9. Phase 5: Bindings

| ID | Task | Done when |
| :--- | :--- | :--- |
| BND-01 | Freeze the C ABI: exported symbol list checked by a test, struct sizes asserted, `SEVM_GetAbiVersion()` | An unintended export or layout change fails the tests |
| BND-02 | C++ wrapper: header-only, C++17, RAII `Vm`, `Cpu`, `Module`, `Result`-style errors, callables as syscall handlers. Exceptions from handlers are caught at the C boundary and become traps | Tests on MSVC, GCC, Clang; no leaks under ASan |
| BND-03 | C# interop layer: complete declarations generated from, or checked against, `sevm.h`. Targets `netstandard2.0` and `net10.0` | A test compares the declaration list with the exported symbols |
| BND-04 | C# object API: `SevmVm`, `SevmCpu`, `SevmModule` as `SafeHandle`-based types, typed registers and memory, delegates as handlers with correct lifetime, module resolver | Survives a GC stress run; handler exceptions become traps and never cross native frames |
| BND-05 | NuGet package with native libraries for Windows x64 and Linux x64. The layout has room for the other platforms, which are added once verified | A fresh project installs the local package and runs a module on both platforms |
| BND-06 | Embedding samples for C, C++ and C#, and an embedding guide | Samples run as part of the test suite |
| BND-07 | Memory limit: `SEVM_Config.memory_limit` and the options of the C++ and C# bindings limit the blocks of the guest, so an embedder does not need its own allocator to contain a module | Allocations beyond the limit fail in C, C++ and C#, and freed memory can be used again |
| BND-08 | Settings of a VM as an unmanaged struct in C#: `SevmConfig` has the layout of `SEVM_Config` and replaces the class `SevmVmOptions`. It sets the default stack size of the CPUs | Tests in C, C++ and C# read the size of slot 1; a test compares the layout with C |

Publishing packages anywhere needs the owner's explicit approval.

**Exit criteria:** the same `.sevm` program gives the same results when embedded through C, C++ and C#.

---

## 10. Phase 6: .NET BCL as a library for every host

Design: [BCL.md](Tools/BCL.md). Decided by the owner on 2026-12-24: the .NET library is a portable extension library that other programs can use as well as `sevm-urt`, hosts can replace its IO completely, and it has bindings. GUI has no plan.

### 10.1 The library and its bindings

| ID | Task | Done when |
| :--- | :--- | :--- |
| BCL-01 | Native library `sevmbcl` with the syscalls of `sevm-urt` for the VM of any host: file systems as tables of functions, mounts, the built-in file systems for directories and memory, streams, arguments and variables given by the host | A C host runs every file function on both built-in file systems and on one of its own. Attempts to leave a directory fail on both platforms, with `..`, links and Windows names |
| BCL-02 | Options `--root`, `--mount` and `--memory` of `sevm-urt` | Programs in assembly and C# see only these places |
| BCL-03 | C++ binding `sevm_bcl.hpp`: file systems and files as classes | A C++ host implements a file system; exceptions do not cross the C functions; the exported functions are those of a list |
| BCL-04 | C# binding `Sevm.Bcl`, with files as `Stream` | A C# host maps paths, compresses files with gzip and keeps files in memory, with the same guest program. Exceptions become errors of the guest or of the call. The declarations are compared with the header |
| BCL-05 | Guest library: `Path`, `Directory`, `FileStream`, `StreamReader`, `StreamWriter`, `MemoryStream`, `StringBuilder`, `DateTime`, `TimeSpan`, `Stopwatch`, `Random` | Programs give the same output as in .NET, in `sevm-urt` and in an embedded VM |
| BCL-06 | NuGet package for the C# binding, sample, guide | A fresh project with the package runs a program with files; the sample is a test |

### 10.2 The language features that the rest of .NET needs

`System.Collections.Generic`, `System.Threading.Tasks`, `Regex` and `HttpClient` cannot be written before `sevmciltc` supports what they are made of. Proposed order:

| ID | Task |
| :--- | :--- |
| BCL-10 | Interfaces, `is`, `as`, casts and boxing. Done when a program that uses them prints the same as with .NET, also with a collection at every allocation |
| BCL-11 | Exceptions: `try`, `catch`, `finally`, `using`, `lock`. The library then throws where it now ends the program. Design and steps: [Exceptions.md](Tools/Exceptions.md) |
| BCL-12 | Generic types and methods, one copy for each set of arguments |
| BCL-13 | Delegates, lambdas and events |
| BCL-14 | `System.Collections` and `System.Collections.Generic`, `foreach` over them, iterators, `System.Linq` |
| BCL-15 | `System.Threading`, `Task`, `async` and `await`. Threads in an embedded VM exist since BCL-19 |
| BCL-16 | Floating-point formatting, `string.Format`, interpolation, `System.Text.RegularExpressions` |
| BCL-17 | Sockets and `System.Net.Http`, without TLS (D-54). Done when a program with servers and clients prints the same as with .NET, in `sevm-urt` and in embedded hosts with emulated threads and without threads |
| BCL-18 | Decide on UTF-16 strings again (D-28) |
| BCL-19 | [Emulated threads](DESIGN.md#emulated-threads) in the VM, `sevmbcl`, `sevm-urt` and the bindings. Wanted by the owner before BCL-11. Done when the programs with threads give the same results on emulated ones |
| BCL-20 | TLS for `SslStream` and `HttpClient` (D-55). Done when a client behaves as with .NET towards real servers with good and bad certificates, in `sevm-urt` and in embedded hosts |

---

## 11. Test strategy

| Level | What runs | Oracle |
| :--- | :--- | :--- |
| Unit | Real components, in-process | The specification, through hand-derived values |
| Golden vectors | Binaries checked by hand against INSTRUCTIONS.md and DESIGN.md, used by both the C loader and the C# format library | Guards against both sides sharing one mistake |
| Conformance | Assembly programs in the real VM | Expected exit code, output, or trap status |
| System | Real `sevm-urt` process with real files, sockets, processes and threads | Operating system state and program output |
| Differential | Same C# source on .NET and on SEVM | .NET |
| Robustness | Fuzzing, sanitizers, allocation failure at every request | No crash, no undefined behaviour |

There are no mocks at any level; [AGENTS.md](../AGENTS.md) defines exactly what that means. Every bug fix starts with a failing test.

A task is done when its "done when" column holds, tests pass on every locally available platform, its stubs are gone, the affected documents are updated, STATUS.md is current, and the work is committed.

---

## 12. Risks

| Risk | Effect | Mitigation |
| :--- | :--- | :--- |
| Concurrent `FREE`/`REALLOC` corrupting host memory | Guest bugs become host vulnerabilities | Immutable descriptors and epochs designed in from VM-03, stressed in VM-13 before the URT has threads |
| 2 KiB frames zeroed on every call | Slow call-heavy programs | Measure in VM-15. Possible later change: clear lazily by tracking the highest used register, invisible to guests |
| 256-register limit in generated code | Large C# methods rejected | Clear diagnostic first. Spilling to memory only if real programs need it |
| No garbage collector by default | C# programs leak | Explicit `Free`, or the collector of Phase 7 |
| Native collector trusts data of the guest | A malicious layout or shadow stack corrupts the host | Every read of guest data is checked, all loops have a limit, own fuzzer, ASan and UBSan |
| A thread never reaches a safepoint | A collection waits forever | Host functions that wait must use the blocking section, which is a rule already. Tests with every blocking call of `sevm-urt` |
| A compiler forgets to protect a reference | Objects vanish, rarely and far from the cause | Stress mode collects at every allocation, and all tests run in it. The VM traps on use after free, because it reuses memory ids late |
| Dynamic JavaScript is slow in an interpreter | Programs are unusable for heavy work | Fast paths and shape caches from the start, number inference, benchmarks in JS-14 |
| JavaScript is large | The phase never ends | Fixed library list. Each task gives a working compiler for a larger part of the language |
| Win32 and POSIX semantics differ (`poll`, signals, permissions, rename over open files) | Inconsistent guest behaviour | One ABI document with explicit per-platform notes; the same test programs on both |
| Only two platforms verified, no CI | Breakage elsewhere goes unnoticed, especially 32-bit and ARM | Run the full suite on both before finishing each phase; never claim an unrun platform; keep OS code inside the PAL; fixed-width types and no pointer-size assumptions in the core |
| FFI bypasses all memory safety | A wrong signature or length corrupts the process | Off by default; validated handles and dtypes; documented as unsafe |
| Spec changes after the tools exist | Rework in C, C# and documents at once | F-01 first; shared golden vectors; format version raised on every incompatible change |

---

## 13. Phase 7: Garbage collector

The tasks describe the guest module `sevmgc`, which NGC-08 has removed again. What remains of the design is in [GarbageCollector.md](Tools/GarbageCollector.md).

| ID | Task | Done when |
| :--- | :--- | :--- |
| GC-01 | `sevmgc` core: side table, layouts, `gc_alloc`, `gc_realloc`, `gc_free`, mark and sweep with a mark stack that never grows during a collection | Assembly test programs build lists, trees, arrays and cycles; exactly the unreachable blocks go away. A list of a million objects does not overflow anything |
| GC-02 | Roots: shadow stacks for each CPU, `gc_attach`, `gc_detach`, `gc_reset`, static data, handles | Two CPUs of one VM take turns, also while one has yielded, and no object of the other is lost. A trap followed by `gc_reset` leaves no roots |
| GC-03 | Limits: thresholds, `gc_configure`, `gc_info`, stress mode, memory limit of the VM | With a memory limit, a program that allocates many times that amount finishes. Without anything to free, `gc_alloc` gives null |
| GC-04 | `sevmciltc --gc`: layouts of types, allocation, static fields, frames for references. At first, every call counts as one that may collect | All C# test programs give the same results with and without the collector, and in stress mode |
| GC-05 | Fewer stores: analysis of calls that may collect, and of values that are used afterwards | A method that cannot reach an allocation and has no variables in a frame has the same code as without the collector. Results in stress mode do not change |
| GC-06 | `SevmCore` and `Sevm.Net.Standard` with the collector: strings, callbacks from the host, native functions; error for programs with threads | A loop that builds strings runs in constant memory. A callback of FFI that collects does not lose arguments of its caller |
| GC-07 | Property `SevmGarbageCollector`, the package `Sevm.Sdk` contains `sevmgc.sevm`, sample, guide, benchmark | The sample builds with `dotnet build` and runs. Baseline of allocation and call cost in STATUS.md |

**Exit criteria:** all C# tests pass with the collector, in normal and stress mode, on both verified platforms. Programs without it do not change by a byte.

GC-04 gives correct code first and GC-05 makes it faster, so that both can be compared.

---

## 14. Phase 8: JavaScript

Design: [JSCompiler.md](Tools/JSCompiler.md). Starts when [Phase 9](#15-phase-9-native-collector-before-phase-8) is finished.

| ID | Task | Done when |
| :--- | :--- | :--- |
| JS-01 | Additions to `sevmciltc` for `jsrt`: calls through a `MemPtr`, and a struct that marks its field as a tagged word for the collector | C# test calls a function from a table with 16 arguments; tagged fields, arrays and locals survive in stress mode |
| JS-02 | `jsrt`: values, conversions, strings, number to text and back | The shortest text of a `double` and its way back are exact for the difficult published cases and for random values, compared with .NET |
| JS-03 | `jsrt`: objects, shapes, prototypes, functions, arrays, operators | Assembly and C# tests for property order, inheritance, accessors, `==` and `+` of all pairs of types |
| JS-04 | `sevmjsc`: command line, parser (D-37), scopes, diagnostics | Every unsupported construct has a test for code and position |
| JS-05 | Expressions, control flow, functions, closures, calls | **Milestone:** recursive functions and closures run in `sevm-urt` |
| JS-06 | Exceptions: `try`, `catch`, `finally`, `throw`, errors of the runtime | `finally` with `return`, `break` and nested errors, compared with Node.js |
| JS-07 | Classes, destructuring, spread, templates, optional chaining, default and rest parameters | Compared with Node.js |
| JS-08 | Iterators, `for…of`, generators | An iterator is closed after `break` and after an exception |
| JS-09 | The rest of the limited library | Compared with Node.js for each function, with unusual arguments |
| JS-10 | Bundled modules | Order of start, cycles, live bindings and use before initialisation, compared with Node.js |
| JS-11 | Separate modules, `--module`, `-r` | The tests of JS-10 give the same results if each file is a module of its own; mixed programs share objects |
| JS-12 | `sevm:host`, and `jsrt-urt` with `console` | The program of `samples/stdio` in JavaScript, in the same C# host; `console.log` in `sevm-urt` |
| JS-13 | `Promise`, `async`, `await`, timers | Order of the output compared with Node.js |
| JS-14 | Shape caches, number inference, benchmarks, SDK package, sample, guide | Same results with optimisations turned off. Baseline in STATUS.md |

The compiler has no intermediate form: it generates code straight from the syntax tree, because that was enough for all of the language. A direct call of known functions was left out, because the check of the arguments costs only a few instructions.

**Exit criteria:** the comparison tests pass in normal and stress mode on both verified platforms, as one bundle and as separate modules.

Node.js is only the reference for tests. Without it, the tests compare with recorded output that a script creates from the real Node.js.

---

## 15. Phase 9: Native collector (before Phase 8)

Design: [GarbageCollector.md](Tools/GarbageCollector.md). Threads come last, so that everything before them is useful without them.

| ID | Task | Done when |
| :--- | :--- | :--- |
| NGC-01 | Specification: public API, syscall namespace, checks of guest data, build option. Mark and sweep in the VM core with layout and mark in the block record; roots from shadow stacks, static data and handles; limits, settings and stress mode as in `sevmgc` | The tests of GC-01 to GC-03 pass with both collectors. A VM built without the option has the same size and speed as before |
| NGC-02 | Hostile guests: layouts, shadow stacks and root lists with any content, also changed after `gc_alloc`; own fuzzer | No input causes undefined behaviour or an endless loop. A short fuzz run finds nothing |
| NGC-03 | `sevmgc.sevm` finds out with `SYSCALLT` whether the host has the native collector, and forwards to it. `sevm-urt` turns it on; the C++ and C# bindings can | All C# tests with `--gc` pass unchanged on both collectors, in normal and stress mode. Benchmark in STATUS.md, compared with Phase 7 |
| NGC-04 | Registers as roots: of all CPUs, all frames, also of CPUs that have yielded or wait in a host function | Objects that only a register refers to survive in stress mode. Numbers that look like references do no harm. The cost for deep recursion is measured |
| NGC-05 | Native code in `sevmciltc`: no stores for registers; error at the start on a host without the native collector | All C# tests pass in this mode, in stress mode too. Breaking the protection on purpose makes tests fail. Benchmark of calls |
| NGC-06 | Threads: all CPUs stop for a collection. Allocation, handles and static data from several threads. `SCIL020` only for portable code | The C# programs with threads pass with the collector, in stress mode and under TSan. A thread that waits in any blocking call of `sevm-urt` does not hold up a collection |
| NGC-07 | Guide, project property, package, sample with threads, final benchmark | A project chooses the mode with a property. Baseline in STATUS.md |
| NGC-08 | Removal of `sevmgc.sevm`, portable code, `--gc-native`, `--no-native-gc` and `SCIL020` (D-41). Host API for handles, collections and shadow stacks, in C, C++ and C# | All tests of the collector and of C# programs pass with the one collector. Nothing in the repository refers to the module, except for the history in this plan |
| NGC-09 | Objects from the host: `SEVM_AllocGCObject`, also in C++ and C#. Hosts that hand out strings and arrays for a while had to free them themselves | Objects of the host live as those of the guest do, also with a memory limit and in stress mode |

**Exit criteria:** all C# tests pass on both verified platforms with the collector, in normal and stress mode.

---

## 16. Phase 10: Wishes of hosts

What a game engine with scripts in C# needs. Requested by the owner after Phase 6.

| ID | Task | Done when |
| :--- | :--- | :--- |
| HOST-01 | `SEVM_AllocGCHandle`: collects if there is no memory for the handle, and keeps the object alive meanwhile. In C, C++ and C# | At the memory limit, a handle for an object that nothing else refers to works if there is garbage |
| HOST-02 | `SEVM_Throw`, `SEVM_GetUncaughtType` and `SEVM_GetUncaughtMessage`, in C, C++ and C#; `HostException` and the report in `SevmCore` (D-56, D-57) | C# scripts catch exceptions of C and C# hosts. `SEVM_Trap` stays impossible to catch. Without a handler, the call ends, and the host knows type and message, also for `OutOfMemoryException` |
| HOST-03 | Source lines in stack traces: `$lines` in the VM, `sevmciltc --source-lines`, the linker, and properties for projects (D-58) | A damaged table does no harm. Two copies of a project in different directories give the same module |
| HOST-04 | `GetType()` with names (D-59), and `[MethodImpl(MethodImplOptions.NoInlining)]` | Names equal those of .NET. The method stays in the module |
| HOST-05 | Shorter pauses of the collector: marking and releasing in steps, with a budget of work or time for each call, in allocations and from the host (D-60) | No object that a program can reach is lost, whatever it changes between steps, also with threads. A step stays within its budget, and the heap stays small. All programs of the tests run with steps at every allocation |
