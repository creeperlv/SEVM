# DESIGN: SEVM CIL Transpiler (`CILTranspiler.md`)

For writing programs, start with [CSHARP-GUIDE.md](CSHARP-GUIDE.md).

## 1. Overview & Architecture

The **SEVM CIL Transpiler** (`sevmciltc`) is an Ahead-Of-Time (AOT) compiler tool that translates compiled .NET assemblies (`.dll`)—produced by standard `dotnet build` / Roslyn—into standalone, Little Endian **`.sevm`** binary modules conforming to `DESIGN.md` and `INSTRUCTIONS.md`.

* **Frontend (`csc` / Roslyn):** Handles C# lexing, parsing, type checking, overload resolution, constant folding, and syntax lowering (`foreach`, `switch`, pattern matching, compound assignments).
* **Backend (`sevmciltc`):** Reads CIL bytecode via **`Mono.Cecil`** (or `System.Reflection.Metadata`), enforces the SEVM language subset, maps the CIL evaluation stack onto SEVM's 256-register file (`r0`–`r255`), lays out classes/structs/vtables in memory, and serializes the `.sevm` module.

---

## 2. Supported C# Subset & Validation Guardrails

`sevmciltc` runs an upfront **Validation Pass** across all target types and methods prior to code generation, failing fast with file/method diagnostics when unsupported CLR constructs appear.

### Supported Features
* **Primitives:** `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `bool` (lowered to `uint8` `0`/`1`), `char` (lowered to `uint16`).
* **Types & Organization:** Namespaces, `static` classes, `struct` value types, `enum`s, single-inheritance `class`es, fields, constructors, `static` and instance methods, `virtual` / `override` methods.
* **Arrays & Strings:** 1D zero-indexed arrays (`T[]`), string literals (`ldstr`), and host-backed string/buffer interop (`SEVM_MemMap`).
* **By-Ref & Pointers:** `ref`, `out`, and `in` parameters (lowered to `MemPtr`).
* **Function pointers:** `delegate*<int, long>` to static methods, called with `CALL_PTR`. A cast to `ulong` and back stores them in memory; code of other modules is called the same way.
* **Exceptions:** `try`, `catch`, `when`, `finally`, `throw`, and so `using` and `foreach` over an `IEnumerable` (section 5.5).
* **Generics:** types, methods, constraints, `in` and `out`, `T?`, and tuples (section 5.6).
* **Delegates:** lambdas, closures, method groups, events, several methods in one delegate, `in` and `out` (section 5.7).
* **Collections:** `System.Collections`, `System.Collections.Generic` and `System.Collections.ObjectModel`, arrays and strings as an `IEnumerable<T>`, and `yield` (section 5.8).
* **Interop Attributes:** `[SevmEntry]`, `[SevmExport]`, `[SevmImport]`, `[SevmSyscall(nsId, fnId)]`, `[SevmReadOnly]`.

### Rejected Features (Compile-Time Errors)
* Unresolved `System.*` BCL calls outside the limited BCL in `SevmCore` and `Sevm.Net.Standard`.
* Runtime reflection, except for `GetType()` with the names of the type (section 5.3). `typeof`, `dynamic`, `async`/`await` state machines requiring `Task` BCL types, and multi-dimensional arrays (`T[,]`).
* Virtual methods with type parameters of their own, `checked` arithmetic, finalizers, `stackalloc`, unmanaged function pointers.

### Semantics
* **Static constructors:** All reachable ones run once, dependencies first, from a generated `$module_init`. The generated `$entry` calls it before `Main`. Exported methods call it first, and it returns at once if it has run. This check is not atomic: a host that uses several threads makes its first call alone.
* **Object lifetime:** Without `--gc`, there is no garbage collector: memory is released when the process ends, or with `sevmciltcore.Memory.Free(object)`. With `--gc`, the [garbage collector](GarbageCollector.md) of the VM releases what nothing refers to.
* **Structs as arguments** are passed as a pointer to a copy owned by the caller. **Struct return values** are written to caller-owned storage, passed as a hidden argument after `this`.
* **`volatile`** is rejected; `Sevm.Net.Standard.Posix.Atomic` has sequentially consistent operations.
* **Strings and arrays have no vtable,** because hosts read their layout. Where the program converts one to `object` or an interface, it gets a box (section 5.3). `==` and `ReferenceEquals` see through these boxes, and so does `RuntimeHelpers.GetHashCode`. `sevmciltcore.Memory` does not: a method that takes an `object` and passes it on gives it the box. A syscall with an `object` parameter also receives the box.
* **An array does not know its element type.** Its box has the type that the code knows where it converts the array. So a `Dog[]` in a variable of type `Animal[]` is an `Animal[]` from there on, a cast between array types is rejected, and storing an element does not check its type. `string[]` and `int[][]` cannot be used as `object[]`, and `is object[]` is false for them, because their elements are not in boxes. A `System.Array` cannot be converted to `object`.
* **Type identity** is the address of a vtable, and every module has its own. A cast fails for an object from another module.
* **Enums and structs:** `ToString` of enums, and `Equals` and `GetHashCode` of structs without their own, are generated as code that compares the fields in order. The hash codes differ from those of .NET.
* **Array access** checks the index and throws an `IndexOutOfRangeException`. An exception that nothing catches calls `panic` (`0x0001:0x0002`) with its text. A null reference or a division by zero that nothing catches traps. A host without `panic` traps at this syscall instead, with the message `unknown syscall 0x0001:0x0002`; the stack trace names the reason.
* **Strings** are UTF-8. `Length` and the indexer count bytes, so they match .NET only for ASCII text.

### Diagnostics

All errors in reachable code are reported, as `File.cs(line): error SCILnnn: message` if there is a PDB.

| Code | Meaning |
| :--- | :--- |
| `SCIL001` | Input file, entry point, an assembly that does not use `SevmCore`, or a feature that needs a reference to `Sevm.Net.Standard` |
| `SCIL002`, `SCIL003` | No longer used |
| `SCIL004` | Generics that cannot be translated, see section 5.6 |
| `SCIL005` | Function pointers with a native calling convention, the address of a method that is not static, delegates that are not made from a method |
| `SCIL006` | No longer used |
| `SCIL007` | `is`, `as` and casts from one array type to another, and an array of classes as an `IList<T>` of their base class |
| `SCIL008` | `checked` arithmetic |
| `SCIL009` | Finalizers |
| `SCIL010` | Native pointers, `stackalloc` |
| `SCIL011` | No longer used |
| `SCIL012` | Reflection |
| `SCIL013` | Multi-dimensional arrays |
| `SCIL014` | A type or member that is not available |
| `SCIL015` | Wrong use of an interop attribute |
| `SCIL016` | Anything else that is not supported, such as `volatile` |
| `SCIL017` | The method needs too many registers |
| `SCIL018` | Explicit layout, or a type that is too large |
| `SCIL019` | A `System.Array` used as `object`, or an array of strings or arrays used as `object[]` |

---

## 3. Custom SDK Attributes (`sevmciltcore.dll`)

Script projects compile with `<NoStdLib>true</NoStdLib>` against these lightweight assemblies instead of the .NET libraries:

| Assembly | Content | Works in |
| :--- | :--- | :--- |
| `SevmCore.dll` | Primitives, `String`, `Math`, `BitConverter`, exceptions, arrays and the types that the C# compiler needs | Every host |
| `sevmciltcore.dll` | The transpiler SDK: the attributes below, `Memory`, `MathOps` and `SevmString` | Every host |
| `Sevm.Net.Standard.dll` | `Console`, `File`, `Environment`, `[DllImport]`, the arguments of `Main`, the binding of native functions, and the syscall declarations in `Sevm.Net.Standard.Posix` | `sevm-urt` |

`SevmCore` uses `core.panic` (`0x0001:0x0002`), which a host may leave out, and the syscalls for [stack traces and exceptions](../DESIGN.md#stack-traces), which every VM has. The transpiler finds all three assemblies next to the input. `[SevmDllImport]` and `Main(string[])` need `Sevm.Net.Standard` there, even if the code does not use a type from it.

The SDK has these custom metadata attributes:

| Attribute | Target | SEVM Emission Effect |
| :--- | :--- | :--- |
| `[SevmEntry]` | `static` method | The program starts here. Default: the entry point of the assembly, or the only static method `Main`. It returns `void`, `int`, `Task` or `Task<int>`. The generated function `$entry` has `SYM_FLAG_ENTRY` (`0x0008`); it runs `$module_init`, then passes the arguments. |
| `[SevmExport("alias")]` | Static method / `static` field | Sets `SYM_FLAG_EXPORT` (`0x0002`); uses `"alias"` if provided, else mangled name. If there are static constructors, the export is a small function that runs `$module_init` first. `Direct = true` leaves this function out, for modules whose users call another export before. |
| `[SevmImport("libName")]` | `extern` method / field | Also `[SevmImport("libName", "symbol")]`; without a symbol, the plain name of the member. Emits `SYM_LIBRARY` entry for `"libName"` + `SYM_FUNCTION`/`SYM_GLOBAL` with `SYM_FLAG_IMPORT` (`0x0004`). |
| `[SevmSyscallExists(nsId, fnId)]` | `static extern bool` method without parameters | Call sites emit `SYSCALLT` (`0x27`), which tells whether the host has the syscall. Without the numbers in the attribute, they are the two parameters of the method, and call sites emit `SYSCALLRT` (`0x29`). |
| `[SevmSyscall(nsId, fnId)]` | `static extern` method | Call sites emit `SYSCALL` (`0x26`) directly with `ns_id` and `fn_id` without a Symbol Table entry. Without the numbers in the attribute, they are the first two parameters of the method, and call sites emit `SYSCALLR` (`0x28`). |
| `[SevmTagged]` | `ulong` or `long` field | With `--gc`, the [layouts](GarbageCollector.md#layouts) of the object, array, frame or static data list the word as tagged: it is a reference if its high bits say so. |
| `[SevmReinterpret]` | `static extern` method with one argument | Call sites use the argument as the result type, without code. Both have 8 bytes. Turns a `MemPtr` or `ulong` into a reference to a class. |
| `[SevmReadOnly]` | `static` field | Sets `SYM_FLAG_READONLY` (`0x0010`) on the `SYM_GLOBAL` entry. The value must be a constant, because it is stored in the file. |

---

## 4. Type System & Memory Layout Mapping

### 4.1 Primitive Mapping (`CIL` $\rightarrow$ `SEVM dtype`)

| C# / CIL Type | SEVM `dtype` | Size (bytes) | Register Representation |
| :--- | :--- | :--- | :--- |
| `sbyte` / `int8` | `0x01` (`int8`) | 1 | Sign-extended in 64-bit register |
| `short` / `int16` | `0x02` (`int16`) | 2 | Sign-extended in 64-bit register |
| `int` / `int32` | `0x03` (`int32`) | 4 | Sign-extended in 64-bit register |
| `long` / `int64` | `0x04` (`int64`) | 8 | Raw 64-bit two's complement |
| `byte` / `bool` | `0x05` (`uint8`) | 1 | Zero-extended in 64-bit register |
| `ushort` / `char` | `0x06` (`uint16`) | 2 | Zero-extended in 64-bit register |
| `uint` / `uint32` | `0x07` (`uint32`) | 4 | Zero-extended in 64-bit register |
| `ulong` / `uint64` | `0x08` (`uint64`) | 8 | Raw 64-bit unsigned |
| `float` / `single` | `0x09` (`single`) | 4 | IEEE 754 float32 in low 32 bits |
| `double` | `0x0A` (`double`) | 8 | IEEE 754 float64 |
| `class` / `T[]` / `string` / `ref` | `0x0B` (`memptr`) | 8 | `(slot_id << 32) \| offset` (`0` = `null`) |

### 4.2 Object, Array, String & Host-Mapped Layouts

* **1D Array (`T[]`):**
  * Allocated via `ALLOC` (`0x15`) with byte size `4 + (length * sizeof(T))`.
  * `[0..3]`: `uint32 Length`
  * `[4..end]`: Contiguous elements (`element_offset = 4 + index * sizeof(T)`).
* **String (`string`):**
  * String literals (`ldstr`) are deduplicated and emitted into the `.sevm` **`Data Section`**, each with a read-only local symbol `$str_<n>` that code loads with `LOAD_SYM`.
  * `[0..3]`: `uint32 ByteLength` (UTF-8 byte count, excluding null terminator)
  * `[4..4+ByteLength]`: UTF-8 bytes followed by `0x00` null terminator (allows zero-copy `const char*` access by C hosts at `ptr + 4`).
* **Host-Mapped C-Strings / Buffers (`SEVM_MemMap`):**
  * Host applications can map raw C strings (`const char*`) or buffers directly into a slot via `SEVM_MemMap(vm, ptr, len)` (returning a `slot_id` packed into `MemPtr` `(slot_id, 0)`).
  * SDK helper methods (`SevmString.FromCStr(MemPtr cstr)` / `SevmString.AsCStr(string s)`) bridge between raw null-terminated host buffers and length-prefixed SEVM strings without forced copying.
* **Class Instance (`class`):**
  * Allocated via `ALLOC` (`0x15`) with byte size `8 + sum(aligned_field_sizes)`.
  * `[0..7]`: `MemPtr vtable_ptr` (points into `Data Section`).
  * `[8..end]`: Instance fields laid out sequentially in inheritance order (base class fields first, then derived class fields), naturally aligned to `min(field_size, 8)`.
* **Struct (`struct`):**
  * **Local structs:** Scalarized into consecutive registers when small ($\le 4$ fields) or kept in the *frame block* when large, passed by `ref`, or when their address is used (`ldloca`). A method that needs one allocates a single frame block with `ALLOC` on entry and releases it with `FREE` before every `RET`.
  * **Embedded structs (inside classes/arrays):** Flattened inline at their field offset with no `vtable_ptr` header.

---

## 5. Name Mangling & VTable Emission

### 5.1 Symbol Name Mangling
To preserve namespaces, classes, and overloaded methods in SEVM's flat Symbol Table:
* **Methods:** `<Namespace>.<Class>::<MethodName>(<ParamType1>,<ParamType2>)`
  * Example: `Game.AI.Bot::Move(single,single)`
* **Static Fields:** `<Namespace>.<Class>::<FieldName>`
* Primitive types have their SEVM names (`int32`, `single`), and `bool`, `char`, `string`, `object`, `memptr`. Conversion operators append `:<ReturnType>`.
* **VTables:** `<Namespace>.<Class>::$vtable`. The 32 bytes before it, `<Namespace>.<Class>::$type`, describe the type (section 5.3).
* **Interfaces:** `<Namespace>.<Interface>::$interface`, `<Type>::$interfaces` and `<Type>::$as_<Interface>` (section 5.4). Functions that open a box have the name of the method and `$boxed`.

### 5.2 Virtual Dispatch (`virtual` / `override`)
For each class hierarchy defining `virtual` methods, `sevmciltc` assigns each virtual slot a 0-based index:
1. `sevmciltc` writes a contiguous table of 8-byte placeholder `MemPtr`s into the **`Data Section`** (`slot_count * 8` bytes).
2. For each slot `i`, `sevmciltc` appends a **Relocation Table Entry**:
   * `DataOffset` = byte offset of slot `i` in `Data Section`
   * `SymbolIndex` = Symbol Table index of the concrete override `SYM_FUNCTION`
   * `Addend` = `0`
   * Slots that the program never calls on a type or its base classes stay `0`, and their methods are not translated.
3. At a `callvirt` site (`obj.Method(a, b)`):
   * `LOAD memptr r_vtbl, [r_obj + 0]` (`0x13`)
   * `LOAD memptr r_fn, [r_vtbl + slot_index * 8]` (`0x13`)
   * Place `r_obj` in `r0`, `a` in `r1`, `b` in `r2`
   * `CALL_PTR arg_count=3, ret_reg=..., fn_ptr_reg=r_fn` (`0x24`)

### 5.3 Type Information, Casts & Boxes
Classes, structs and array types that the program creates, boxes or tests for have a description in front of their vtable. The address of the vtable is the identity of the type.

| Offset | Content |
| :--- | :--- |
| `-32` | `uint64`: bits 0–7: `0` class, `1` struct or enum, `2` string or array. For structs, bits 8–15: kind of number, which is the same for an enum and its underlying type, or `0`; bits 16 and up: size in bytes |
| `-24` | Address of the list of interfaces, or `0` |
| `-16` | VTable of the base type, or `0`. For an array of a class: the array of the base class |
| `-8` | Address of the name as a string. `Object.ToString` returns it |

* **`isinst`, `castclass`** call functions of `SevmCore` (`System.SevmRuntime`), which follow the base types or search the list of interfaces. A wrong cast throws an `InvalidCastException`. A cast to the type that a value has anyway needs no code.
* **`box`** allocates `8 + sizeof(T)` bytes: the vtable of the struct, then the value. `unbox` compares the types and gives the address of the value.
* **Strings and arrays** are put into a box of 16 bytes, the vtable and the reference, when an argument, variable, field, element or result of the type `object` or an interface receives them. `null` stays `null`. A cast to `string` or an array type takes the reference out again.
* In the vtables and interface tables of structs and strings, a small function `…$boxed` passes the content of the box to the method.
* Without `--gc`, boxes stay in memory like all objects.
* **`GetType()`** makes a `Type` with `Name`, `FullName` and `ToString`, for logs. Two of them are equal (`==`, `Equals`) if the objects have the same type. `Name` is as in .NET, for example ``List`1``; `FullName` has no assemblies in the names of type arguments. There is nothing else, and no `typeof`.

### 5.4 Interface Dispatch
The list of interfaces has pairs of `<Interface>::$interface` and the address of a table with the methods of the type in the order of the interface, and ends with 8 zero bytes. It contains only interfaces that the program uses, and only slots that it calls. A `callvirt` through an interface searches the list in a loop at the call site, loads the method, and uses `CALL_PTR`. Its cost grows with the number of interfaces of the type. If the class of the object is sealed and known, the call is direct.

### 5.5 Exceptions
Design and reasons: [Exceptions.md](Exceptions.md). The VM has one [handler](../INSTRUCTIONS.md#exceptions-exc) for each frame, so the code changes it at the borders of every `try`.

| CIL | Code |
| :--- | :--- |
| First instruction of a `try` | `EXC handler`. The exception will be in the first register of the evaluation stack |
| `leave` | `EXC handler` with the handler that belongs to the target, or none, if it is another one than here. Then `JMP` |
| `throw` | Calls `SevmRuntime.Throw`, which records the stack trace, and `Raise`, which contains `EXC throw`. Behind it, `SevmRuntime.Unhandled` tells the VM the type and the message, and calls `panic` |
| `throw;` | Calls `SevmRuntime.Rethrow` with the object of the `catch` block, which has a register for it |

* **The handler** is code behind the method. It sets the handler of the `try` around this one, and with `--gc` the top of the shadow stack. `SevmRuntime.Caught` makes objects of null references, divisions by zero and [exceptions of the host](Exceptions.md#exceptions-from-the-host). Then the code compares the type with that of each `catch`, runs the filters, and throws the exception again if nothing wants it.
* **`finally`** exists once in the code, and has a register that says where to go on. A `leave` through it writes the number of its target there and jumps to the block. A handler writes the exception. At the end of the block, the code compares the number with those of all targets, and otherwise throws the exception again. A jump out of several blocks runs them from the inside out.
* **An exception that nothing catches** still runs the `finally` blocks on its way, then ends the program. A trap that no handler can catch, such as a stack overflow, does not run them, and neither does `Environment.Exit`.
* **Filters** (`when`) run after the search has left the methods inside, unlike in .NET. An exception in a filter means `false`, as in .NET.
* **Exceptions of other modules** have other types. `catch (Exception)` gets a `RuntimeWrappedException` for them, and `throw;` throws the original one.
* **No memory** for the `OutOfMemoryException` itself ends the program.
* **Without `--gc`,** the frame block and the block for more than 16 arguments (section 4.2) of a method that an exception leaves stay in memory, like the exception.
* **An exception that leaves a static constructor** ends the program, because these run before `Main`. There is no `TypeInitializationException`.

### 5.6 Generics
Every set of arguments gets its own copy of a generic type or method (decision D-50). A copy is translated like any other type: with its own layout, vtable, static fields and static constructor. `List<int>` stores numbers and not boxes, and nothing looks up a type at run time.

* **Names:** a copy has the full name with its arguments, `Stack`1<System.Int32>::Push(int32)`. `Object.ToString` gives the name of .NET, `Stack`1[System.Int32]`.
* **Only what is used:** a type exists when something mentions it, and its methods when something calls them.
* **`constrained.`** on a reference type loads the reference and calls the method. On a struct, it calls the method of the struct without a box. `x == null` with a struct needs no code.
* **`in` and `out`:** the list of interfaces of a type (section 5.4) also contains the ones that variance allows, if the program uses them. If a string or array goes through one as an `object`, a generated method puts it into a box.
* **`T?`** is `System.Nullable`, with 1 byte for `HasValue` in front of the value. Its box is the box of the value, or `null`.
* **Equality and order:** `SevmRuntime.AreEqual<T>` and `Compare<T>` are what `EqualityComparer<T>.Default` and `Comparer<T>.Default` are in .NET. The transpiler writes their code for each type: a comparison for numbers and enums, a call for types with `IEquatable<T>` or `IComparable<T>`. `new T()` works in the same way.

`SCIL004` stays for:

* Exported methods with type parameters, or in generic types. A host could not name the copy that it wants.
* Virtual methods and interface methods with type parameters *of their own*. Those of their type are fine.
* A type or method that needs a copy of itself with a larger argument each time, such as `F<T>` calling `F<List<T>>`. The limit is 12 levels.

### 5.7 Delegates
A delegate is an object with three fields of `System.Delegate`: `target`, `method`, and `list`, which only a delegate for several methods has. A call is `CALL_PTR` to `method` with `target` as the first argument, as in an instance method. It costs two loads more than a call through a pointer, and ends with a `NullReferenceException` for `null`.

| What the delegate is made of | `method` |
| :--- | :--- |
| Lambdas, and methods of classes that are not virtual | The method itself |
| Static methods, methods of structs and strings, virtual and interface methods, `extern` methods | `System.Object::$delegate_…`, a function that brings the arguments into the right form and calls the method |
| Extension methods with a target | The method itself, unless its result is a struct or the target a string or array |
| Several methods, `a + b` | `$list` of the delegate type, which calls all of them. `target` is the delegate itself |

* **`in` and `out`:** a `Func<Cat>` is a `Func<Animal>` without any work. Where a string or array becomes an `object`, a new delegate around the old one makes the boxes. Casts from `object` compare the exact type, so `(Func<object>)(object)text` throws an `InvalidCastException` for a `Func<string>`, unlike in .NET.
* **Events** are the code of the C# compiler, which uses `Delegate.Combine` and `Remove`.
* **Memory:** without `--gc`, delegates and closures stay in memory like all objects. The C# compiler makes only one object for a lambda without a closure.
* **There is no** `Method`, `DynamicInvoke` or `BeginInvoke`.

### 5.8 Arrays as Collections, and `yield`
Loops over an array or a string are loops with an index. No collection is involved.

* **The box of a `T[]`** has the interfaces of `System.ArrayOf<T>` in `SevmCore`: `IList<T>`, `IReadOnlyList<T>`, `IList` and all that belong to them. Its methods get the array itself, not the box. They are in the module only if the program uses an array as one of these interfaces.
* **Through `out`,** a `Cat[]` is an `IEnumerable<Animal>` and an `IReadOnlyList<Animal>`, and a `string[]` is an `IEnumerable<object>`. In .NET, a `Cat[]` is also an `IList<Animal>`. Here this is an error, `SCIL007`.
* **`yield`** is a class that the C# compiler makes. Its `Dispose`, which `foreach` calls, runs the `finally` blocks around the last `yield return`. `MoveNext` runs them in a `fault` block after an exception, see [Exceptions.md](Exceptions.md).

---

### 5.9 `async` and Threads

The C# compiler turns an `async` method into a struct with a method `MoveNext`. The types that this struct uses are in `Sevm.Net.Standard`, so `sevmciltc` needs nothing for it. At its first wait, the builder writes the new `Task` into the struct, moves the struct into a box, and keeps a delegate to the `MoveNext` of the box in the task. A method that never waits allocates only its task.

One mutex protects all tasks, events and semaphores (decision D-51). It is held for a few instructions, never while code of the program runs. Everything that waits, waits for the same condition variable, and looks again after each change.

`sevmciltc` does three things:

- `Main` may return `Task` or `Task<int>`. `$entry` waits for it.
- If the program can call `Thread.Start`, `$entry` waits after `Main` for the threads that are not in the background.
- `Memory.FunctionAddress` also finds the functions with `[SevmExport]` in the library that calls it. They are not exported by the program. With `--gc`, they give the CPU of the new thread its shadow stack.

An atomic syscall needs an address that is a multiple of the size. The elements of a `long[]` have none, because the length in front of them has 4 bytes, so `Interlocked` uses the mutex for them.

## 6. Host Syscall Binding (`[SevmSyscall]`)

Methods marked with `[SevmSyscall(nsId, fnId)]` lower directly to SEVM's `SYSCALL` (`0x26`) instruction without generating a Symbol Table entry.

### 6.1 SDK Attribute Definition (`sevmciltcore`)

```csharp
namespace sevmciltcore
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class SevmSyscallAttribute : Attribute
    {
        public ushort NamespaceId { get; }
        public ushort FunctionId { get; }

        public SevmSyscallAttribute(ushort nsId, ushort fnId)
        {
            NamespaceId = nsId;
            FunctionId = fnId;
        }
    }
}

```

### 6.2 Compile-Time Validation Rules

* **Signature:** Target method must be `static` and `extern` (no CIL body).
* **Namespace ID:** `nsId` must be non-zero (`0x0001`–`0x00FF` for SEVM standard runtime namespaces; `0x0100`–`0xFFFF` for host application namespaces). `0x0000` is rejected at compile time.
* **Supported Types:** All parameter types and the return type must map to valid SEVM primitives, `MemPtr` (`string`, `T[]`, `class`), `ref`/`out` parameters, or `void` (return only).
* **No Symbol Emission:** `sevmciltc` does not emit a `SYM_FUNCTION` or `SYM_NATIVE` entry for `[SevmSyscall]` methods.

### 6.3 Call-Site Lowering & Marshaling

When encountering `call <Method>` where `<Method>` carries `[SevmSyscall(nsId, fnId)]`, `sevmciltc` pops $N$ argument registers (`arg_regs[0..N-1]`) from the virtual evaluation stack and emits:

1. **Direct Arguments ($N \le 16$):**
* Emit `MOV r[i], arg_regs[i]` (`0x10`) for $i = 0 \dots N-1$.
* Set `arg_count = N`.


2. **Overflow Arguments ($N > 16$):**
* Emit `MOV r[i], arg_regs[i]` (`0x10`) for $i = 0 \dots 14$.
* Allocate `(N - 15) * 8` bytes via `SET_IMM64 r255, (N - 15) * 8` (`0x11`) + `ALLOC r255, r15` (`0x15`).
* Emit `STORE dtype[i], [r15 + (i - 15) * 8], arg_regs[i]` (`0x14`) for $i = 15 \dots N-1$.
* Set `arg_count = 16`.


3. **Instruction Emission (`0x26`):**
* Allocate `ret_reg = r[eval_sp++]` if the return type is non-`void` (otherwise `0`).
* Emit the 64-bit `SYSCALL` (`0x26`) instruction encoding `arg_count`, `ret_reg`, `nsId` (`uint16`), and `fnId` (`uint16`).


4. **Overflow Cleanup ($N > 16$):**
* Immediately emit `FREE r15` (`0x16`) after `SYSCALL` returns to release the caller-owned overflow buffer.



### 6.4 Reference & Pointer Semantics Across Syscalls

* **Strings & Arrays:** Passed directly as 8-byte `MemPtr` values (`[uint32 length][payload]`). Host handlers read or mutate the underlying slot via `SEVM_GetMemValuePtr` / `SEVM_GetMemValuePtrWrite`.
* **`ref` / `out` Parameters:** Lowered to `MemPtr`. If a C# local variable's address is taken (`ldloca`) for a `ref`/`out` syscall argument, `sevmciltc` moves that local from a register to the frame block of the method (section 4.2).

---

## 7. Transpiler Pipeline & Register Allocation

```text
  [.dll / .pdb]
        │
        ▼
┌───────────────────┐
│ 1. Loader &       │  Read assembly via Mono.Cecil; reject unsupported
│    Validator      │  opcodes, and external BCL refs.
└───────┬───────────┘
        ▼
┌───────────────────┐
│ 2. Metadata &     │  Compute struct/class field offsets, assign virtual
│    Layout Pass    │  slot indices, build Symbol Table & Data Section.
└───────┬───────────┘
        ▼
┌───────────────────┐
│ 3. CIL -> SEVM    │  Simulate CIL evaluation stack onto registers
│    Codegen Pass   │  r16..r254; lower calls, branches, and memory ops.
└───────┬───────────┘
        ▼
┌───────────────────┐
│ 4. Branch & Reloc │  Resolve CIL branch targets to SEVM byte offsets;
│    Patching Pass  │  emit Relocation Table entries for globals/vtables.
└───────┬───────────┘
        ▼
┌───────────────────┐
│ 5. Binary Writer  │  Serialize Header, Sections, Tables, and optional
│    (.sevm)        │  SHA-256 / X.509 Code Signature.
└───────────────────┘

```

Before the validation, step 1 puts very small methods (at most 20 CIL instructions) into their callers. Such a method has no loops, local variables, attributes and exception handlers, is not virtual, and makes no calls except to others that also disappear. So a stack trace can lack a method that calls nothing, but never one that calls something. `[MethodImpl(MethodImplOptions.NoInlining)]` keeps a method. Assemblies from a Debug build stay as they are.

### 7.1 Per-Method Register Map

Following `INSTRUCTIONS.md`'s 16-register calling convention:

* **`r0`–`r15`:** Call registers. They hold the incoming arguments on entry, and every call made by the method overwrites them.
* **`r16` .. `r(16 + A - 1)`:** The method's `A` arguments (including `this`), copied from `r0`–`r15` or the overflow buffer by the prologue.
* **`r(16 + A)` .. `r(16 + A + L - 1)`:** Registers for the method's `L` CIL local variables. Scalarized structs use one register per field.
* **`r(16 + A + L)` .. `r250`:** Simulated CIL evaluation stack. Each depth has its own register. Copies of locals and arguments stay in the register of the variable until it changes or branches join.
* **`r251`:** Address of the frame block, if the method has one.
* **`r252` .. `r255`:** Reserved scratch registers for address arithmetic, array bounds checks, overflow buffer sizing, and vtable pointer loads.
* *(Guardrail)* If `16 + A + L + max_stack_depth > 251`, `sevmciltc` reports a register-pressure error suggesting splitting the method.

### 7.2 CIL-to-SEVM Instruction Lowering Summary

| CIL Opcode | Lowered SEVM Sequence |
| --- | --- |
| `ldc.i4 <val>` / `ldc.r8 <val>` | `SET_IMM64` (`0x11`) into `r[eval_sp++]` |
| `ldarg <i>` / `starg <i>` | `MOV` (`0x10`) between `r[16 + i]` and `r[eval_sp]` |
| `ldloc <k>` / `stloc <k>` | `MOV` (`0x10`) between `r[16 + A + k]` and `r[eval_sp]`; `stloc` to a type below 32 bits uses `CVT` to keep registers canonical |
| `add`, `sub`, `mul`, `div`, `rem` | Pop `rhs`, `lhs`; emit `MATH2` (`0x01`) with inferred operand `dtype`; push result |
| `ceq`, `clt`, `cgt` | Pop `rhs`, `lhs`; emit `CMP` (`0x20`); push `uint8` `0`/`1` |
| `br <target>` | `JMP` (`0x21`) with placeholder `int32` offset backpatched in Pass 4 |
| `brtrue` / `brfalse <target>` | Pop `cond`; emit `JMP_IF` (`0x22`) (`invert = 0` or `1`) |
| `ldfld` / `stfld <Field>` | Pop `obj_ptr`; emit `LOAD` (`0x13`) / `STORE` (`0x14`) with `offset16 = field.Offset` |
| `newarr <T>` | Compute `4 + count * sizeof(T)`, `ALLOC` (`0x15`), `STORE uint32 [ptr + 0], count` |
| `ldelem` / `stelem` | Compute `offset = 4 + idx * sizeof(T)`, `ADD memptr`, `LOAD` (`0x13`) / `STORE` (`0x14`) |
| `newobj <Ctor>` | `ALLOC` (`0x15`), `LOAD_SYM` (`0x12`) vtable, `STORE` (`0x14`) at `+0`, `CALL_SYM` (`0x23`) ctor |
| `call <Method>` | Marshal args into `r0..r14` (+ overflow buffer in `r15` if $>16$), emit `CALL_SYM` (`0x23`) or `SYSCALL` (`0x26`), `FREE` (`0x16`) overflow buffer if used |
| `callvirt <Method>` | Load `vtable_ptr` at `[obj + 0]`, load method `MemPtr` at `[vtable + slot * 8]`, marshal args, emit `CALL_PTR` (`0x24`) |
| `box`, `unbox`, `isinst`, `castclass` | See section 5.3 |
| `ret` | If non-void, `MOV r0, r[--eval_sp]`; free any local stack-allocated struct/ref slots; emit `RET r0` (`0x25`) |

---

## 8. CLI Interface & Options

Projects that use the package `Sevm.Sdk`, or import `Sevm.Program.props`, run `sevmciltc` as a part of `dotnet build`. [CSHARP-GUIDE.md](CSHARP-GUIDE.md#build-settings) lists the MSBuild properties for the options below.

```bash
sevmciltc <input.dll> -o <output.sevm> [options]

```

| Flag | Description |
| --- | --- |
| `-o, --output <path>` | Output `.sevm` file path (defaults to `<input>.sevm`). |
| `--name <string>` | Overrides Module Name header field (defaults to assembly name). |
| `--author <string>` | Sets Author metadata field in `.sevm` header. |
| `--version <string>` | Sets Version metadata field (defaults to `AssemblyVersion`). |
| `--license <string>` | Sets License metadata field. |
| `--url <string>` | Sets URL metadata field. |
| `--strip-locals` | Omits `SYM_FLAG_LOCAL` symbols from the Symbol Table for smaller release binaries. |
| `--sign <pfx_path>` | Signs the generated `.sevm` binary with an X.509 certificate and sets `IsCodeSigned = 1`. |
| `--sign-password <pw>` | Password for the `.pfx` signing certificate. `sevmasm inspect --verify` checks the result. |
| `--lock-without-threads <fail\|ignore>` | What [`lock`](Exceptions.md#lock) does in a host without threads: throw a `NotSupportedException`, the default, or nothing. |
| `--gc` | Uses the [garbage collector](GarbageCollector.md) of the VM. The program then only runs in a host that turned it on, such as `sevm-urt`. |
| `--gc-stress` | Like `--gc`, but collects at every allocation, to find errors. |
| `--source-lines` | Adds the table with the [source lines](../DESIGN.md#source-lines) of the program and its libraries, except for those of SEVM. Needs the `.pdb` file of the input; a library without one has no lines. |
| `--source-root <path>` | The names of the files are relative to this directory, with `/`. A file outside of it, or in its `obj` or `bin`, has only its name. Default: the current directory. |
| `--dump-asm` | Emits human-readable `.sevmasm` disassembly alongside the binary for debugging. It assembles to the same binary, without a signature. |


## Native P/Invoke Binding (`[SevmDllImport]` / `[DllImport]`)

`sevmciltc` compiles external native library declarations (`static extern`) into lazy-bound FFI thunks targeting the host runtime's FFI syscall namespace (`ns_id = 0x0010`). The thunks use functions of `Sevm.Net.Standard`, so the program must reference it.

### 1. SDK Attribute & Supported Signatures

In `sevmciltcore`, native imports use `[SevmDllImport]` (standard `[DllImport]` metadata on `MethodDefinition.PInvokeInfo` is also recognized by `sevmciltc`):

```csharp
namespace sevmciltcore
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class SevmDllImportAttribute : Attribute
    {
        public string LibraryName { get; }
        public string EntryPoint { get; set; }

        public SevmDllImportAttribute(string libraryName)
        {
            LibraryName = libraryName;
        }
    }
}

```

* **Validation Rules:** The method must be `static extern` (no CIL body). All parameter and return types must map to valid SEVM primitives (`0x01`–`0x0A`), `MemPtr` (`string`, `T[]`, `ref`/`out` pointers; parameters only), or `void` (return only). Native pointers are returned as `ulong` and mapped explicitly with `ffi_map`.
* **No Symbol Table Entry:** Like `[SevmSyscall]`, P/Invoke methods do not emit `SYM_IMPORT` entries; resolution happens dynamically at runtime via `ns_id = 0x0010`.

### 2. Codegen Lowering Strategy

For each distinct native library and imported function, `sevmciltc` emits:

1. **Hidden Global Cache Slots (`Data Section`):**
* One `uint64` slot per unique library name (`$ffi_lib_<hash>`, initialized to `0`).
* One `uint64` slot per imported function (`$ffi_fn_<hash>`, initialized to `0`), plus a read-only `uint8[]` descriptor in `.data` containing the parameter `dtype` codes (`0x01`–`0x0B`), terminated by `0x00`. Library and symbol names are emitted as NUL-terminated UTF-8.


2. **Generated Wrapper Function:**
* **Lazy Resolution Check:** On entry, loads `$ffi_fn_<hash>`. If `0`, loads `$ffi_lib_<hash>` (calling `SYSCALL 0x0010:0x0001` `ffi_load_lib` if `0`), calls `SYSCALL 0x0010:0x0002` `ffi_bind_fn` with the symbol name, return `dtype`, and parameter `dtype` array pointer, and caches the returned `call_id`.
* **Invocation (`SYSCALL 0x0010:0x0003`):**
* Places cached `call_id` into `r0`.
* Adds `4` to every non-null `string` and `T[]` argument, so native code receives the address of the data instead of the length header.
* For $N \le 14$ user arguments: copies arguments `0..N-1` into `r1..rN` and sets `arg_count = N + 1`.
* For $N > 14$ user arguments: copies arguments `0..13` into `r1..r14`, allocates `(N - 14) * 8` bytes via `ALLOC` (`0x15`) into `r15`, writes arguments `14..N-1` via `STORE` (`0x14`), sets `arg_count = 16`, and emits `FREE r15` (`0x16`) immediately after `SYSCALL` returns.


* **Return:** Returns the `SYSCALL` result register via `RET` (`0x25`).

