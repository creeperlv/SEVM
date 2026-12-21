# DESIGN: JavaScript compiler (`sevmjsc`) and runtime (`jsrt`)

**Status:** planned, nothing is implemented. Tasks: [Phase 8 of the plan](../IMPLEMENTATION_PLAN.md#14-phase-8-javascript). Needs [`sevmgc`](SEVMGC.md).

`sevmjsc` translates JavaScript to `.sevm` modules ahead of time. The language is JavaScript as written today: ES modules in strict mode, with normal dynamic semantics.

```text
app.sevm            compiled JavaScript
  ├─ jsrt.sevm        values, objects, operators, library      every host
  │    └─ sevmgc.sevm   memory                                 every host
  └─ jsrt-urt.sevm    console, timers                          sevm-urt only, optional
```

`jsrt` is written in C# and translated with `sevmciltc --gc`, so its own references are tracked without extra work. It uses no syscall except the optional `core.panic`.

## Language

| Supported | Later | Not planned |
| :--- | :--- | :--- |
| `let`, `const`, `var`, functions, arrow functions, closures, default and rest parameters | `async`, `await`, `Promise` (last task of the phase) | `eval`, `new Function`, `with` |
| Classes with fields, private members, accessors, `extends`, `super` | Top-level `await`, `import()` of a separate module | Sloppy mode, scripts that are not modules |
| Destructuring, spread, template literals, `?.`, `??`, logical assignment | `RegExp`, `Date`, `BigInt`, typed arrays, `WeakMap`, `WeakRef` | `Intl`, source text of functions |
| `try`, `catch`, `finally`, `throw` | `Proxy`, `Reflect` | `require` |
| `for…of`, iterators, generators | Labelled edge cases found by tests | |
| `import`, `export`, live bindings, cycles | | |

Unsupported syntax is a compile error with file, line and column (`SJSnnn`), and an unsupported library member is `undefined`, as in any older engine.

**Limited library:** `Object`, `Function` (`call`, `apply`, `bind`), `Array`, `String`, `Number`, `Boolean`, `Symbol` (with the well-known symbols that the language uses), `Math`, `JSON`, `Map`, `Set`, the `Error` classes, `globalThis`, `parseInt`, `parseFloat`, `isNaN`, `isFinite`. String methods that need a regular expression accept only strings.

## Values

A value is one 64-bit word. Numbers are plain doubles. Everything else uses the range of NaN bit patterns that arithmetic never produces:

| High 16 bits | Meaning |
| :--- | :--- |
| up to `0xFFF8` | `double`. NaN is always `0x7FF8…` or `0xFFF8…` with zeros |
| `0xFFF9` | `undefined`, `null`, `false`, `true` |
| `0xFFFA` | Internal marks: exception, variable not initialised, hole in an array |
| `0xFFFB` | Reserved |
| `0xFFFC` | Reference to a string |
| `0xFFFD` | Reference to an object or function |
| `0xFFFE` | Reference to a symbol |
| `0xFFFF` | Reference to an internal block, such as a scope of captured variables |

The low 32 bits of a reference are the memory id. Shifting left by 32 gives the `MemPtr`, in one instruction. References always point to the start of a block.

- `v < 0xFFF9…` (unsigned) means number. `v >= 0xFFFC…` means reference, which is the test in `sevmgc`.
- A double from outside, for example from a host, must have a NaN replaced by the normal one before it becomes a value.
- There is no separate integer form. In this VM, `add double` costs the same as `add int64`.

## Objects

- **Object:** shape, prototype, property slots, and elements for arrays. A *shape* is the shared list of property names and their slots. Objects built in the same way have the same shape.
- **Property access** in compiled code compares the shape with that of the last access at this place, and takes the slot directly if they match. Otherwise it calls `jsrt`.
- **Strings** are immutable sequences of UTF-16 units, stored with 1 byte per unit if all are below 256, else with 2. Property names are interned. `+` builds a tree that becomes flat when it is read, so that appending in a loop stays fast.
- **Functions** are objects with the address of the code and the scope of captured variables. Only captured variables live in a scope block, the others in registers.

## Calls

| Register | Content |
| :--- | :--- |
| `r0` | The function object |
| `r1` | `this` |
| `r2` | Number of arguments; bit 31 is set for `new` |
| `r3`–`r14` | Arguments 0–11 |
| `r15` | Block with the arguments from 12 on, owned by the caller |

A function fills missing parameters with `undefined`. If the target is known when compiling, the call goes directly to a second entry without this check.

**Exceptions:** `throw` stores the value in `jsrt` and returns the exception mark. After each call that can throw, the code compares the result with the mark, and jumps to the handler or returns the mark too. These are two instructions. An exception that leaves an exported function ends in `panic` with its text.

A trap of the VM is not a JavaScript exception and cannot be caught. This includes a call depth that is too high, which other engines report as `RangeError`.

## Compiler

1. **Parse** each file. Reports syntax errors.
2. **Resolve** scopes, captured variables and modules.
3. **Lower** to a simple intermediate form with explicit control flow. Generators become state machines here.
4. **Infer** which values are always numbers. Loops and arithmetic on them need no checks.
5. **Generate** code: fast paths inline, all else as calls to `jsrt`, such as `js_add(a, b)`. Protects references by the [rules of sevmgc](SEVMGC.md#rules-for-compilers), in one place of the compiler, so that it can also produce [native code](SEVMGC.md#registers).
6. **Write** the module with `Sevm.Format`.

If a function needs more than the available registers, further variables stay in its frame on the shadow stack.

## Modules

Both forms use the same rules and can be mixed. Objects pass freely between them, because all share one `jsrt` and `sevmgc`.

### Bundled

```text
sevmjsc src/main.js -o app.sevm
```

All files reachable through relative imports (`./math.js`) go into one module. The compiler resolves every binding and reports missing exports. Imports of constant functions become direct calls.

### Separate

```text
sevmjsc lib/math.js --module math -o math.sevm
sevmjsc src/main.js -r math.sevm -o app.sevm
```

```js
import { add } from "math";     // math.sevm, found by the module resolver of the host
```

A plain name is a separate module. `-r` gives the file with its exports, so mistakes are found when compiling, as in C#. `import * as math` and `export * from "math"` need it too. A library may itself consist of several files, which are bundled.

| JavaScript | In the `.sevm` file |
| :--- | :--- |
| `export let count` | Exported global `js:count` with one value. Others read it where it is, so they see changes |
| `export default` | `js:default` |
| Module code | Exported function `js$init` |
| `import { add } from "math"` | Import of the global `js:add` from the library `math` |

A separate library must only change its exports together with the programs that use them, as in C.

### Start

- `js$init` first calls the one of every import, in source order, then runs the code of the module. A flag makes sure that this happens once. For a cycle, the module that is already running is skipped, as the language requires.
- If the code throws, the module keeps the exception, and every later `js$init` throws it again.
- Variables contain the mark *not initialised* until their declaration runs. Reading one earlier throws a `ReferenceError`. The compiler leaves out the check where it can prove that it is not needed.
- Exported variables are roots of the collector.

`import()` of a bundled file works at run time, as soon as `Promise` exists. Loading a separate module at run time needs a new host function and is not part of this phase.

## Host functions

The built-in module `sevm:host` gives access to the syscalls of any host:

```js
import { syscall, syscallExists } from "sevm:host";

if (syscallExists(0x0100, 1))
    syscall(0x0100, 1, 42, "text");
```

They use `SYSCALLR` and `SYSCALLRT`. A number is passed as `int64`, and a string as a pointer to a NUL-terminated UTF-8 copy that is released after the call. The result is a number. Results beyond 2⁵³ lose precision.

`jsrt-urt` uses this for `console` and, with `Promise`, for `setTimeout`. Another host provides its own module instead. The compiler imports `jsrt-urt` only with `--urt`, so that `console` is not missing silently: without it, `console` is an undefined name and gives a warning.

## Differences to other engines

Documented here as they are found. Known now: no `RangeError` for deep recursion, no source text in `Function.prototype.toString`, `Error` objects have no `stack`, and `sin`, `pow` and similar functions may differ in the last digit, as the standard allows.
