# DESIGN: JavaScript compiler (`sevmjsc`) and runtime (`jsrt`)

**Status:** implemented, [Phase 8 of the plan](../IMPLEMENTATION_PLAN.md#14-phase-8-javascript). How to use it: [JAVASCRIPT-GUIDE.md](JAVASCRIPT-GUIDE.md). Needs the [garbage collector](GarbageCollector.md) of the VM.

`sevmjsc` translates JavaScript to `.sevm` modules ahead of time. The language is JavaScript as written today: ES modules in strict mode, with normal dynamic semantics.

```text
app.sevm            compiled JavaScript
  ├─ jsrt.sevm        values, objects, operators, library      every host with the garbage collector
  └─ jsrt-urt.sevm    console, timers                          sevm-urt only, optional
```

`jsrt` is written in C# and translated with `sevmciltc --gc`, so its own references are tracked without extra work. It uses no syscall except the optional `core.panic`.

## Language

| Supported | Later | Not planned |
| :--- | :--- | :--- |
| `let`, `const`, `var`, functions, arrow functions, closures, default and rest parameters | Top-level `await`, `import()` of a separate module | `eval`, `new Function`, `with` |
| Classes with fields, private members, accessors, `extends`, `super` | `RegExp`, `Date`, `BigInt`, typed arrays, `WeakMap`, `WeakRef` | Sloppy mode, scripts that are not modules |
| Destructuring, spread, template literals, `?.`, `??`, logical assignment | `Proxy`, `Reflect` | `Intl`, source text of functions |
| `try`, `catch`, `finally`, `throw` | | `require` |
| `for…of`, iterators, generators | | |
| `async`, `await`, `Promise`, asynchronous generators, `for await` | | |
| `import`, `export`, live bindings, cycles, `import()` of a bundled file | | |

Unsupported syntax is a compile error with file, line and column (`SJSnnn`), and an unsupported library member is `undefined`, as in any older engine.

**Limited library:** `Object`, `Function` (`call`, `apply`, `bind`), `Array`, `String`, `Number`, `Boolean`, `Symbol` (with the well-known symbols that the language uses), `Math`, `JSON`, `Map`, `Set`, `Promise`, the `Error` classes, `globalThis`, `parseInt`, `parseFloat`, `isNaN`, `isFinite`. String methods that need a regular expression accept only strings.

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

- `v < 0xFFF9…` (unsigned) means number. `v >= 0xFFFC…` means reference, which is the test in the collector.
- A double from outside, for example from a host, must have a NaN replaced by the normal one before it becomes a value.
- There is no separate integer form. In this VM, `add double` costs the same as `add int64`.

## Objects

- **Object:** shape, prototype, property slots, and elements for arrays. A *shape* is the shared list of property names and their slots. Objects built in the same way have the same shape.
- **Property access** in compiled code compares the shape with that of the last access at this place, and takes the slot directly if they match. Otherwise it calls `jsrt`. See [Caches](#caches).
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

A function fills missing parameters with `undefined`.

**Exceptions:** `throw` stores the value in `jsrt` and returns the exception mark. After each call that can throw, the code compares the result with the mark, and jumps to the handler or returns the mark too. These are two instructions. An exception that leaves an exported function ends in `panic` with its text.

A trap of the VM is not a JavaScript exception and cannot be caught. This includes a call depth that is too high, which other engines report as `RangeError`.

## Compiler

1. **Parse** each file. Reports syntax errors.
2. **Resolve** scopes, captured variables and modules.
3. **Infer** which variables and expressions always have the same type. Loops and arithmetic on numbers need no checks.
4. **Generate** code straight from the syntax tree: fast paths inline, all else as calls to `jsrt`, such as `js_add(a, b)`. References in registers need no protection from the [collector](GarbageCollector.md#rules-for-compilers).
5. **Write** the module with `Sevm.Format`.

Each function is translated twice. The first time counts how often constants are used, and the second time keeps the frequent ones in registers. If a function needs more than the available registers, its variables move to blocks of the collector, like captured ones.

A generator or asynchronous function becomes two functions: one that creates its state, and one that continues it. While it waits, its registers are in a block.

The parser is [Acornima](https://github.com/adams85/acornima), under the BSD 3-Clause license. Only `sevmjsc` depends on it.

### Caches

Each place that uses a property by name has a few words in the data of its module. They tell where the property was the last time:

| Access | The cache is valid if | Then |
| :--- | :--- | :--- |
| Property of the object itself | The shape is the same | The value is in the known slot |
| Inherited property, or one of a string | The shape and the *epoch* are the same | The value is at a known address |
| New property in an assignment | The shape and the epoch are the same, and the object has no flags | The object gets the value and the next shape |
| Global name | The epoch is the same | The value is at a known address |

`jsrt` increases the epoch whenever a property of a prototype or of the global object comes, goes, or gets other attributes. Programs normally do so only at their start. Getters, setters, and objects with a shape of their own (after `delete`, `Object.freeze`, or more than 64 properties) always use the runtime.

`--no-optimize` turns off the caches and the inference. The results are the same.

### Command line

```text
sevmjsc <main.js> [-o <output.sevm>] [options]
```

| Option | Effect |
| :--- | :--- |
| `--urt` | `console` and timers of `sevm-urt` |
| `--module <name>` | A separate module: exports, and no entry function |
| `-r <file.sevm>` | A separate module that the program can import, any number of times |
| `--name`, `--author`, `--version`, `--license`, `--url` | Metadata of the module |
| `--strip-locals` | Removes the names of internal functions |
| `--no-optimize` | No caches and no inference, to find errors |
| `--dump-asm` | Also writes `<output>.sevmasm` |

| Code | Meaning |
| :--- | :--- |
| `SJS001` | A file cannot be read or written |
| `SJS002` | Syntax error |
| `SJS003` | Not supported |
| `SJS004` | A module is not found |
| `SJS005` | An export is missing or not clear |
| `SJS006` | Warning: a name is not defined |
| `SJS007` | The program is too large or too complex |

## Modules

Both forms use the same rules and can be mixed. Objects pass freely between them, because all share one `jsrt`.

### Bundled

```text
sevmjsc src/main.js -o app.sevm
```

All files reachable through relative imports (`./math.js`) go into one module. The compiler resolves every binding and reports missing exports.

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
| `export { add } from "math"` | A global `js>…` whose name contains the module and the symbol `js:add`. Importers go straight to `math` |

A separate library must only change its exports together with the programs that use them, as in C.

### Start

- `js$init` first calls the one of every import, in source order, then runs the code of the module. A flag makes sure that this happens once. For a cycle, the module that is already running is skipped, as the language requires.
- If the code throws, the module keeps the exception, and every later `js$init` throws it again.
- Variables contain the mark *not initialised* until their declaration runs. Reading one earlier throws a `ReferenceError`. The compiler leaves out the check where it can prove that it is not needed.
- Exported variables are roots of the collector.

`import()` of a bundled file runs it at that time. Loading a separate module at run time needs a new host function and is not part of this phase.

## Host functions

The built-in module `sevm:host` gives access to the syscalls of any host:

```js
import { syscall, syscallExists } from "sevm:host";

if (syscallExists(0x0100, 1))
    syscall(0x0100, 1, 42, "text");
```

They use `SYSCALLR` and `SYSCALLRT`, with up to 8 arguments. A number is passed as `int64`, a boolean as 0 or 1, `null` and `undefined` as 0, and a string as a pointer to a NUL-terminated UTF-8 copy that is released after the call. The result is a number. Results beyond 2⁵³ lose precision.

`createBuffer(size)` gives memory that a syscall can fill: an object with `length`, `get(i)`, `set(i, value)`, `text(start, end)` for UTF-8 text, and `write(text, at)`, which returns the number of bytes. As an argument, it is the address of its first byte.

`jsrt-urt` has `console`, `performance.now` and the timers, and uses the syscalls of `sevm-urt` for them. Another host provides its own module instead. The compiler imports `jsrt-urt` only with `--urt`, so that `console` is not missing silently: without it, `console` is an undefined name and gives a warning.

## Differences to other engines

The tests compare programs with Node.js 26. These differences are known:

- **Limits:** no `RangeError` for deep recursion, but a trap that ends the program. `JSON` accepts at most 400 levels. One thread at a time may run JavaScript in a VM.
- **Errors:** they have no `stack`. Messages of the library can differ, and `console.log(error)` shows no stack.
- **Functions:** `Function.prototype.toString` has no source text. `(a?.b)()` calls `b` without `this`.
- **Numbers:** `sin`, `pow` and similar functions may differ in the last digit, as the standard allows, and so may the digits of large numbers in a radix other than 10. `Math.random` gives the same numbers in every run, unless the program has `jsrt-urt`.
- **Strings:** `localeCompare` compares code units, and the methods for a locale ignore it. There is no `normalize`, `isWellFormed` and `toWellFormed`.
- **Library:** `Set` has no `union` and similar methods. Property names stay in memory until the VM ends.
- **Modules:** two modules that use `import * as` for the same separate module get different objects with the same content.
