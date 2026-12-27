# DESIGN: Garbage collector

**Status:** implemented, [Phases 7 and 9 of the plan](../IMPLEMENTATION_PLAN.md#15-phase-9-native-collector-before-phase-8), decisions D-38 to D-41, and D-60 for collections in steps.

The VM has an optional garbage collector. Compiled JavaScript needs it, and C# programs can use it. A host turns it on with `SEVM_EnableGC(vm)` before the first CPU runs, `enable_gc()` in C++ or `EnableGC()` in C#. `sevm-urt` always does. Guests reach it through [syscalls](#syscalls).

The CMake option `SEVM_GC=OFF`, which defines `SEVM_NO_GC`, leaves it out for small hosts. `SEVM_EnableGC` then fails with `SEVM_ERR_INVALID_ARGUMENT`.

| Property | Choice | Reason |
| :--- | :--- | :--- |
| Algorithm | Mark and sweep, whole heap. Stops the program, for the whole collection or for [short steps](#collections-in-steps) | Simple. Handles cycles |
| Moving | Never | A reference stays valid in registers, and `ref` into an object needs no care |
| Object | One VM block each | The VM checks every access and detects use after free |
| Finding live references | Registers, and a shadow stack for variables in memory | Calls cost nothing extra for references in registers |
| When | Only inside an allocation, an explicit collection or a step of any CPU | |
| Threads | Any number. All CPUs [stop](#threads) for a collection | |

It knows nothing about C# or JavaScript. Compilers describe their data to it.

The VM keeps the layout and the mark of an object in its record of the block, not in the object. This has three effects:

- **Layouts of objects do not change.** C# strings and arrays have no header, so the host reads them as before.
- **A pointer into an object keeps it alive**, because only the memory id counts.
- **Blocks from `ALLOC` do not belong to the collector.** They are neither followed nor released. The `FREE` and `REALLOC` instructions work on objects too.

A collection needs no memory: the mark stack is a list in the same records.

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
| 0 | `MemPtr` | The collector owns the block with its memory id |
| 1 | Tagged word | It is at least `0xFFFC_0000_0000_0000`. The memory id is then in the low 32 bits. See [JavaScript values](JSCompiler.md#values) |

Examples: a `string` or `int[]` has no entries at all. A `string[]` has no fixed entries, `fixed_size` 4, `stride` 8 and the entry 0.

## Roots

A collection starts at the registers, the shadow stacks, the static data and the [handles](#hosts).

### Registers

The collector reads the 256 registers in all frames of all CPUs, also of those that have yielded or wait in a host function. It does not know their types, so a register counts as a reference if it could be one of the two [kinds of words](#layouts) for an object. Modules have memory ids just below 2³², so their addresses look like tagged words, but are never counted.

- A number can look like a reference by chance and then keeps an object alive. This is harmless otherwise, because objects never move.
- A register with a reference that is not used anymore counts until it gets another value or the function returns. A long-running function that has once held a large list can keep it alive this way.
- Registers of a new frame are 0, so there are no values of older calls.

Each nested call costs a collection about 0.3 µs, so 4000 of them make it 1 ms longer.

### Shadow stack

Variables in memory, such as large structs and those whose address is used, are on a shadow stack. Each CPU has its own, a normal block. Bytes 0–7 of slot 1 hold its address, so generated code finds it at the constant address `0x1_0000_0000`. This is the only use of slot 1. A CPU that has no shadow stack yet reads 0 there.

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

A word in a frame can hold its old value until the function returns, and then keeps an object alive for longer than the source suggests.

### Rules for compilers

1. A reference must be in a register, a frame, static data with a layout, or an object from the moment on when it exists. References in other blocks protect nothing.
2. In the block with more than 16 arguments, references are also not seen. The caller keeps them in registers until the call returns. The block comes from the collector, because an exception can leave the call.
3. A function whose variables are all in registers needs no frame.
4. Words of a frame are 0 or valid references when a collection can happen. Older values are safe too, but keep objects alive.
5. Every `RET` restores the top of the shadow stack. A handler for [exceptions](../INSTRUCTIONS.md#exceptions-exc) sets it to the end of its own frame, so a function with handlers always has one.
6. The entry function and every exported function call `gc_attach` if the CPU has no shadow stack. These are the only ways into a module from outside.
7. A module checks with `SYSCALLT` for the collector when it is used first, and otherwise reports that the host has none.

`gc_configure` has a stress mode, which collects at every allocation. It shows errors in these rules at once. All tests also run in it. Together with option 5, every allocation does one step.

## Syscalls

Namespace `0x00F0`. All sizes are `uint64`. A wrong number of arguments traps.

| `fn_id` | Function | Meaning |
| :--- | :--- | :--- |
| `0x01` | `gc_alloc(layout, size) -> ptr` | Zeroed block. Collects first if the heap has grown enough. If the VM has no memory left, collects and tries again, then gives null |
| `0x02` | `gc_realloc(ptr, size) -> ptr` | The memory id stays |
| `0x03` | `gc_free(ptr)` | Releases a block early. The caller guarantees that nothing uses it |
| `0x04` | `gc_collect()` | Collects now |
| `0x05` | `gc_attach()` | Creates the shadow stack of this CPU if it has none. Never collects |
| `0x06` | `gc_detach()` | Releases it early. `SEVM_DestroyVM_CPU` does so too |
| `0x07` | `gc_reset()` | Empties it |
| `0x08` | `gc_add_roots(address, layout)` | Static data of a module, once for each module |
| `0x09` | `gc_handle_new(ptr) -> handle` | Keeps an object alive. Collects first if there is no memory for the handle; `ptr` stays |
| `0x0A` | `gc_handle_get(handle) -> ptr` | |
| `0x0B` | `gc_handle_free(handle)` | |
| `0x0C` | `gc_configure(option, value) -> known` | `1`: size of new shadow stacks (default 256 KiB). `2`: smallest heap before a collection (default 1 MiB). `3`: growth in percent (default 100). `4`: stress mode, 0 or 1. `5`: [work of a step](#collections-in-steps), 0 (default) for whole collections. For the first three, 0 sets the default. Returns 0 for any other option |
| `0x0D` | `gc_info(what) -> value` | `1`: bytes in objects. `2`: number of objects. `3`: number of collections |

The lists of static data and handles count for `memory_limit`.

## Hosts

| C | C++ | C# | Meaning |
| :--- | :--- | :--- | :--- |
| `SEVM_AllocGCObject(cpu, layout, size, &ptr)` | `cpu.alloc_object` | `cpu.AllocateObject`, `cpu.NewString` | A zeroed object, as from `gc_alloc`. May collect first. The [layout](#layouts) can be in a block of the host; 16 zeroed bytes are one without references |
| `SEVM_NewGCHandle(vm, ptr)` | `vm.new_handle` | `vm.NewHandle` | Keeps an object alive for the host. 0 if there is no memory left |
| `SEVM_AllocGCHandle(cpu, ptr, &handle)` | `cpu.new_handle` | `cpu.NewHandle` | The same, but if there is no memory left, collects and tries again. The object needs no other handle for that. `SEVM_ERR_OUT_OF_MEMORY` does not trap the CPU |
| `SEVM_GetGCHandle(vm, handle)` | `vm.handle_target` | `vm.GetHandleTarget` | The object, 0 if this is not a handle |
| `SEVM_FreeGCHandle(vm, handle)` | `vm.free_handle` | `vm.FreeHandle` | |
| `SEVM_CollectGarbage(cpu)` | `cpu.collect` | `cpu.CollectGarbage` | Collects now. Traps like the syscall if data of the guest is [invalid](#untrusted-data) |
| `SEVM_StepGC(cpu, work, &active)` | `cpu.step_gc` | `cpu.StepGC` | [One step](#collections-in-steps) of a collection, limited by work, or by time in C++ and C# |
| `SEVM_ConfigureGC(vm, option, value)` | `vm.configure_gc` | `vm.ConfigureGC` | As `gc_configure` |
| `SEVM_ResetGCStack(cpu)` | `cpu.reset_gc_stack` | `cpu.ResetGCStack` | For a CPU that is used again after a trap. The functions that did not return have left their frames on the shadow stack, which keep objects alive and take space |
| `SEVM_GetGCInfo(vm, what)` | `vm.gc_bytes`, `gc_objects`, `gc_collections` | `vm.GCBytes`, `GCObjects`, `GCCollections` | As `gc_info` |

These use the same handles as the syscalls. In a library without the collector they fail or return 0, as they do for a VM where it was not turned on, except that handles can then be made and do nothing.

A reference that only the host holds needs a handle before the next collection. This includes the registers that a host sets and reads with `SEVM_SetRegValue_*` and `SEVM_GetRegValue_*`, and all frames of a CPU that has trapped. If other threads run, they can collect before the host has made the handle. The guest then has to protect its result, in a static field or with `gc_handle_new`.

### Untrusted data

Layouts, shadow stacks and static data are guest memory and can have any content at any time. The collector checks them, so that a guest can only trap itself:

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

## Collections in steps

A whole collection stops the program for 2 ms with 100,000 small objects, and for 40 ms if they are spread over the memory. A host that needs shorter pauses has two ways, which work together:

- **In its idle time**, it calls `SEVM_StepGC(cpu, work, &active)`, for example once in each turn of a game. A step does nothing until the heap has grown half of the way to the next collection. Then it begins one, and later steps go on with it. `active` is 0 when there is nothing more to do now. Usually, no allocation has to collect then.
- **In allocations**, with `SEVM_ConfigureGC(vm, SEVM_GC_WORK, work)`. An allocation that finds the heap full then only begins a collection. The next ones do a step of this size for every `2 * work` bytes, so that the collection ends before the heap has grown by about a third.

```csharp
vm.EnableGC();
vm.ConfigureGC(GCOption.Work, 1000);               // an allocation takes up to about 0.1 ms for this
// in each turn:
cpu.StepGC(TimeSpan.FromMilliseconds(0.5));
```

One unit of work is an object, a reference in it, half of a released object, or eight memory ids. That is 10 ns on a fast core if the objects are in its cache, and up to 100 ns if not.

These parts are not divided:

- The beginning of a collection reads all [roots](#roots): registers, shadow stacks, static data and handles.
- The part of a layout for the beginning of an object. Only its elements are divided, so large arrays are.
- A large object that is released or resized.

The collection is done in one go in these cases: `gc_collect` and `SEVM_CollectGarbage`, the memory limit, and a heap that grew as much as it had in use, but by at least the smallest heap, while the steps went on. This happens with many large objects. The first two begin again from the start, so they release all garbage.

**How it works.** A collection keeps everything that was in use when it began, and all objects made since then. What becomes garbage in the meantime goes with the next one, so a program needs somewhat more memory. The program can move a reference to a place that was already read. Therefore, while objects are being marked, the VM looks at the old content before it changes an object that was not looked at, and marks what this refers to. It does so in every store, `MEMCPY`, resize, release and access of the host, so **compilers and existing modules need nothing for it**. Outside of this time, a store only reads one more word.

Two rules follow for hosts:

- "Before the next collection" means before it begins, which can be in any allocation or step.
- A pointer for writing, from `SEVM_GetMemValuePtrMut` or `SEVM_PinMem`, must not overwrite references later than in the host function that got it, or after a blocking section. `SEVM_WriteMemValuePtr` and `SEVM_SetMemValue_*` always work.

## Threads

1. The CPU that wants to collect asks all others to stop.
2. A running CPU stops at its next safepoint, which it reaches after at most 1024 instructions, or when its host function returns. No host function holds raw pointers at that moment.
3. A CPU in a blocking section counts as stopped. When the section ends, it waits until the collection is over. The same goes for a CPU that starts to run.
4. The collector runs, then all continue. If two CPUs ask at the same time, one collects and the other counts as stopped. After that, an allocation of the other one collects only if there is still no room.

A thread can stop anywhere, with references that only its registers know. This is why registers are roots. A new thread starts in an exported function, which gives its CPU a shadow stack. In a program with the collector, `Memory.FunctionAddress` always gives such a function.

Without the mutex hooks, only one CPU runs at a time and nobody waits. With them, `mutex_wait` and `mutex_wake` let threads sleep during a collection. If the host gives none, they try the lock again and again.

This concerns hosts with threads:

- A host function that waits for anything must be in a blocking section, or it holds up all threads at the next collection.
- **A host function that runs another CPU of the same VM on its own thread must do so in a blocking section.** The collector would otherwise wait for the first CPU, which waits for the second one, forever. Calls into the guest on the same CPU need nothing.
- A host must not hold a lock while a blocking section ends, if a guest thread can wait for this lock outside of one.

A lock alone would protect the data of the collector, but not the objects: another thread could move a reference to an object that was already scanned. A global lock that only one thread can hold would be safe, but would leave one core for guest code.

## C# programs

`sevmciltc --gc`, or `<SevmGarbageCollector>true</SevmGarbageCollector>` in a project, uses the collector. It is **off by default**, so programs run in every host. On a host without the collector, a program that needs it ends with `System.NotSupportedException` when it is used first. Modules that exchange objects must use the same setting.

| Construct | With the collector |
| :--- | :--- |
| `new`, arrays, strings | `gc_alloc` with the layout of the type |
| Parameters, locals, temporaries of a reference type, `ref`, `MemPtr` | In registers |
| Large structs and variables whose address is used | In a frame on the shadow stack, with an entry for each reference inside. The method needs no block of its own |
| Static fields | `gc_add_roots` in `$module_init` |
| `Memory.Alloc` | Not collected, as before. References stored **only** there do not keep an object alive |
| `Memory.AllocData` | `gc_alloc` without references inside; a plain `ALLOC` without the collector. The strings of the libraries come from here |
| `Memory.Free`, `Memory.Realloc` | `gc_free`, `gc_realloc`, for any block |
| `GC.Collect`, `GC.GetTotalMemory`, `GC.CollectionCount` | `gc_collect`, `gc_info`. Without the collector, they do nothing and return 0 |

`--gc-stress` turns the stress mode on. It makes a program slow, and shows errors at once.

There are no finalizers and weak references. Weak references would need a second pass after marking, and nothing in the design prevents that.

## Cost

Measured with `tests/gc/bench`, in nanoseconds, with the loop around it, on a fast core.

| | MSVC: without | MSVC: with | GCC: without | GCC: with |
| :--- | :--- | :--- | :--- | :--- |
| Call of a function without a frame | 58 | 55 | 45 | 46 |
| Call of a function with a frame | 66 | 64 | 52 | 53 |
| Small object that is dropped, with its share of the collections | 130 | 162 | 115 | 87 |
| Small object that is kept, with its share of the collections | 156 | 193 | 147 | 166 |
| Collection, for each object in use | – | 18 | – | 18 |
| Collection, for each object that is released | – | 55 | – | 27 |
| Collection, for each nested call | – | 267 | – | 298 |

A whole collection stops the program for its length: with 100,000 small objects in use, about 2 ms if they were made one after the other. Objects that a program has replaced in any order are spread over the memory, and then most of the time goes into waiting for it.

[Steps](#collections-in-steps), measured with `gc_bench_steps` for such objects, with 1000 units of work each:

| Objects in use | Whole collection | Unit: marking | Unit: releasing | 99 % of the steps |
| :--- | :--- | :--- | :--- | :--- |
| 13,000 | 1.6 ms | 16 ns | 14 ns | at most 0.06 ms |
| 130,000 | 43 ms | 65 ns | 23 ns | at most 0.09 ms |
| 1,300,000 | 600 ms | 92 ns | 25 ns | at most 0.19 ms |

The longest allocations of `gc_bench` took 44 ms without steps, 0.6 ms with `--gc-work 5000` and 0.2 ms with `--gc-work 1000`. The program as a whole did not get slower. The check in every store costs about 1 ns, also for programs without the collector: 6 % in a loop that only loads and stores.

**Threads** share the work around their objects, but not the allocations, because each one holds the lock of the VM. `tests/gc/bench_threads` makes a million small objects in 1, 2, 4 and 8 threads together. For each object, that takes:

| | 1 | 2 | 4 | 8 |
| :--- | :--- | :--- | :--- | :--- |
| MSVC, only objects | 200 | 184 | 226 | 305 |
| MSVC, 50 rounds of a loop for each object | 2399 | 1317 | 774 | 570 |
| GCC, only objects | 147 | 285 | 333 | 408 |
| GCC, 50 rounds of a loop for each object | 1728 | 960 | 624 | 545 |

A program that does little but allocate gets slower with more threads.
