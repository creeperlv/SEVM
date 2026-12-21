# DESIGN: Garbage collector (`sevmgc`)

**Status:** planned, nothing is implemented. Tasks: [Phase 7 of the plan](../IMPLEMENTATION_PLAN.md#13-phase-7-sevmgc).

`sevmgc.sevm` is a guest module with a garbage collector. Compiled JavaScript needs it, and C# programs can use it. It is written in C# with raw memory access, translated by `sevmciltc`, and needs no host function except the optional `core.panic`. The VM does not change.

| Property | Choice | Reason |
| :--- | :--- | :--- |
| Algorithm | Mark and sweep, whole heap, stops the program | Simple. Handles cycles |
| Moving | Never | A reference stays valid in registers, and `ref` into an object needs no care |
| Object | One VM block each | The VM checks every access and detects use after free |
| Finding live references | Shadow stack | A guest cannot read the registers of its callers |
| When | Only inside `gc_alloc` and `gc_collect` | Code between them needs no protection |
| Threads | One thread at a time | See [Threads](#threads) |

It knows nothing about C# or JavaScript. Compilers describe their data to it.

## Side table

The collector keeps its data outside of the objects, in a table indexed by the memory id (the high half of a `MemPtr`). An entry has 16 bytes:

| Bytes | Content |
| :--- | :--- |
| 0–7 | Address of the [layout](#layouts), 0 if the collector does not own this block |
| 8–11 | Size of the block |
| 12–15 | Mark bit, flags |

This has three effects:

- **Layouts of objects do not change.** C# strings and arrays keep having no header, so the host reads them as before.
- **A pointer into an object keeps it alive**, because only the memory id counts.
- **Any `MemPtr` may be reported as a reference.** String literals, `Memory.Alloc` blocks, addresses of functions and null have no entry, so the collector skips them.

The VM reuses memory ids once about 1000 are free, so the table stays in proportion to the peak number of blocks. It consists of pages, so that growth does not copy it.

## Layouts

A layout tells where the references are in an object, a stack frame or the static data of a module. It is a read-only global, aligned to 8:

| Bytes | Name | Content |
| :--- | :--- | :--- |
| 0–3 | `fixed_count` | Number of entries for the beginning |
| 4–7 | `repeat_count` | Number of entries for each element, 0 if there are no elements |
| 8–11 | `fixed_size` | Offset of the first element. For a frame: its size |
| 12–15 | `stride` | Size of an element |
| 16… | `entries` | `uint32` each: first the fixed ones, then those of an element |

An entry is the offset of an 8-byte word, with the kind of the word in the highest bit. Offsets are relative to the start of the object or of the element. Elements repeat to the end of the block.

| Kind | Word | Reference if |
| :--- | :--- | :--- |
| 0 | `MemPtr` | The side table has an entry for its memory id |
| 1 | Tagged word | It is at least `0xFFFC_0000_0000_0000`. The memory id is then in the low 32 bits. See [JavaScript values](JSCompiler.md#values) |

Examples: a `string` or `int[]` has no entries at all. A `string[]` has no fixed entries, `fixed_size` 4, `stride` 8 and the entry 0.

## Shadow stack

Each CPU has its own shadow stack, a normal block. Bytes 0–7 of slot 1 hold its address, so generated code finds it at the constant address `0x1_0000_0000`. This is the only use of slot 1. A CPU that has no shadow stack yet reads 0 there.

The stack cannot be in slot 1 itself: a host may create several CPUs and use them in turn, and a collection on one of them must see the references of the others.

| Bytes of the block | Content |
| :--- | :--- |
| 0–7 | Top: address of the first free byte |
| 8… | Frames without gaps |

A frame starts with the address of its layout. The words described there follow. The collector walks from the bottom to the top, using `fixed_size`.

```asm
; enter: a frame with 2 references, 24 bytes
set.uint64 $240 0x100000000
load memptr $240 $241        ; block of the shadow stack
load memptr $241 $242        ; frame = top
sym $240 my_layout
store memptr $242 $240
set.int64 $240 24
math2 add memptr $242 $240 $243
store memptr $241 $243       ; new top
; a reference that must survive a call
store memptr $242 $20 8
; leave
store memptr $241 $242
```

A frame that does not fit traps, because the VM checks the end of the block.

### Rules for compilers

A call *may collect* if it can reach `gc_alloc`. Calls through pointers, into other modules and to the host count as such, unless the compiler knows better.

1. At every call that may collect, each reference that is used **afterwards** must be in the frame. Objects do not move, so nothing has to be loaded again.
2. The **callee** protects its arguments, if it still needs them after such a call.
3. A **syscall** cannot protect anything. The caller keeps the arguments in its frame, because the host may call back into the guest.
4. Words that are not written yet may have values of older frames. That is safe, because a word that is not the address of an object has no effect. It may keep an object longer than necessary.
5. A returned reference is unprotected until the caller stores it.
6. A function without such references needs no frame.
7. Every `RET` restores the top.

A program that breaks rule 1 fails only if a collection happens at that point. Therefore `gc_configure` has a stress mode, which collects at every allocation. All tests also run in it.

## Functions

The module name is `sevmgc`. All sizes are `uint64`.

| Function | Meaning |
| :--- | :--- |
| `gc_alloc(layout, size) -> ptr` | Zeroed block. Collects first if the heap has grown enough. If the VM has no memory left, collects and tries again, then gives null |
| `gc_realloc(ptr, size) -> ptr` | The memory id stays |
| `gc_free(ptr)` | Releases a block early. The caller guarantees that nothing uses it |
| `gc_collect()` | Collects now |
| `gc_attach()` | Creates the shadow stack of this CPU if it has none. Never collects |
| `gc_detach()` | Removes it, before a host destroys the CPU |
| `gc_reset()` | Empties it. For a host that uses a CPU again after a trap, which leaves the frames in place |
| `gc_add_roots(address, layout)` | Static data of a module, once for each module |
| `gc_handle_new(ptr) -> handle`, `gc_handle_get`, `gc_handle_free` | Keep an object alive for the host |
| `gc_configure(option, value) -> known` | `1`: size of new shadow stacks (default 256 KiB). `2`: smallest heap before a collection (default 1 MiB). `3`: growth in percent (default 100). `4`: stress mode, 0 or 1. For the first three, 0 sets the default |
| `gc_info(what) -> value` | `1`: bytes in objects. `2`: number of objects. `3`: number of collections |

The exported global `gc_abi_1` exists only for the version check: compiled modules import it, so loading fails with an unresolved symbol if the versions do not match.

`gc_attach` runs in the entry function and at the start of every exported function, which are the only ways into a module from outside.

A collection must not need memory, because it often runs when there is none. The mark stack has room for all objects and grows in `gc_alloc`, before the object exists.

## Threads

Only one thread at a time may use the collector, and it must be the same for all modules. Several CPUs may take turns, also while one of them has yielded or waits in a host function.

`sevmciltc` rejects a program that uses both the collector and `Posix.Thread`. To support threads later, all others must stop at known points before a collection. The shadow stacks are already separate, so only `sevmgc` and the generated checks would change.

## C# programs

`sevmciltc --gc`, or `<SevmGarbageCollector>true</SevmGarbageCollector>` in a project, uses the collector. It is **off by default**, so existing programs stay a single file and small hosts pay nothing. Modules that exchange objects must use the same setting.

| Construct | With the collector |
| :--- | :--- |
| `new`, arrays, strings | `gc_alloc` with the layout of the type |
| Parameters, locals, temporaries of a reference type, `ref`, `MemPtr` | In the frame if live across a call that may collect |
| Large structs and variables whose address is used | In the frame, with an entry for each reference inside. The method needs no block of its own |
| Static fields | `gc_add_roots` in `$module_init` |
| `Memory.Alloc` | Not collected, as before. References stored **only** there do not keep an object alive |
| `Memory.AllocData` | `gc_alloc` without references inside; a plain `ALLOC` without the collector. The strings of the libraries come from here |
| `Memory.Free`, `Memory.Realloc` | `gc_free`, `gc_realloc`, for any block |
| `GC.Collect`, `GC.GetTotalMemory`, `GC.CollectionCount` | `gc_collect`, `gc_info`. Without the collector, they do nothing and return 0 |
| Creating a thread | Error `SCIL020` |

`MemPtr` counts as a reference because the string functions of `SevmCore` work with it while a string is not complete. A `ulong` does not count.

`sevmciltc` protects references after it has the code of all functions. It finds the functions of the module from which a call can reach the collector; calls into other modules, through a pointer, to native code and to syscalls of the host (`0x0100` and above) always count. A register is stored in the frame where it gets a reference that is used after such a call. All other functions have the same code as without the collector.

`--gc-stress` collects at every allocation. It makes a program slow, and shows errors at once.

There are no finalizers and weak references. Weak references would need a second pass after marking, and nothing in the design prevents that.

## Cost

Measured with `tests/gc/bench`, in nanoseconds, with the loop around it. The first number of each pair is without the collector.

| | MSVC | GCC |
| :--- | :--- | :--- |
| Call of a function without a frame | 115 → 135 | 45 → 52 |
| Call of a function with a frame | 135 → 200 | 55 → 80 |
| Small object that is dropped, with its share of the collections | 260 → 930 | 128 → 308 |
| Small object that is kept, with its share of the collections | 306 → 1920 | 170 → 690 |
| Collection, for each object in use | 810 | 243 |
| Collection, for each object that is released | 364 | 107 |

A collection stops the program for its whole length: with 100,000 small objects in use, 25 to 80 ms. The collector is itself guest code, so most of this is the time of the interpreter. Functions that never allocate stay as they are.

A word in a frame can hold its old value until the function returns, and then keeps an object alive for longer than the source suggests.
