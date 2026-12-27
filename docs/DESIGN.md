# DESIGN

*SEVM* stands for Simple Embeddable VM

# GOAL

The goal of SEVM is aim on being an embeddable vm that can be embedded into C, C#, Java applications.

# Platform

Goal is for the core vm library to be completely portable C code and at least compatible with GCC, MSVC and CLANG.

## Bindings

How to use them is in [EMBEDDING.md](EMBEDDING.md).

- C# Binding
    - Windows x86_64, arm64
    - Linux x86_64, arm64
    - macOS x86_64, arm64
- C++ Wrapper

# ISA

Endian: Little Endian

## Instructions

See [INSTRUCTIONS.md](INSTRUCTIONS.md)

## Data Structure

### Common Types

| name | length|
|-|-|
| int8  | 1 |
| int16 | 2 |
| int32 | 4 |
| int64 | 8 |
| uint8  | 1 |
| uint16 | 2 |
| uint32 | 4 |
| uint64 | 8 |
| single | 4 |
| double | 8 |

### SEVM Specific

#### MemPtr

It's a 64-bit unsigned integer. Under the hood, it's 2 32-bit unsigned integer combined. One for indicator of memory slot, the other is offset in the slot. It's designed for allowing easy implementation of:
```c
uint8_t* ptr=malloc(100);
ptr[0] = 10;
ptr++;
ptr[0] = 11;
```

Special mem ids:

- `0` is the null slot. It never exists, so a `MemPtr` of `0` is null and any access through slot 0 traps.
- `1` is always the stack memory of each VMCpu.
- Each loaded module uses two ids, code then data, counting down from `0xFFFF_FFFF`: the first module has code `0xFFFF_FFFF` and data `0xFFFF_FFFE`, the second `0xFFFF_FFFD` and `0xFFFF_FFFC`, and so on.
- Allocated and mapped memory uses ids from `2` upwards.

Thus anything other than mem id = 1 is shared with all CPUs in a VM instance.

# Binary Format

`SEF` SEVM Executable Format

The format of binary should be:

| Name| Length + type | Notes |
|-|-|-|
| Header:SEVM     | 4 bytes, char      |
| Format Version  | 4 bytes, uint32    |
| Module Name     | 4 bytes + variable | First 4 bytes: uint32 as length of name string|
| Author          | 4 bytes + variable | First 4 bytes: uint32 as length of name string|
| Version         | 4 bytes + variable | First 4 bytes: uint32 as length of name string|
| License         | 4 bytes + variable | First 4 bytes: uint32 as length of name string|
| URL             | 4 bytes + variable | First 4 bytes: uint32 as length of name string|
| Is CodeSigned    | 1 byte, boolean   |
| Code Length     | 8 bytes, uint64    | in bytes |
| Data Length     | 8 bytes, uint64    | in bytes |
| Code Section    | <Code Length>     |
| Data Section    | <Data Length>     |
| Symbol Table Count | 8 bytes, uint64 | as in count of entry|
| Symbol Table Section | <Symbol Table Count> * <sizeof(Symbol Table Entry)> |
| Relocation Table Count | 8 bytes, uint64 | as in count of entry|
| Relocation Table Section | <Relocation Table Count> * <sizeof(Relocation Table Entry)> |
| Code Signature (if IsCodeSigned is set) | | |
| CodeSign Section Length | 4 bytes, uint32 | as in bytes|
| CodeSign Data | <CodeSign Section Length> | Including the DER-encoded X.509 certificate, hash, etc. |

CodeSign will hash everything from header to the byte before code signature section (before `CodeSign Section Length`). The data is a detached CMS `SignedData` with SHA-256 (DER), with one signer (RSA PKCS#1 v1.5 or ECDSA) and only its certificate. The signed attributes contain the content type, the digest and the hash of the certificate (`signing-certificate-v2`), so a change anywhere in the file is detected. The VM passes both to the verifier the host has installed. Without a verifier, signed modules are rejected unless the host allows unverified signatures.

Executables and libraries use the extension `.sevm`, object files `.sevo`. A module's `Module Name` must equal the name under which other modules import it.

## Symbol Table Entry

| Name | Length + Type | Notes |
|-|-|-|
| Name | 8 bytes, uint64 | offset in data section, null-terminate c-style string|
| Type | 2 bytes, uint16 | Type of the symbol |
| `Flags` | 2 bytes, `uint16` | Bitmask for visibility and linkage (`LOCAL`, `EXPORT`, `IMPORT`, `ENTRY`, `READONLY`). |
| `ModuleIndex` | 4 bytes, `uint32` | **If `IMPORT` flag is set:** 0-based index into this Symbol Table pointing to the `SYM_LIBRARY` entry this symbol belongs to.<br> <br>**If defined locally:** `0xFFFFFFFF` (`UINT32_MAX`).<br> <br>**`IMPORT` with `0xFFFFFFFF`** appears only in object files (`.sevo`): the linker must bind the symbol. The VM rejects it.<br> <br>**For `SYM_NATIVE`:** the `SYM_LIBRARY` naming the host library, which is not loaded as a module, or `0xFFFFFFFF` for an empty library name. |
| `SectionOffset` | 8 bytes, `uint64` or `memptr` | **If `SYM_FUNCTION` (local):** Byte offset from the start of `Code Section`.<br> <br>**If `SYM_GLOBAL` (local):** Byte offset from the start of `Data Section`.<br> <br>**If `IMPORT` or `SYM_LIBRARY`:** `0` at rest; patched by the VM loader at runtime with the resolved VM address or library handle. |
| `Size` | 8 bytes, `uint64` | Size of the symbol in bytes. Required (non-zero) for `SYM_GLOBAL` with `SYM_FLAG_READONLY`, as it defines the protected range. `0` if unknown or not applicable. |

## Relocation Table Entry

| Offset | Name | Length + Type | Notes |
| --- | --- | --- | --- |
| `0` | `DataOffset` | 4 bytes, `uint32` | Byte offset inside this module's `Data Section` where the 8-byte `(SlotID, Offset)` pointer sits. |
| `4` | `SymbolIndex` | 4 bytes, `uint32` | Index into this module's Symbol Table whose resolved runtime `(SlotID, Offset)` should be written at `DataOffset`. *(If `0xFFFFFFFF`, simply replace the existing `SlotID` at `DataOffset` with this module's assigned `DataSlotID`—useful for anonymous strings without creating symbol entries).* |
| `8` | `Addend` | 4 bytes, `uint32` | Optional byte offset added to `Symbol.Pointer.Offset` (e.g., pointing to `my_global_struct + 16`). `0` for direct pointers. |

Relocation overwrites the placeholder SlotID (and resolves SymbolIndex pointers) with the runtime-assigned SlotID and offset. `(SlotID, Offset)` is notation only: the pointer is stored as the little-endian `uint64` `(SlotID << 32) | Offset`. `Addend` applies to anonymous entries too.

### Enumerations for `Type` and `Flags`

#### `Type` (`uint16`)

| Value | Constant | Purpose |
| --- | --- | --- |
| `0x0000` | `SYM_NONE` | Invalid / null entry. |
| `0x0001` | `SYM_LIBRARY` | External dependency module (e.g., `"std.io"`, `"math.sevm"`). |
| `0x0002` | `SYM_FUNCTION` | Executable bytecode routine (local, exported, or imported). |
| `0x0003` | `SYM_GLOBAL` | Global variable or constant stored in the `Data Section` (local, exported, or imported). |
| `0x0004` | `SYM_NATIVE` | Host C/C++ FFI function provided directly by the SEVM runtime environment. |

#### `Flags` (`uint16` Bitmask)

| Bit / Mask | Constant | Purpose |
| --- | --- | --- |
| `0x0001` | `SYM_FLAG_LOCAL` | Private to this module (useful for stack traces and debugging; strip for release builds). |
| `0x0002` | `SYM_FLAG_EXPORT` | Exposed to other SEVM modules that import this binary. |
| `0x0004` | `SYM_FLAG_IMPORT` | Resolved externally at load time from the module at `ModuleIndex`. |
| `0x0008` | `SYM_FLAG_ENTRY` | Marks the main entry point function of the module (replaces needing a separate entry-point header field). |
| `0x0010` | `SYM_FLAG_READONLY` | For `SYM_GLOBAL`: enforces immutability in the VM memory manager. |

---

# APIs

> **Note:** `<T>` denotes the explicit per-type C functions for `float`, `double`, `int8`, `int16`, `int32`, `int64`, `uint8`, `uint16`, `uint32`, and `uint64` (e.g., `SEVM_GetMemValue_int32`, `SEVM_GetMemValue_uint64`).
## Status Codes

| Value | Constant | Meaning |
| :--- | :--- | :--- |
| `0` | `SEVM_OK` | Operation succeeded |
| `1` | `SEVM_HALTED` | Execution stopped cleanly via `HALT` or top-level `RET` |
| `2` | `SEVM_ERR_INVALID_BINARY` | Corrupt header, bad magic (`SEVM`), or unsupported format version |
| `3` | `SEVM_ERR_INVALID_SIGNATURE` | Code signature verification failed |
| `4` | `SEVM_ERR_UNRESOLVED_SYMBOL` | Missing imported library, function, or global |
| `5` | `SEVM_ERR_OUT_OF_BOUNDS` | `MemPtr` slot invalid or offset + length exceeds slot size |
| `6` | `SEVM_ERR_READONLY_WRITE` | Attempted write to `Code Section` or `SYM_FLAG_READONLY` slot |
| `7` | `SEVM_ERR_TRAP` | Runtime fault (division by zero, stack overflow, unknown opcode/syscall) |
| `8` | `SEVM_YIELDED` | A host function suspended the CPU |
| `9` | `SEVM_ERR_OUT_OF_MEMORY` | The host allocator failed |
| `10` | `SEVM_ERR_INVALID_ARGUMENT` | Wrong use of the host API |

## Core APIs

The authoritative declarations are in [sevm.h](../src/SEVM/include/sevm.h). Handles are opaque and returned through out pointers.

| Area | Functions |
| :--- | :--- |
| VM | `SEVM_CreateVM`, `SEVM_CreateVMEx` (allocator and mutex hooks, limits), `SEVM_DestroyVM`, `SEVM_GetLastError`, `SEVM_SetPanicHandler`, `SEVM_RequestStop` |
| Host functions | `SEVM_SetSyscall`, `SEVM_RegisterNative` (`SYM_NATIVE`) |
| Modules | `SEVM_LoadModule`, `SEVM_SetModuleResolverFunc`, `SEVM_SetSignatureVerifier`, `SEVM_GetModuleName`, `SEVM_GetEntryPoint`, `SEVM_FindSymbol` |
| CPUs | `SEVM_CreateVM_CPU` (no stack), `SEVM_PrepareCall` (with the default stack), `SEVM_PrepareCallEx`, `SEVM_DestroyVM_CPU`, `SEVM_GetLastErrorCPU`, `SEVM_GetStackTrace` |
| Calls | `SEVM_Call`, `SEVM_CallPtr`, `SEVM_CallCoroutine`, `SEVM_CallNested`, `SEVM_BeginCall`, `SEVM_Step`, `SEVM_Run`, `SEVM_GetExitCode`, `SEVM_Trap`, `SEVM_Throw`, `SEVM_GetUncaughtType`, `SEVM_GetUncaughtMessage` |
| Registers | `SEVM_GetRegValuePtr`, `SEVM_GetRegValue_<T>`, `SEVM_SetRegValue_<T>` |
| Memory | `SEVM_AllocMem`, `SEVM_ReAllocMem`, `SEVM_FreeMem`, `SEVM_GetMemSize`, `SEVM_MemMap`, `SEVM_GetMemSlotCount`, `SEVM_GetMemNextSlotID` |
| Memory access | `SEVM_GetMemValuePtr` (read only), `SEVM_GetMemValuePtrMut`, `SEVM_GetMemValuePtrWrite` (copy out), `SEVM_WriteMemValuePtr` (copy in), `SEVM_GetMemValue_<T>`, `SEVM_SetMemValue_<T>` |
| [Garbage collector](Tools/GarbageCollector.md#hosts), can be left out of the build | `SEVM_EnableGC`, `SEVM_ConfigureGC`, `SEVM_StepGC`, `SEVM_AllocGCObject`, `SEVM_CollectGarbage`, `SEVM_ResetGCStack`, `SEVM_NewGCHandle`, `SEVM_AllocGCHandle`, `SEVM_GetGCHandle`, `SEVM_FreeGCHandle`, `SEVM_GetGCInfo` |
| [Emulated threads](#emulated-threads), can be left out of the build | `SEVM_EnableEmulatedThreads`, `SEVM_RunThreads`, `SEVM_GetThreadId`, `SEVM_EndThreads` |
| Concurrency | `SEVM_PinMem`, `SEVM_UnpinMem`, `SEVM_EnterBlocking`, `SEVM_ExitBlocking` |

### ABI

`SEVM_ABI_VERSION` is the number that `SEVM_GetAbiVersion()` returns. It changes when a function, a structure, a constant or a callback changes in a way that breaks compiled callers. Adding a function does not change it. New members of `SEVM_Config` go to its end, and `struct_size` tells which ones the caller knows. `memory_limit`, `mutex_wait` and `mutex_wake` are such members. `tests/bindings` checks the names that the shared library exports, every type and every constant. The bindings refuse a library with another ABI version.

### Calls

Every CPU has a *host frame*. Arguments are set in its `r0`-`r15` with `SEVM_SetRegValue_<T>`. After the call its `r0` holds the result. `SEVM_Call` never destroys the CPU, so the result, and data on the stack, can be read until the caller uses `SEVM_DestroyVM_CPU` or makes another call.

```c
SEVMCpu* cpu;
SEVM_PrepareCall(vm, &cpu);
SEVM_SetRegValue_int32(cpu, 0, 20);
if (SEVM_Call(cpu, "fib") == SEVM_OK)
    printf("%d\n", SEVM_GetRegValue_int32(cpu, 0));
SEVM_DestroyVM_CPU(cpu);
```

`SEVM_Call` runs to completion; a host function that yields inside it traps. `SEVM_CallCoroutine` returns `SEVM_YIELDED` instead and is continued with `SEVM_Run` or `SEVM_Step`.

### Threads

With the mutex hooks set, different CPUs of one VM can run on different threads. One CPU must never be used by two threads at once. Memory released by one CPU is kept until no other CPU can still be using it. Host functions that block must pin the guest memory they use and call `SEVM_EnterBlocking`. The garbage collector stops all other CPUs, see [Stopping threads](Tools/GarbageCollector.md#threads). Data races between guest threads give unspecified values, but never corrupt the host.

### Emulated threads

A host without threads of its own, or that does not want them, can let the VM emulate them: `SEVM_EnableEmulatedThreads(vm, &config)` before any CPU runs. All CPUs then take turns on the one thread of the host that calls the VM. Each runs a *slice* of instructions, 1000 by default, and then the next one in the list goes on. The guest is not asked, so a loop without end does not stop the others.

```c
SEVM_ThreadConfig config = { sizeof config };
config.clock = nanoseconds; /* optional, for sleeping and waiting with a limit */
config.sleep = sleep_for;   /* optional, called when every thread waits */
SEVM_EnableEmulatedThreads(vm, &config);
```

Guests get the syscalls `0x0006` (threads, locks, thread-local values), `0x0007` (atomic operations) and, if there is a clock, `0x0005:0x03` (`nanosleep`), with the numbers and results of [`sevm-urt`](Tools/URT-SYSCALLS.md#0x0006-thread). A compiled program runs with both. The VM itself uses no function of the operating system.

There are two ways to run the threads:

| Function | Runs | Returns |
| :--- | :--- | :--- |
| `SEVM_Call`, `SEVM_CallPtr` | This CPU and the threads that the guest started. CPUs of other calls of the host wait | When the called function returns. Threads that are left stop where they are, and go on with the next call |
| `SEVM_RunThreads(vm, rounds)` | All CPUs with an unfinished call, also those that the host began with `SEVM_BeginCall` | After this number of rounds, or with 0 when all are finished. For hosts with a loop of their own, such as a game |

`SEVM_RunThreads` returns `SEVM_OK` if there is more to run, `SEVM_YIELDED` if every CPU waits, for a time, a lock or because its host function yielded, and `SEVM_HALTED` if nothing is left. `SEVM_Step` and `SEVM_Run` still run one CPU alone. They return `SEVM_YIELDED` while it waits.

- **Order:** it depends only on the program, the slice and the clock. Without waiting for a time, two runs are the same. A lock goes to the thread that has waited longest.
- **Errors:** a trap in any thread ends the call, with `thread 3: ` in front of the message, and removes the threads of the guest. If every thread waits for another one, the call ends with the trap `deadlock`. With threads of the system, such a program would hang.
- **The end of a program:** `HALT` ends only its own thread. A host function that ends the whole program, such as `core.exit`, returns `SEVM_EndThreads(cpu, code)`.
- **Host functions** hold up all threads until they return. One that must wait should return `SEVM_YIELDED`, in calls that `SEVM_RunThreads` drives. The CPU of a guest thread belongs to the VM: `SEVM_GetUserData` gives `NULL`, and it is gone when the thread ends.
- **`SEVM_CallNested`:** guest code that a host function calls runs without turns. It can sleep and take free locks. Waiting for another thread in there is a trap.
- **One thread of the host at a time** may use the VM. For work on several processors, use the mutex hooks instead.
- **Limits:** 256 threads (`max_threads`), 16 MiB of stack for each, 65536 locks and other objects.

The CMake option `SEVM_SCHEDULER=OFF`, which defines `SEVM_NO_SCHEDULER`, leaves the scheduler out. `SEVM_EnableEmulatedThreads` then fails with `SEVM_ERR_INVALID_ARGUMENT`.

# Tools

### Stack traces

`SEVM_GetStackTrace` gives the host a line `  at module!function+0x10` for each frame, innermost first. Without a symbol, the line has the offset in the module. With [source lines](#source-lines), it ends with ` in Game/Items.cs:16`.

Guests get the same from syscalls that every VM has, in the namespace `0x00F1`, which also has those for [exceptions and the host](#exceptions-and-the-host). A host can replace them with `SEVM_SetSyscall`. A wrong number of arguments traps.

| `fn_id` | Function | Result |
| :--- | :--- | :--- |
| `0x01` | `trace(buf, count)` | Writes the code address of each frame as `uint64`, innermost first, at most `count`. Returns the number of frames. The first one is the function with the syscall |
| `0x02` | `symbol(address, buf, len)` | Writes at most `len` bytes of the text for such an address, without a NUL. Returns the length of the whole text, or 0 if there is no code at the address |
| `0x03` | `thrown(part, buf, len)` | Writes at most `len` bytes of the type name (part 0) or the message (part 1) of the last exception from `SEVM_Throw` on this CPU. Returns the length of the whole text. Any other part traps |
| `0x04` | `uncaught(type, type_len, message, message_len)` | Tells the host which exception ends the program, before the call of `panic`. Texts above 64 KiB are cut. No result |

### Exceptions and the host

- **`SEVM_Throw(cpu, type, message)`** in a host function throws an exception at the instruction that called it. If a frame has a [handler](INSTRUCTIONS.md#exceptions-exc), it receives the value 3, and reads the texts with `thrown`. Without a handler, the call ends with `SEVM_ERR_TRAP` and the message `Unhandled exception. type: message`. If the host function traps after it, the trap wins.
- **`SEVM_Trap`** and every other error of a host function end the call, and no guest can catch them.
- **`SEVM_GetUncaughtType` and `SEVM_GetUncaughtMessage`** return the exception that ended the last call on the CPU: one from `SEVM_Throw`, or what the guest reported with `uncaught`. They return `NULL` if there was none. The panic handler can use them too. If a [guest thread](#emulated-threads) ends the program, the CPU of the call has the texts. A host with its own loop over `SEVM_RunThreads` gets them only in the panic handler, because the CPU of the thread is gone afterwards.
- The texts come from the guest. Do not use them for decisions about security.

### Source lines

A module can say where its code comes from. The table is an ordinary read-only global with the name `$lines`, so the binary format does not change, and a VM that does not know it ignores it. `sevmciltc --source-lines` makes it, `sevmasm link` joins the tables of all objects, and `--strip-locals` keeps it. All numbers are `uint32`:

| Part | Content |
| :--- | :--- |
| Header | Version `1`, number of files, number of rows |
| Files | For each, the distance of its name from the start of the table. The name is UTF-8 and ends with NUL |
| Rows | Code offset, number of the file, line. A row is valid up to the next one. Line 0: not known |
| Names | |

The rows are in the order of their code offsets. The VM reads the table only for a stack trace. It checks every number, and leaves the line out if one is wrong.

## Assembler

A assembler that take `ASSEMBLY.md` as reference. The assembler and linker are written in C# and share the SEF reader/writer and instruction codec with the CIL transpiler.

## CIL transpiler

See [CILTranspiler.md](./Tools/CILTranspiler.md). It's a CIL transpiler that compiles compiled .NET assemblies

## sevm-urt

`sevm-urt` is the reference PC host runtime for Windows, Linux, and macOS (`x86_64` / `arm64`). It embeds the portable C99 `libsevm` core and exposes native OS/library FFI (P/Invoke) via a dedicated `SYSCALL` (`0x26`) namespace (`ns_id = 0x0010`) backed by `libffi` and platform dynamic loaders (`LoadLibrary`/`dlopen`).

### FFI Syscall Interface (`ns_id = 0x0010`)

| `fn_id` | Operation | Input Registers | Return (`ret_reg`) |
| :--- | :--- | :--- | :--- |
| `0x0001` | `ffi_load_lib` | `r0`: `MemPtr` to NUL-terminated UTF-8 library path/name | `uint64` `lib_handle` (`0` on failure) |
| `0x0002` | `ffi_bind_fn` | `r0`: `lib_handle`<br>`r1`: `MemPtr` to NUL-terminated UTF-8 C symbol name<br>`r2`: `uint8` return `dtype` (not `0x0B`)<br>`r3`: `MemPtr` to parameter `dtype` bytes, terminated by `0x00` | `uint64` `call_id` (`0` on failure) |
| `0x0003` | `ffi_invoke` | `r0`: `call_id`<br>`r1..r14`: direct arguments `0..13`<br>`r15`: overflow `MemPtr` (when total args $> 15$) | Native return value packed into `uint64` |
| `0x0004` | `ffi_create_closure` | `r0`: SEVM function `MemPtr`<br>`r1`: `uint8` return `dtype`<br>`r2`: `MemPtr` to parameter `dtype` bytes, terminated by `0x00` | `uint64` native C callback pointer (`0` on failure) |
| `0x0005` | `ffi_free_lib` | `r0`: `lib_handle` | `0` |
| `0x0006` | `ffi_map` | `r0`: `uint64` native address<br>`r1`: length in bytes | `MemPtr` to the mapped native memory (`0` on failure) |
| `0x0007` | `ffi_unmap` | `r0`: `MemPtr` returned by `ffi_map` | `0` |
| `0x0008` | `ffi_free_closure` | `r0`: native callback pointer | `0` |

### Marshaling & Runtime Rules
- **Primitives (`0x01`–`0x0A`):** Unpacked from 64-bit SEVM registers into native ABI integer/float slots via `ffi_call`.
- **Pointers (`0x0B` `MemPtr`):** `0` maps to `NULL`. Non-null `MemPtr`s resolve via `SEVM_GetMemValuePtr` and are passed exactly as given. The runtime cannot tell strings from raw buffers, so the caller passes the address of the data itself; the CIL transpiler adds `4` to skip the length header of `string` and `T[]` arguments.
- **Returned native pointers:** Returned as plain `uint64` addresses, because their size is unknown. The guest maps them with a known length via `ffi_map`. Return `dtype` `0x0B` is rejected by `ffi_bind_fn`. `0x00` means no result.
- **Calling Convention Offset:** Because `r0` carries `call_id` in `0x0010:0x0003`, user arguments occupy `r1..r14` (14 direct registers), with arguments `14..N-1` passed via an `ALLOC`-backed overflow buffer in `r15`.
- **Closures:** Parameters and results use dtypes `0x01`–`0x0A`; native pointers arrive as `uint64`. With more than 16 parameters, the overflow buffer follows the usual calling convention, and the runtime frees it. A closure called on a guest's thread runs on that thread's CPU. On a thread created by native code, every call gets a CPU of its own. A trap or `HALT` in a closure ends the process, because native frames cannot be unwound.
- **Failures:** A library or function that does not exist and an unsupported dtype give `0`. An invalid or freed handle and a wrong number of arguments trap.
- **Lifetime:** `ffi_free_lib` invalidates the library's `call_id`s; calls that are still running finish first. Guest memory passed as a pointer cannot be released before the call returns; native code must not keep the address after that.
- **Sandboxing:** Namespace `0x0010` is disabled by default (trapping with `SEVM_ERR_TRAP`) and enabled explicitly via CLI/host configuration (`--allow-ffi`).