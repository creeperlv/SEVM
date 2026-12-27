# Exceptions

**Status:** design for task BCL-11 of the [plan](../IMPLEMENTATION_PLAN.md#102-the-language-features-that-the-rest-of-net-needs), accepted by the owner with decisions D-45 to D-48. Implemented so far: steps BCL-11.1, the VM and the assembler tools, and BCL-11.2 and BCL-11.3, `try`, `catch`, `when`, `finally` and `throw` in C#, BCL-11.4, a library that throws, BCL-11.5, stack traces, and BCL-11.6, `lock`. When a step is done, its spec is in `INSTRUCTIONS.md`, `ASSEMBLY.md` or `CILTranspiler.md`.

**Goal:** `try`, `catch`, `finally`, `throw`, `using`, `lock` and `foreach` over an `IEnumerable` in C# guests, and a library that throws where it now ends the program. Programs without them stay as fast as they are.

## 1. How an exception finds its handler

| | A: check after every call | B: the VM unwinds |
| :--- | :--- | :--- |
| Change of the VM | None | One opcode with two operations |
| After a call that did not throw | 3 more instructions | Nothing |
| Null references and division by zero | Need a check before every access | The VM delivers them |
| Code size | Grows with every call | Grows with every `try` |
| Runs on VMs from before the change | Yes | Modules that throw or catch: no |

Measured with a prototype of B that had two opcodes, in nanoseconds for a loop with one small call. The numbers of three runs differ by about 10%.

| Loop | MSVC | GCC |
| :--- | :--- | :--- |
| Call, VM of today | 23 | 20 |
| Call, VM with B | 23 | 21 |
| Call with the check of A | 29 | 28 |
| Call inside `try`, B, with entering and leaving it | 26 | 24 |
| `throw` and catch across 1 call, B, without creating the exception | 25 | 24 |
| `throw` and catch across 10 calls, B, including the calls | 146 | 171 |

With the final instruction, `bench_vm` is as fast as before, or slower by up to 4%: calls and memory access with GCC by about 0.15 ns for each instruction, everything else within the noise. The code for exceptions is in a file of its own, because it cost up to 10% inside the loop of the interpreter.

**Decision D-45: B.** It fits the VM well: every call has its own 256 registers, which stay as they are until the frame is reused. A handler continues in its frame, and all local variables are still there. Nothing has to be saved when a `try` begins.

## 2. The VM

Spec: [`EXC`](../INSTRUCTIONS.md#exceptions-exc).

One new opcode, `EXC` (`0x2A`). Byte 1 selects the operation, as in `MATH2`, so that other operations for exceptions need no opcode of their own later. An unknown operation traps. The file format, the C API and the ABI version do not change. A VM without the opcode traps with `unknown opcode`.

| Byte | Name | Desc |
| :--- | :--- | :--- |
| `0` | `opcode` | `0x2A` |
| `1` | `op` | `0x01` handler, `0x02` throw |
| `2` | `reg` | Register that receives the exception, or that has it |
| `3` | `padding` | `0x00` |
| `4..7` | `offset32` | `int32`. Handler: distance from this instruction, or 0. Throw: `0` |

In assembly: `exc handler $20 .catch`, `exc handler none` and `exc throw $20`. This document calls the operations `HANDLER` and `THROW`.

| Operation | Bytes used | Meaning |
| :--- | :--- | :--- |
| `HANDLER reg, offset32` | `reg`, `offset32` | From now on, exceptions in this frame, or in calls that it makes, continue at the target, with the exception in `reg`. Offset 0: this frame has no handler. A new frame has none |
| `THROW reg` | `reg` | Searches from this frame outwards for a frame with a handler, drops the frames inside of it, removes its handler, and continues there. If there is none, execution goes on after `THROW` |

- **One handler for each frame.** The compiler knows the nesting. When an inner `try` ends, it sets the outer handler again.
- **A handler works once.** An exception inside of a `catch` goes outwards, unless the code sets a handler again.
- **Without a handler, `THROW` does nothing.** The library then reports the exception while all frames still exist, so the stack trace shows where it was thrown.
- **The target** is checked like that of a jump. A guest can only confuse itself: the VM stores a number in each frame, and allocates nothing.
- **Host calls are a border.** The search ends at a call from `SEVM_CallNested`. An exception that nothing catches inside of it ends the program, as an exception in .NET does that would have to cross native code.
- **Fuel, `SEVM_RequestStop` and `HALT`** work as before. No handler can stop them.

### Traps that become exceptions

**Decision D-46:** if a handler exists, the VM gives it two kinds of traps of its own instead of ending the call. `reg` then has a small number. No reference is below 2³², so it cannot be mistaken for an object.

| Number | Trap | In C# |
| :--- | :--- | :--- |
| 1 | Access to memory or call through the null slot | `NullReferenceException` |
| 2 | Integer division by zero | `DivideByZeroException` |
| 3 | None: a host function called `SEVM_Throw` (D-56) | `HostException` |

The panic callback of the host is not called for a trap that is caught. Everything else stays a trap that no guest can catch: access outside of a block, stack overflow, wrong instructions, and every error or trap from a host function, except for `SEVM_Throw`. A host can still rely on `SEVM_Trap` to end a guest. .NET cannot catch a stack overflow either.

## 3. The transpiler

A `try` region sets its handler at the start and at every way out:

```text
    HANDLER e, L_catch          ; try {
    ...                         ;     body
    HANDLER -, outer or 0       ; }  (every `leave`)
    JMP after
L_catch:
    HANDLER -, outer            ; if there is one
    e = CALL Caught(e)          ; makes an object of the numbers 1 and 2
    if (!IsClass(e, X)) THROW e ; the next catch, or outwards
    ...
```

### Nested `try`

Between methods, the VM takes the handler of the innermost frame that has one. Inside a method, the compiler switches the handler at the borders of each `try`:

```text
    HANDLER e, L_outer        ; try {
    call a
    HANDLER e, L_inner        ;     try {
    call b
    HANDLER e, L_outer        ;     }
    JMP L_after
L_inner:                      ;     catch (X) {
    HANDLER e, L_outer        ;         an exception from here on goes to L_outer
    if (!IsClass(e, X)) THROW e
    call c
L_after:                      ;     }
    call d
    HANDLER -, 0              ; }
    JMP L_end
L_outer:                      ; catch (Y) {
    HANDLER -, 0
    if (!IsClass(e, Y)) THROW e        ; to the calling method
    ...                       ; }
L_end:
```

A jump out of several levels runs the `finally` blocks from the inside out, each with the handler of the level around it, and then sets the handler that belongs to its target.

### Rules

- **Variables:** every assignment is complete before the next instruction that can throw. Values of an expression that are not stored yet are lost, as in .NET, where the evaluation stack is empty at a handler.
- **`finally`** exists once in the code. A register says where to go on after it: to the target of one of the `leave` instructions, or outwards with the exception. The same code runs `fault` blocks. The C# compiler makes these only for `yield`. `tests/cil/differential` tests them.
- **`throw;`** throws the same object again. Its stack trace stays that of the first `throw`.
- **`when`** is evaluated after the `finally` blocks of the methods inside have run, because the VM searches only once. .NET evaluates it before. This is the one planned difference in order.
- **Shadow stack (`--gc`):** a handler sets the top of the shadow stack back to the end of its own frame, which removes the frames of the calls that did not return. A method with a `try` therefore always has a frame.
- **Memory blocks:** without `--gc`, the frame blocks of methods that an exception leaves are not released, as little as the exception itself. With `--gc`, methods have no such blocks. The block for more than 16 arguments then comes from the collector too, and is still released right after a normal call.
- **The inliner** leaves out methods with handlers, as it does now.

### Exceptions of generated code

The index check, casts, `newarr` and unboxing call functions of `SevmRuntime` that throw. If there is no memory for the exception itself, the program ends as today.

`long.MinValue / -1` keeps its result, where .NET throws an `OverflowException`. `checked` stays unsupported (`SCIL008`); it becomes easy afterwards, but is not a part of this task.

### Diagnostics

`SCIL002` and `SCIL003` are no longer used.

## 4. The library

- **`SevmCore`:** `Exception` with `Message`, `InnerException`, `StackTrace` and `ToString`, and the exceptions of `System` that it throws, such as `ArgumentNullException`, `InvalidOperationException` and `FormatException`.
- **`Sevm.Net.Standard`:** `System.IO` exceptions, `DllNotFoundException`, `EntryPointNotFoundException`, `UnauthorizedAccessException`, `ObjectDisposedException` and `Monitor`.
- Where the library ended the program with the name of an exception, it throws that exception. Files that a function of the library has open are closed first. `Environment.FailFast` still ends the program, and so does a program for the collector in a host without one.
- **Missing files:** `FileNotFoundException` if the directory exists, otherwise `DirectoryNotFoundException`, as in .NET.
- **Nothing catches it:** the program ends like now, exit code 134 or a trap for the host, with `Unhandled exception. ` in front of the text. In .NET, `finally` blocks need not run then. Here they do not run if the exception finds no handler at all. A `finally` on the way counts as a handler, so it runs, and the program ends when the exception leaves the last one.
- **Threads:** an exception that leaves the function of a thread ends the program, as in .NET.
- **Embedded hosts** see `SEVM_ERR_TRAP` with this text from a call, as they do today. They can call the VM again. `SEVM_GetUncaughtType` and `SEVM_GetUncaughtMessage` give them the name of the type and the message (D-57), also in a host without `panic`.

### Exceptions from the host

**Decision D-56:** a host function throws with `SEVM_Throw(cpu, type, message)`. In C#, it arrives as a `System.HostException`:

```csharp
try { Players.Give(item); }
catch (HostException e) when (e.TypeName == "Game.UnknownItemException") { … }
```

- `catch (Exception)` gets it as well. Another type never does, not even with the same name as `TypeName`, because the host knows no classes of the guest.
- `ToString` and the report of an exception that nothing catches show `TypeName` instead of `System.HostException`.
- Its trace begins at the method with the handler, as for the numbers 1 and 2.
- A module that was translated with an older `SevmCore` gets a `RuntimeWrappedException`.

### Stack traces

**Decision D-47:** the VM gets two syscalls of its own, next to those of the collector, in the namespace `0x00F1`:

| `fn_id` | Function | Result |
| :--- | :--- | :--- |
| `0x01` | `trace(buf, count)` | Writes the code address of each frame, innermost first, at most `count`. Returns the depth |
| `0x02` | `symbol(address, buf, len)` | Writes the text that `SEVM_GetStackTrace` shows for it. Returns its length |

`throw` stores at most 32 addresses, and `StackTrace` makes text from them only when something reads it. Both are optional for `SevmCore`: without them, `StackTrace` is `null`. Spec: [DESIGN.md](../DESIGN.md#stack-traces).

- `ToString` has the trace at its end, as in .NET. It goes on to the outermost method, where .NET stops at the one that catches.
- `throw e;` starts a new trace, and `throw;` keeps it.
- For the traps that become exceptions, the trace begins at the method with the handler. The VM has already dropped the frames inside of it.
- The text of an exception that nothing catches has a trace only if it was thrown again. Otherwise all frames still exist, and the host can show them.

### `lock`

**Decision D-48:** `Monitor` is in `Sevm.Net.Standard`, for any object, and the same thread can enter again. The state is in a table next to the objects, because objects have no space for it, and exists only while a lock is held. It needs the thread syscalls. `Wait`, `Pulse` and `PulseAll` work too.

| Host | `lock` |
| :--- | :--- |
| Threads of the system, such as `sevm-urt` | Locks |
| [Emulated threads](../DESIGN.md#emulated-threads), which nearly every host can turn on with one call | Locks in the same way. A turn can end in the middle of a `lock` block, so the lock is needed there too. A thread that waits for it is skipped until it is free |
| Neither, so the syscalls do not exist | An option of the compiler decides, as the owner wants |

| `sevmciltc` | In a project | `lock` in a host without threads |
| :--- | :--- | :--- |
| `--lock-without-threads fail` | default | Ends the program with a `NotSupportedException` at the first `lock` |
| `--lock-without-threads ignore` | `<SevmLockWithoutThreads>ignore</SevmLockWithoutThreads>` | Does nothing, and the program goes on. `TryEnter` gives `true` |

- `ignore` is right where only one thread exists, which a program without the thread syscalls can rely on. It is wrong if the host itself runs several CPUs on the same data, so the default does not hide it.
- The option changes nothing in the other two kinds of hosts: both settings lock.
- `Monitor` is compiled into every module, so each module has its own setting. No call checks an option at run time: `Monitor` asks once with `[SevmSyscallExists]`.

- With emulated threads, there is no `clock_gettime`. A wait with a time limit then starts its time again whenever a lock changes hands, so it can last longer.

A string or array as the object of a `lock` uses its own address, not that of its box.

### More than one module

Every module has its own types ([CILTranspiler.md](CILTranspiler.md#semantics)). An exception from another module runs `finally` blocks and `catch` without a type. `catch (Exception)` gets a `RuntimeWrappedException` with the text `An exception of another module`, because the module cannot call methods of a foreign object safely.

JavaScript keeps its own way: `jsrt` returns a mark from every call. A JavaScript `catch` does not see C# exceptions of the library, and they end the program as they do now.

## 5. Steps

Each step builds, passes all tests on Windows and Linux, and is at least one commit.

| Step | Content | Done when |
| :--- | :--- | :--- |
| BCL-11.1, done | `EXC` with its two operations, traps 1 and 2 in the VM. Specs, golden files, assembler, disassembler, C and C# constants, fuzzers | C and assembly tests: nested handlers, a handler that throws, borders of host calls, coroutines, fuel, wrong targets. No loop of `bench_vm` is slower than the noise |
| BCL-11.2, done | `try`, `catch`, `throw`, `throw;`, `when` in the transpiler, exception types of `SevmCore`, exceptions of generated code | A program prints the same as with .NET: normal, Debug, `--gc`, and with a collection at every allocation |
| BCL-11.3, done | `finally`, `using`, `foreach` over `IEnumerable` | The same, with `return`, `break` and `goto` out of nested `finally` blocks, and exceptions inside of them |
| BCL-11.4, done | `SevmCore` and `Sevm.Net.Standard` throw | Every message of the panic tests can also be caught. Hosts in C, C++ and C# get the text of an exception that nothing catches |
| BCL-11.5, done | Stack traces | `StackTrace` names the methods from the `throw` outwards, also after `throw;` |
| BCL-11.6, done | `lock` and `Monitor`, `--lock-without-threads` | A test with threads that fails without the lock, normal and with the collector, with threads of the system and emulated ones. In a host without threads, both settings of the option |

BCL-11.1 comes first, because all others need it. 

## 6. Risks

- **Library size:** throwing brings exception classes and `ToString` into nearly every module. With BCL-11.2, a small program grows by 7 to 8 KB (`hello`: from 4.4 to 11.9 KB), and `jsrt` by 1.5%. The limit for this was 10 KB. BCL-11.4 adds 11 KB to a program that uses files (`wordcount`: from 36.0 to 47.1 KB), and nothing to `hello`.
- **Unwritten variables:** the transpiler keeps copies of variables in registers and writes some results directly into variables. The program `Exceptions.cs` of the differential test has calls that throw in the middle of an assignment.
