# Writing programs in JavaScript

How to write a JavaScript program for SEVM. The exact rules, and all differences to other engines, are in [JSCompiler.md](JSCompiler.md). Working examples are in [samples/javascript](../../samples/javascript), and in [samples/stdio](../../samples/stdio) for a host of your own.

`sevmjsc` translates JavaScript ahead of time. The language is that of ES modules today, without `eval`, regular expressions, `Date` and typed arrays.

## First program

A project uses the package `Sevm.Sdk`, and names the main files of its modules:

```xml
<Project Sdk="Sevm.Sdk/0.1.0">
  <ItemGroup>
    <SevmJavaScript Include="main.js" Urt="true" />
  </ItemGroup>
</Project>
```

```js
import { greet } from "./greet.js";

console.log(greet("World"), [1, 2, 3].map(x => x * x));
setTimeout(() => console.log("later"), 100);
```

`dotnet build` writes `main.sevm`, which contains all imported files, and the runtime `jsrt.sevm` and `jsrt-urt.sevm` next to it. Run it there:

```powershell
sevm-urt bin/Debug/netstandard2.0/main.sevm
```

`sevm-urt` comes from the CMake build, and must be built with the garbage collector, as it is by default. [CSHARP-GUIDE.md](CSHARP-GUIDE.md#getting-the-sdk) tells how to make the package. Inside this repository, a project can import `src/tools/sevmciltcore/Sevm.Program.props` instead, as the sample does.

A project can have C# and JavaScript. Both become modules of their own.

| Metadata | Effect |
| :--- | :--- |
| `Urt` | `true` adds `console`, `performance.now` and the timers. They work only in `sevm-urt` |
| `Module` | Makes a separate module with this name, for other modules to import |
| `References` | The separate modules that this one imports: the `Module` of earlier items, or `.sevm` files, with `;` between them |
| `Options` | More [options of `sevmjsc`](JSCompiler.md#command-line) |

Errors appear in the build with their file, line and column.

## Without a project

`sevmjsc` also works alone:

```powershell
dotnet sevmjsc.dll main.js -o main.sevm --urt
```

The two modules of the runtime must be where the host looks for modules. For `sevm-urt`, that is the directory of the program, and the one of `--lib-path`.

## Several modules

Files that are imported by a path, such as `./greet.js`, become part of the module. A plain name is a separate `.sevm` file, which several programs can share:

```xml
<SevmJavaScript Include="statistics.js" Module="statistics" />
<SevmJavaScript Include="tasks.js" Urt="true" References="statistics" />
```

```js
import { Statistics } from "statistics";
```

Objects, classes and changing variables work across modules as inside of one. Build the programs again if the exports of a separate module change.

## In your own host

A program without `Urt` needs only `jsrt.sevm`, which uses no syscalls. The host turns on the garbage collector before it loads the first module, and finds `jsrt.sevm` in its module resolver. [samples/stdio/host](../../samples/stdio/host/Program.cs) does both.

The module `sevm:host` calls the syscalls of the host:

```js
import { syscall, syscallExists, createBuffer } from "sevm:host";

const file = syscall(0x0100, 5, "data.txt", "r");     // namespace, function, arguments
const buffer = createBuffer(1000);
const n = syscall(0x0100, 3, buffer, 1, buffer.length, file);
const text = buffer.text(0, n);
```

After the main file, the entry function runs the jobs of promises until there are none. It returns 1 after an exception that nothing caught, else 0.

## Speed

An interpreter runs the program, so it is far slower than in a browser: [STATUS.md](../../STATUS.md) has numbers. What helps:

- Variables that always hold a number need no checks: do not mix types in one variable.
- Give all properties to an object in its constructor or literal, always in the same order. Then the compiled code finds them without the runtime.
- Avoid `delete` and changes of prototypes while the program runs.
- `for (let i = 0; i < a.length; i++)` is faster than `for…of`, which is faster than `forEach`.
