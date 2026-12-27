# Instructions

Generally, each instruction in the VM is 64-bit long, some with blank padding, but for instruction that sets register data, they are 128-bit for alignment as they can contain 64-bit data.

The first byte for each instruction entry is the id for the instruction.

# Registers

256 addressable 64-bit general-purpose registers (`r0`–`r255`), addressed via 1-byte register IDs.

# Data Types

| Value | Type | Size (bytes) |
| :--- | :--- | :--- |
| `0x00` | `void` / none | 0 |
| `0x01` | `int8` | 1 |
| `0x02` | `int16` | 2 |
| `0x03` | `int32` | 4 |
| `0x04` | `int64` | 8 |
| `0x05` | `uint8` | 1 |
| `0x06` | `uint16` | 2 |
| `0x07` | `uint32` | 4 |
| `0x08` | `uint64` | 8 |
| `0x09` | `single` (IEEE 754 float32) | 4 |
| `0x0A` | `double` (IEEE 754 float64) | 8 |
| `0x0B` | `memptr` (`slot:32 | offset:32`) | 8 |

A `memptr` is the 64-bit value `(slot << 32) | offset`. In little-endian memory the offset is in bytes 0-3 and the slot in bytes 4-7.

# General Rules

- **Canonical registers:** Instructions read only the low `size(dtype)` bytes of a register and always write canonical values: signed types sign-extended, unsigned types zero-extended, `single` in the low 32 bits with the rest zero.
- **Integers** wrap around. `MIN / -1` is `MIN`, `MIN % -1` is `0`. Division and modulo by zero trap. Shift counts are masked to the type width. Integer `pow` wraps; a negative exponent gives `0`, except for the bases `1` and `-1` (base `0` traps as a division by zero).
- **Floats** follow IEEE 754. `min` and `max` return NaN if an operand is NaN. Comparisons with NaN are false, except `neq`. Functions such as `sin` and `pow` are not bit-identical across platforms.
- **Illegal combinations** of operation and data type, such as `and` on `double` or anything on `void`, trap.
- **PC** must be 8-byte aligned and inside the code section. Running past the end traps.
- **Padding** is ignored by the VM and should be zero.

# Misc

## NOP

opcode: 0

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x00` |
| `1..7` | `padding` | `0x00` |

## HALT
`opcode: 0x0F` (64-bit) : Stops VM execution and returns `r0` as exit code.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x0F` |
| `1..7` | `padding` | `0x00` |

# Math

## 2-operand math operation

opcode: 1 (64-bit) : Computes `v = l <op> r` using the specified type.

| byte | name | desc| 
| - | - | -| 
| 0 | opcode | |
| 1 | math2op | the operation |
| 2 | data type |
| 3 | l register id |
| 4 | r register id |
| 5 | v register id |
| 6..7 | padding |

### Math 2 Operations

| Value | Op | Notes |
| :--- | :--- | :--- |
| `0x01` | `add` | Supports `memptr` (`memptr + int` advances `offset`) |
| `0x02` | `sub` | Supports `memptr` (`memptr - int`). For the distance of two pointers into the same slot, use `sub` with `int64` |
| `0x03` | `mul` | |
| `0x04` | `div` | Traps on integer division by zero |
| `0x05` | `mod` | Remainder (`fmod` for `single`/`double`) |
| `0x06` | `pow` | Power |
| `0x07` | `atan2` | Float/double only |
| `0x08` | `max` | |
| `0x09` | `min` | |
| `0x0A` | `and` | Bitwise AND (integer types) |
| `0x0B` | `or` | Bitwise OR (integer types) |
| `0x0C` | `xor` | Bitwise XOR (integer types) |
| `0x0D` | `shl` | Shift left (integer types) |
| `0x0E` | `shr` | Logical/arithmetic shift right (based on signed/unsigned `dtype`) |

## 1-operand math operation

opcode: 2

| byte | name | desc| 
| - | - | -| 
| 0 | opcode | |
| 1 | math1op | the operation |
| 2 | data type |
| 3 | src register id |
| 4 | tgt register id |

### Math 1 Operations

| Value | Op | Notes |
| :--- | :--- | :--- |
| `0x01` | `neg` | Arithmetic negation (`-src`) |
| `0x02` | `abs` | Absolute value |
| `0x03` | `not` | Bitwise NOT (`~src`, integer types) |
| `0x04` | `sqrt` | Square root (`single`/`double`) |
| `0x05` | `sin` | Sine (`single`/`double`) |
| `0x06` | `cos` | Cosine (`single`/`double`) |
| `0x07` | `tan` | Tangent (`single`/`double`) |
| `0x08` | `floor` | Floor (`single`/`double`) |
| `0x09` | `ceil` | Ceiling (`single`/`double`) |
| `0x0A` | `round` | Round to nearest, halves to even (`single`/`double`) |

## Type Cast / Convert
`opcode: 0x03` (64-bit) : Converts `src_reg` from `src_dtype` to `dst_dtype` in `dst_reg`. Float to integer truncates and saturates, NaN becomes `0`. `memptr` converts like `uint64`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x03` |
| `1` | `src_dtype` | Source data type code |
| `2` | `dst_dtype` | Destination data type code |
| `3` | `src_reg` | Source register ID |
| `4` | `dst_reg` | Destination register ID |
| `5..7` | `padding` | `0x00` |

# Registers & Memory (`MemPtr`)

## Move Register
`opcode: 0x10` (64-bit) : Copies raw 64-bit register value `dst = src`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x10` |
| `1` | `src_reg` | Source register ID |
| `2` | `dst_reg` | Destination register ID |
| `3..7` | `padding` | `0x00` |

## Set Register Immediate (128-bit)
`opcode: 0x11` (**128-bit**) : Loads a literal of up to 64 bits into `dst_reg`. Bytes beyond `length` are zero. A `length` above 8 traps.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x11` |
| `1` | `dst_reg` | Destination register ID |
| `2` | `length` | The length of data to copy |
| `3..7` | `padding` | `0x00` |
| `8..<length>` | `payload` | 64-bit immediate value (int64, uint64, double bits, or packed MemPtr) |
| `rest`| `padding` | |

## Load Symbol Address
`opcode: 0x12` (64-bit) : Loads the resolved runtime `MemPtr` of Symbol Table entry `sym_idx` into `dst_reg`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x12` |
| `1` | `dst_reg` | Destination register ID (receives `MemPtr`) |
| `2..3` | `padding` | `0x00` |
| `4..7` | `sym_idx` | `uint32` index into the module's Symbol Table |

## Memory Load (`dst = *(ptr + offset)`)
`opcode: 0x13` (64-bit) : Reads a value of `dtype` from `MemPtr` in `ptr_reg` plus signed `offset16`. Traps on out-of-bounds or null slot.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x13` |
| `1` | `dtype` | Data type to read (`0x01`–`0x0B`) |
| `2` | `ptr_reg` | Register holding base `MemPtr` |
| `3` | `dst_reg` | Destination register ID |
| `4..5` | `offset16` | `int16` immediate byte offset added to `ptr_reg.offset` |
| `6..7` | `padding` | `0x00` |

## Memory Store (`*(ptr + offset) = src`)
`opcode: 0x14` (64-bit) : Writes a value of `dtype` from `src_reg` into `MemPtr` in `ptr_reg` plus signed `offset16`. Traps if slot is read-only (`Code` or `READONLY` global) or out-of-bounds.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x14` |
| `1` | `dtype` | Data type to write (`0x01`–`0x0B`) |
| `2` | `ptr_reg` | Register holding base `MemPtr` |
| `3` | `src_reg` | Source register holding value to write |
| `4..5` | `offset16` | `int16` immediate byte offset added to `ptr_reg.offset` |
| `6..7` | `padding` | `0x00` |

## Allocate Memory Slot (`ALLOC`)
`opcode: 0x15` (64-bit) : Allocates `size_reg` bytes in a new VM memory slot and writes `(new_slot_id, 0)` `MemPtr` to `dst_reg`. The memory is zeroed. Size 0 gives a valid empty slot. Writes `0` if the memory is not available or the size exceeds `0xFFFFFFFF`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x15` |
| `1` | `size_reg` | Register holding `uint64` byte count to allocate |
| `2` | `dst_reg` | Destination register receiving `MemPtr` |
| `3..7` | `padding` | `0x00` |

## Free Memory Slot (`FREE`)
`opcode: 0x16` (64-bit) : Releases the heap slot referenced by `ptr_reg` (traps if `ptr_reg.offset != 0` or slot is the stack or a static Code/Data section). Freeing null does nothing.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x16` |
| `1` | `ptr_reg` | Register holding `MemPtr` to free |
| `2..7` | `padding` | `0x00` |

## Reallocate Memory Slot (`REALLOC`)

`opcode: 0x18` (64-bit): Reallocate a memory block. The slot id does not change, so existing pointers stay valid. Added bytes are zero. A null `src_reg` works like `ALLOC`. On failure the result is `0` and the old block is unchanged. Traps if the offset is not 0 or the slot was not created by `ALLOC`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x18` |
| `1` | `src_reg` | Register holding `MemPtr` to realloc |
| `2` | `size_reg` | Register holding `uint64` byte count to allocate |
| `3` | `dst_reg` | Destination register receiving `MemPtr` |
| `4..7` | `padding` | `0x00` |

## Memory Copy

`opcode: 0x17` (64-bit):  Copy a block of memory. The ranges may overlap. Both are checked before anything is written. Length 0 never traps.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x17` |
| `1` | `src_mem_ptr` in reg id | Register holding source memory pointer |
| `2` | `dst_mem_ptr` in reg id | Register holding destination memory pointer |
| `3` | `length` in reg id | Register holding the length of memory to copy |
| `4..7` | `padding` | `0x00` |


---

# Control Flow & Calls

## Compare (`dst = lhs <cmp> rhs ? 1 : 0`)
`opcode: 0x20` (64-bit) : Compares `lhs_reg` and `rhs_reg` as `dtype`, storing `1` or `0` in `dst_reg`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x20` |
| `1` | `cmp_op` | `0x01`=eq, `0x02`=neq, `0x03`=lt, `0x04`=lte, `0x05`=gt, `0x06`=gte |
| `2` | `dtype` | Data type code (`0x01`–`0x0B`) |
| `3` | `lhs_reg` | Left operand register ID |
| `4` | `rhs_reg` | Right operand register ID |
| `5` | `dst_reg` | Destination boolean register ID (`0` or `1`) |
| `6..7` | `padding` | `0x00` |

## Unconditional Jump (`JMP`)
`opcode: 0x21` (64-bit) : Adds signed 32-bit byte offset `rel_offset` to `PC`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x21` |
| `1..3` | `padding` | `0x00` |
| `4..7` | `rel_offset` | `int32` byte offset relative to the start of this instruction |

## Conditional Jump (`JMP_IF`)
`opcode: 0x22` (64-bit) : If `cond_reg != 0` (or `== 0` when `invert == 1`), adds `rel_offset` to `PC`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x22` |
| `1` | `cond_reg` | Register tested for truthiness |
| `2` | `invert` | `0` = jump if non-zero (`JNZ`), `1` = jump if zero (`JZ`) |
| `3` | `padding` | `0x00` |
| `4..7` | `rel_offset` | `int32` byte offset relative to the start of this instruction |

## Call Symbol (`CALL_SYM`)
`opcode: 0x23` (64-bit) : Invokes local, imported, or native function at Symbol Table index `sym_idx`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x23` |
| `1` | `arg_count` | Number of arguments passed in `r0..r(arg_count-1)` |
| `2` | `ret_reg` | Register in caller frame to receive the callee's `r0` return value |
| `3` | `padding` | `0x00` |
| `4..7` | `sym_idx` | `uint32` index into the module's Symbol Table |


## Indirect Call via `MemPtr` (`CALL_PTR`)
`opcode: 0x24` (64-bit) : Invokes function pointed to by `MemPtr` in `fn_ptr_reg` (for function pointers / vtables).

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x24` |
| `1` | `arg_count` | Number of arguments passed in `r0..r(arg_count-1)` |
| `2` | `ret_reg` | Register in caller frame to receive return value |
| `3` | `fn_ptr_reg` | Register holding target function `MemPtr` |
| `4..7` | `padding` | `0x00` |

## Return (`RET`)
`opcode: 0x25` (64-bit) : Pops current call frame and copies `val_reg` into caller's `ret_reg`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x25` |
| `1` | `val_reg` | Register holding return value (`0` if void; the caller then treats its `ret_reg` as clobbered) |
| `2..7` | `padding` | `0x00` |

## System Call (`SYSCALL`)
`opcode: 0x26` (64-bit) : Invokes a host-registered callback identified by `ns_id:fn_id`, passing `arg_count` arguments from `r0..r(arg_count-1)` and writing the return value into `ret_reg`. Traps if `ns_id` is `0x0000`, unregistered, or if the host handler returns an error status.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x26` |
| `1` | `arg_count` | Number of arguments passed in `r0..r(arg_count-1)` |
| `2` | `ret_reg` | Register in caller frame to receive the host return value (ignored if host returns void) |
| `3` | `padding` | `0x00` |
| `4..5` | `ns_id` | `uint16` host namespace ID (`0x0000` reserved/invalid; `0x0001`–`0x00EF` SEVM standard runtime; `0x00F0`–`0x00FF` parts of the VM itself, now `0x00F0`, the [garbage collector](Tools/GarbageCollector.md#syscalls), and `0x00F1`, [stack traces and exceptions](DESIGN.md#stack-traces); `0x0100`–`0xFFFF` host application) |
| `6..7` | `fn_id` | `uint16` function ID within `ns_id` |

## Syscall Test (`SYSCALLT`)
`opcode: 0x27` (64-bit) : Writes `1` into `dst_reg` if the syscall `ns_id:fn_id` is registered, otherwise `0`. It never traps and does not call the host. With it, a guest can use optional host functions. Namespace `0x0000` has no syscalls, so the result is `0`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x27` |
| `1` | `dst_reg` | Register to receive `1` or `0` |
| `2..3` | `padding` | `0x00` |
| `4..5` | `ns_id` | `uint16` host namespace ID |
| `6..7` | `fn_id` | `uint16` function ID within `ns_id` |

## System Call by Register (`SYSCALLR`)
`opcode: 0x28` (64-bit) : The same as `SYSCALL`, with the IDs in registers. They are read as `uint64` before the call. A value above `0xFFFF` is not cut off: it names an unregistered syscall and traps.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x28` |
| `1` | `arg_count` | Number of arguments passed in `r0..r(arg_count-1)` |
| `2` | `ret_reg` | Register in caller frame to receive the host return value |
| `3` | `ns_reg` | Register holding `ns_id` |
| `4` | `fn_reg` | Register holding `fn_id` |
| `5..7` | `padding` | `0x00` |

## Syscall Test by Register (`SYSCALLRT`)
`opcode: 0x29` (64-bit) : The same as `SYSCALLT`, with the IDs in registers. The result for a value above `0xFFFF` is `0`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x29` |
| `1` | `dst_reg` | Register to receive `1` or `0`; may be the same as `ns_reg` or `fn_reg` |
| `2` | `ns_reg` | Register holding `ns_id` |
| `3` | `fn_reg` | Register holding `fn_id` |
| `4..7` | `padding` | `0x00` |

## Exceptions (`EXC`)
`opcode: 0x2A` (64-bit) : Sets the exception handler of the current call frame, or throws an exception. Byte 1 selects the operation. Any other value traps.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x2A` |
| `1` | `op` | `0x01`=handler, `0x02`=throw |
| `2` | `reg` | Handler: register that receives the exception. Throw: register that holds it |
| `3` | `padding` | `0x00` |
| `4..7` | `rel_offset` | Handler: `int32` byte offset of the handler relative to the start of this instruction. `0` removes the handler, and `reg` is then `0`. Throw: `0` |

An exception is any 64-bit value. The VM does not look at it.

- **Handler:** from now on, an exception in this frame, or in the functions that it calls, continues at the target. Each frame has at most one handler, and a new frame has none. The target is checked when the instruction runs: outside of the code section or not a multiple of 8 traps.
- **Throw:** looks for the innermost frame with a handler, starting with the current one. It drops all frames inside of it, removes its handler, writes the value into `reg` of the handler, and continues at the target. All other registers of this frame keep their values. Without any handler, execution continues after `EXC`, and nothing has changed.
- **Host functions are a border.** The search ends at the first function of a `SEVM_CallNested`.

Two kinds of traps are thrown instead if there is a handler. The value is then a number, and the panic handler of the host is not called:

| Value | Trap |
| :--- | :--- |
| `1` | `LOAD`, `STORE`, `MEMCPY` or `CALL_PTR` with a pointer into the null slot |
| `2` | Integer division by zero in `MATH2` |

A host function can throw an exception with [`SEVM_Throw`](DESIGN.md#exceptions-and-the-host). The value is then `3`, and the guest reads its texts with a syscall.

A pointer into the null slot is below 2³², so these numbers are never the address of an object. All other traps, those of host functions such as `SEVM_Trap`, `HALT`, and `SEVM_RequestStop` end the call without asking a handler.

## Calling Convention

All function invocations (`CALL_SYM`, `CALL_PTR`, `SYSCALL`, and `SYSCALLR`) follow a unified 16-register direct argument convention with memory-backed overflow for calls exceeding 16 arguments:

1. **Frame Isolation:** Each call frame allocates a fresh set of 256 64-bit registers (`r0`–`r255`), zero-initialized on entry.
2. **Direct Arguments (`0`–`16`):**
   - For calls with `arg_count <= 16`, arguments `0..arg_count-1` are copied directly from caller registers `r0..r(arg_count-1)` into callee registers `r0..r(arg_count-1)`.
   - Local variables and temporaries in the callee begin at `r16` (`r16`–`r255`).
3. **Overflow Arguments (`> 16`):**
   - When a function requires $N > 16$ arguments, `arg_count` is set to `16`.
   - The caller passes arguments `0..14` directly in `r0..r14`.
   - The caller allocates a contiguous memory buffer of `(N - 15) * 8` bytes via `ALLOC`, writes arguments `15..N-1` into consecutive 8-byte slots (`offset = (i - 15) * 8`) via `STORE`, and passes the resulting `MemPtr` in `r15`.
   - The callee reads overflow argument `i` (`i >= 15`) via `LOAD [r15 + (i - 15) * 8]`.
   - **Buffer Ownership:** The caller retains ownership of the overflow buffer and is responsible for releasing it via `FREE` after the call returns.
4. **Return Value:**
   - `RET` names the register holding the return value. By convention compilers use `r0`.
   - Upon `RET`, the VM pops the callee frame and copies `val_reg` into the caller's `ret_reg`.
5. **Limits:** An `arg_count` above 16 traps. Exceeding the maximum call depth traps as stack overflow.