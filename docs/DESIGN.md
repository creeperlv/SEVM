# DESIGN

*SEVM* stands for Simple Embeddable VM

# GOAL

The goal of SEVM is aim on being an embeddable vm that can be embedded into C, C#, Java applications.

# Platform

Goal is for the core vm library to be completely portable C code and at least compatible with GCC, MSVC and CLANG.

## Bindings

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

Special mem ids: 0 is always for stack memory on each VMCpu. 0xFFFF_FFFF is the first loaded module, and later loaded are in id that is last module id -1. Thus anything other than mem id = 0 is shared with all CPUs in a VM instance.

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

CodeSign will hash everything from header to the byte before code signature section.

## Symbol Table Entry

| Name | Length + Type | Notes |
|-|-|-|
| Name | 8 bytes, uint64 | offset in data section, null-terminate c-style string|
| Type | 2 bytes, uint16 | Type of the symbol |
| `Flags` | 2 bytes, `uint16` | Bitmask for visibility and linkage (`LOCAL`, `EXPORT`, `IMPORT`, `WEAK`, `CONST`). |
| `ModuleIndex` | 4 bytes, `uint32` | **If `IMPORT` flag is set:** 0-based index into this Symbol Table pointing to the `SYM_LIBRARY` entry this symbol belongs to.<br> <br>**If defined locally:** `0xFFFFFFFF` (`UINT32_MAX`). |
| `SectionOffset` | 8 bytes, `uint64` or `memptr` | **If `SYM_FUNCTION` (local):** Byte offset from the start of `Code Section`.<br> <br>**If `SYM_GLOBAL` (local):** Byte offset from the start of `Data Section`.<br> <br>**If `IMPORT` or `SYM_LIBRARY`:** `0` at rest; patched by the VM loader at runtime with the resolved VM address or library handle. |

## Relocation Table Entry

| Offset | Name | Length + Type | Notes |
| --- | --- | --- | --- |
| `0` | `DataOffset` | 4 bytes, `uint32` | Byte offset inside this module's `Data Section` where the 8-byte `(SlotID, Offset)` pointer sits. |
| `4` | `SymbolIndex` | 4 bytes, `uint32` | Index into this module's Symbol Table whose resolved runtime `(SlotID, Offset)` should be written at `DataOffset`. *(If `0xFFFFFFFF`, simply replace the existing `SlotID` at `DataOffset` with this module's assigned `DataSlotID`—useful for anonymous strings without creating symbol entries).* |
| `8` | `Addend` | 4 bytes, `uint32` | Optional byte offset added to `Symbol.Pointer.Offset` (e.g., pointing to `my_global_struct + 16`). `0` for direct pointers. |

Relocation overwrites the placeholder SlotID (and resolves SymbolIndex pointers) with the runtime-assigned SlotID and offset.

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

## Core APIs
``` c
- SEVM_CreateVM(SEVM* ptr)
- SEVM_CreateVM_CPU(SEVM* vm, SEVMCpu* ptr) // ptr is the pointer recieve the created cpu.
- SEVM_DestroyVM_CPU(SEVMCpu* cpu)
- SEVM_Step(SEVMCpu* cpu)
- SEVM_PrepareCall(SEVM* vm, SEVMCpu* ptr) // ptr is the pointer recieve the created cpu. Preparing a Call will create a cpu, create a default `stack` memory block.
- SEVM_Call(SEVMCpu* ptr, char* func_name) // CPU will be automatically released/destroied after the call is finished.
- SEVM_CallCorroutine(SEVMCpu* ptr, char* func_name) // CPU will be NOT automatically released/destroied after the call is finished.
- SEVM_LoadModule
- SEVM_SetSyscall
- SEVM_SetPanicHandler(SEVM* vm, panic_handler handler);//handler is a function pointer
- SEVM_DestroyVM(SEVM* vm)
- SEVM_GetLastError(const SEVM* vm): const char*
- SEVM_GetLastErrorCPU(const SEVMCpu* vm): const char*
- SEVM_AllocMem(SEVMCpu* cpu, uint32_t size)
- SEVM_ReAllocMem(SEVMCpu* cpu, uint64_t ptr,uint32_t size)
- SEVM_GetMemSize(SEVMCpu* vm, uint64_t ptr)
- SEVM_FreeMem(SEVMCpu* vm, uint64_t ptr) // Only remove the reference to the memory region if the target mem block is mapped and the free_mem_handler will be called.
- SEVM_SetModuleResolverFunc
- SEVM_GetMemValuePtr(SEVMCpu* vm, uint64 ptr): void*
- SEVM_GetMemValuePtrWrite(SEVMCpu*vm, uint64 ptr, uint16 length, uint8_t* rec_ptr)
- SEVM_GetMemValue<T>(SEVMCpu* vm, uint64 ptr): <T>
- SEVM_WriteMemValuePtr(SEVMCpu* vm, uint64 vmptr, void* ptr, uint32 length)
- SEVM_GetRegValuePtr(SEVMCpu* vm, uint8 id): void*
- SEVM_GetRegValue<T>(SEVMCpu* vm, uint8 id): <T>
- SEVM_GetMemSlotCount(SEVMCpu*vm)
- SEVM_GetMemNextSlotID(SEVMCpu*vm, int current_id)
- SEVM_MemMap(SEVM* vm, void* ptr, uint32_t len, free_mem_handler handler): uint32 // mapped mem id, which map a region of memory to VM.
```

# Tools

## Assembler

A assembler that take `ASSEMBLY.md` as reference

## CIL transpiler

See [CILTranspiler.md](./Tools/CILTranspiler.md). It's a CIL transpiler that compiles compiled .NET assemblies

## sevm-pc-rt

`sevm-pc-rt` is the reference PC host runtime for Windows, Linux, and macOS (`x86_64` / `arm64`). It embeds the portable C99 `libsevm` core and exposes native OS/library FFI (P/Invoke) via a dedicated `SYSCALL` (`0x26`) namespace (`ns_id = 0x0010`) backed by `libffi` (or `dyncall`) and platform dynamic loaders (`LoadLibrary`/`dlopen`).

### FFI Syscall Interface (`ns_id = 0x0010`)

| `fn_id` | Operation | Input Registers | Return (`ret_reg`) |
| :--- | :--- | :--- | :--- |
| `0x0001` | `ffi_load_lib` | `r0`: `MemPtr` to UTF-8 library path/name | `uint64` `lib_handle` (`0` on failure) |
| `0x0002` | `ffi_bind_fn` | `r0`: `lib_handle`<br>`r1`: `MemPtr` to UTF-8 C symbol name<br>`r2`: `uint8` return `dtype`<br>`r3`: `MemPtr` to `uint8[]` parameter `dtype`s | `uint64` `call_id` (`0` on failure) |
| `0x0003` | `ffi_invoke` | `r0`: `call_id`<br>`r1..r14`: direct arguments `0..13`<br>`r15`: overflow `MemPtr` (when total args $> 15$) | Native return value packed into `uint64` |
| `0x0004` | `ffi_create_closure` | `r0`: SEVM function `MemPtr`<br>`r1`: `uint8` return `dtype`<br>`r2`: `MemPtr` to `uint8[]` parameter `dtype`s | `uint64` native C callback pointer (`0` on failure) |
| `0x0005` | `ffi_free_lib` | `r0`: `lib_handle` | `0` |

### Marshaling & Runtime Rules
- **Primitives (`0x01`–`0x0A`):** Unpacked from 64-bit SEVM registers into native ABI integer/float slots via `ffi_call`.
- **Pointers & Strings (`0x0B` `MemPtr`):** `0` maps to `NULL`. Non-null `MemPtr`s resolve via `SEVM_GetMemValuePtr` (adding `+ 4` for SEVM length-prefixed strings so native C receives the null-terminated `const char*` directly). Returned native pointers are wrapped with `SEVM_MemMap`.
- **Calling Convention Offset:** Because `r0` carries `call_id` in `0x0010:0x0003`, user arguments occupy `r1..r14` (14 direct registers), with arguments `14..N-1` passed via an `ALLOC`-backed overflow buffer in `r15`.
- **Sandboxing:** Namespace `0x0010` is disabled by default (trapping with `SEVM_ERR_TRAP`) and enabled explicitly via CLI/host configuration (`--allow-ffi`).