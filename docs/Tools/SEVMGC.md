# DESIGN: Garbage collector (`sevmgc`)

**Status:** the guest module is implemented, [Phase 7 of the plan](../IMPLEMENTATION_PLAN.md#13-phase-7-sevmgc). The [native collector](#native-collector) in the VM does its work where the host turned it on. Threads are still missing, [Phase 9](../IMPLEMENTATION_PLAN.md#15-phase-9-native-collector-before-phase-8).

`sevmgc.sevm` is a guest module with a garbage collector. Compiled JavaScript needs it, and C# programs can use it. It is written in C# with raw memory access, translated by `sevmciltc`, and needs no host function except the optional `core.panic`.

| Property | Choice | Reason |
| :--- | :--- | :--- |
| Algorithm | Mark and sweep, whole heap, stops the program | Simple. Handles cycles |
| Moving | Never | A reference stays valid in registers, and `ref` into an object needs no care |
| Object | One VM block each | The VM checks every access and detects use after free |
| Finding live references | Shadow stack | A guest cannot read the registers of its callers |
| When | Only inside `gc_alloc` and `gc_collect` | Code between them needs no protection |
| Threads | One thread at a time, or any number with the native collector and native code | See [Threads](#threads) |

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
| `gc_configure(option, value) -> known` | `1`: size of new shadow stacks (default 256 KiB). `2`: smallest heap before a collection (default 1 MiB). `3`: growth in percent (default 100). `4`: stress mode, 0 or 1. `5`: registers are roots, 0 or 1, only in the [native collector](#registers). For the first three, 0 sets the default |
| `gc_info(what) -> value` | `1`: bytes in objects. `2`: number of objects. `3`: number of collections |

The exported global `gc_abi_1` exists only for the version check: compiled modules import it, so loading fails with an unresolved symbol if the versions do not match.

`gc_attach` runs in the entry function and at the start of every exported function, which are the only ways into a module from outside.

A collection must not need memory, because it often runs when there is none. The mark stack has room for all objects and grows in `gc_alloc`, before the object exists.

## Threads

Only one thread at a time may use the guest module and portable code. The collector must be the same for all modules. Several CPUs may take turns, also while one of them has yielded or waits in a host function.

`sevmciltc` rejects a program with portable code that creates a thread. Threads need [native code](#registers) and the [native collector](#stopping-threads).

## C# programs

`sevmciltc --gc`, or `<SevmGarbageCollector>true</SevmGarbageCollector>` in a project, uses the collector. `--gc-native`, or the value `native`, makes [native code](#registers), which is faster, allows threads, and needs a host with the native collector. The collector is **off by default**, so existing programs stay a single file and small hosts pay nothing. Modules that exchange objects must use the same setting.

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
| Creating a thread | Error `SCIL020` in portable code |

`MemPtr` counts as a reference because the string functions of `SevmCore` work with it while a string is not complete. A `ulong` does not count.

`sevmciltc` protects references after it has the code of all functions. It finds the functions of the module from which a call can reach the collector; calls into other modules, through a pointer, to native code and to syscalls of the host (`0x0100` and above) always count. A register is stored in the frame where it gets a reference that is used after such a call. All other functions have the same code as without the collector.

`--gc-stress` collects at every allocation, with `--gc-native` in native code. It makes a program slow, and shows errors at once.

There are no finalizers and weak references. Weak references would need a second pass after marking, and nothing in the design prevents that.

## Cost

Measured with `tests/gc/bench`, in nanoseconds, with the loop around it. All columns with a collector run the same `.sevm` file.

| | MSVC: none | `sevmgc.sevm` | in the VM | GCC: none | `sevmgc.sevm` | in the VM |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| Call of a function without a frame | 64 | 65 | 65 | 41 | 47 | 47 |
| Call of a function with a frame | 69 | 109 | 108 | 46 | 76 | 76 |
| Small object that is dropped, with its share of the collections | 144 | 514 | 205 | 106 | 298 | 103 |
| Small object that is kept, with its share of the collections | 173 | 991 | 239 | 131 | 683 | 197 |
| Collection, for each object in use | – | 387 | 19 | – | 239 | 19 |
| Collection, for each object that is released | – | 170 | 64 | – | 98 | 31 |

In [native code](#registers), a call of a function with a frame takes 65 (MSVC) and 56 (GCC) instead of 101 and 86, about the same as without a collector. A dropped object takes 162 and 90 instead of 184 and 112.

**Threads** share the work around their objects, but not the allocations, because each one holds the lock of the VM. `tests/gc/bench_threads` makes a million small objects in 1, 2, 4 and 8 threads together. For each object, that takes:

| | 1 | 2 | 4 | 8 |
| :--- | :--- | :--- | :--- | :--- |
| MSVC, only objects | 200 | 184 | 226 | 305 |
| MSVC, 50 rounds of a loop for each object | 2399 | 1317 | 774 | 570 |
| GCC, only objects | 147 | 285 | 333 | 408 |
| GCC, 50 rounds of a loop for each object | 1728 | 960 | 624 | 545 |

A program that does little but allocate gets slower with more threads.

A collection stops the program for its whole length: with 100,000 small objects in use, 25 to 40 ms with the guest module, most of it the time of the interpreter, and 2 ms with the native collector. Functions that never allocate stay as they are.

A word in a frame can hold its old value until the function returns, and then keeps an object alive for longer than the source suggests.

## Native collector

Tasks: [Phase 9 of the plan](../IMPLEMENTATION_PLAN.md#15-phase-9-native-collector-before-phase-8), decisions D-38 to D-40.

**Implemented:** the collector with its syscalls and `SEVM_EnableGC`, `sevmgc.sevm` that uses it, [registers](#registers) as roots, on which code from `sevmciltc --gc-native` relies, and [threads](#stopping-threads).

It is an optional part of the VM core, in portable C99, that does the work of `sevmgc` natively. A host turns it on with `SEVM_EnableGC(vm)` before the first CPU runs. This registers the syscalls below. The CMake option `SEVM_GC=OFF`, which defines `SEVM_NO_GC`, leaves the part out for small hosts. `SEVM_EnableGC` then fails with `SEVM_ERR_INVALID_ARGUMENT`.

### Syscalls

Namespace `0x00F0`. Arguments and results are those of the [functions](#functions) with the same name. A wrong number of arguments traps.

| `fn_id` | Function | `fn_id` | Function |
| :--- | :--- | :--- | :--- |
| `0x01` | `gc_alloc` | `0x08` | `gc_add_roots` |
| `0x02` | `gc_realloc` | `0x09` | `gc_handle_new` |
| `0x03` | `gc_free` | `0x0A` | `gc_handle_get` |
| `0x04` | `gc_collect` | `0x0B` | `gc_handle_free` |
| `0x05` | `gc_attach` | `0x0C` | `gc_configure` |
| `0x06` | `gc_detach` | `0x0D` | `gc_info` |
| `0x07` | `gc_reset` | | |

Programs do not use these numbers. They import `sevmgc`. Each of its functions first asks with `SYSCALLT` for the native collector. If the host has turned it on, the function only forwards its call, otherwise it does the work itself. The answer never changes, because a host turns the collector on before the first CPU runs.

`sevm-urt` turns it on, except with the option `--no-native-gc`. Other hosts call `SEVM_EnableGC`, `enable_gc()` in C++ or `EnableGC()` in C#.

Correct programs see these differences from the guest module:

- The `FREE` and `REALLOC` instructions work on objects of the collector.
- `SEVM_DestroyVM_CPU` releases the shadow stack of the CPU, so `gc_detach` is not necessary.
- The table with the layouts takes no memory of the guest. The lists of static data and handles count for `memory_limit`.

| | Guest module | Native |
| :--- | :--- | :--- |
| Layout and mark of a block | Side table | In the record that the VM has for each block. No side table |
| Static data, handles, shadow stacks | Roots | Roots, in the same format |
| Mark stack | Has room for all objects | A link in the same record, so a collection needs no memory |
| Registers | Cannot be read | Roots, after `gc_configure(5, 1)` |
| Threads | One at a time | Any number, for native code |

### Registers

After `gc_configure(5, 1)`, the collector reads the 256 registers in all frames of all CPUs, also of those that have yielded or wait in a host function. Off by default, because portable code does not need it. Module code that does turns it on when it starts, and must not run if the result is 0. The collector does not know the types of registers, so a register counts as a reference if it could be one of the two [kinds of words](#layouts) for a block that the collector owns. Modules have memory ids just below 2³², so their addresses look like tagged words, but are never counted. A number can look like a reference by chance and then keeps an object alive. This is harmless otherwise, because objects never move. The same is true for a register with a reference that is not used anymore: it counts until the register gets another value or the function returns. A long-running function that has once held a large list can keep it alive this way.

Registers of a frame start as 0, so there are no values of older calls. A frame costs about 250 ns, so 4000 nested calls make a collection 1 ms longer.

Compilers can use this in two ways:

- **Portable code** protects registers on the shadow stack, by the rules above. It runs with both collectors.
- **Native code** does not store registers. The shadow stack remains for variables in memory, such as large structs. It uses the syscalls directly and does not need `sevmgc.sevm`. Such a program must fail at its start on a host without the native collector.

`sevmciltc --gc` makes portable code, `--gc-native` native code. Both kinds can be loaded together and exchange objects. A native module checks the host when it is used first, and otherwise ends with `System.NotSupportedException`.

A reference in a block that the collector does not own still protects nothing. For the block with more than 16 arguments, the caller therefore keeps these references in registers until the call returns, which `sevmciltc` does already.

A reference that only the host holds needs a handle, as before. This includes the registers that a host sets and reads with `SEVM_SetRegValue_*` and `SEVM_GetRegValue_*`, and all frames of a CPU that has trapped.

### Untrusted data

Layouts, shadow stacks and static data are guest memory and can have any content at any time. The guest module can only trap itself. The native collector must do the same without harm to the host, so it checks:

| Data | Rule |
| :--- | :--- |
| Address of a layout | In a block that all CPUs share, so not in slot 1. Header and entries are inside the block |
| `repeat_count` | At most `stride`. Therefore the work for an object is limited by its size |
| `fixed_count` | At most the number of bytes that it describes |
| Entry | The whole word is inside the object, the frame or the block with the static data |
| Top of a shadow stack | Inside its block |
| Frame | At least 8 bytes, and ends at or below the top |
| Handle | In use |

A violation traps the CPU that called the collector. A collection that stops this way releases nothing, and the next one starts from the beginning.

Every operation holds the lock of the VM. A guest that breaks the rules can lose objects, but cannot harm the host.

### Stopping threads

1. The CPU that wants to collect asks all others to stop.
2. A running CPU stops at its next safepoint, which it reaches after at most 1024 instructions, or when its host function returns. No host function holds raw pointers at that moment.
3. A CPU in a blocking section counts as stopped. When the section ends, it waits until the collection is over. The same goes for a CPU that starts to run.
4. The collector runs, then all continue. If two CPUs ask at the same time, one collects and the other counts as stopped. After that, an allocation of the other one collects only if there is still no room.

A thread can stop anywhere, with references that only its registers know. Threads therefore need registers as roots, and all modules that they use must be native code. A new thread starts in an exported function, which gives its CPU a shadow stack. In a program with the collector, `Memory.FunctionAddress` always gives such a function.

Without the mutex hooks, only one CPU runs at a time and nobody waits. With them, `mutex_wait` and `mutex_wake` let threads sleep during a collection. If the host gives none, they try the lock again and again.

This concerns hosts with threads:

- A host function that waits for anything must be in a blocking section, or it holds up all threads at the next collection.
- **A host function that runs another CPU of the same VM on its own thread must do so in a blocking section.** The collector would otherwise wait for the first CPU, which waits for the second one, forever. Calls into the guest on the same CPU need nothing.
- A host must not hold a lock while a blocking section ends, if a guest thread can wait for this lock outside of one.

A lock alone would protect the data of the collector, but not the objects: another thread could move a reference to an object that was already scanned. A global lock that only one thread can hold would be safe, but would leave one core for guest code.
