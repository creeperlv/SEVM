# A host with its own stdio

A C# program embeds SEVM and gives it four syscalls: `fopen`, `fread`, `fwrite` and `fclose`. Programs for SEVM, also written in C#, use them through the class `libc.stdio`. `sevm-urt` is not involved.

| Project | Runs on | Content |
| :--- | :--- | :--- |
| [host](host) | .NET | Runs a `.sevm` file and implements the syscalls, in [StdioSyscalls.cs](host/StdioSyscalls.cs) |
| [libc](libc/stdio.cs) | SEVM | The library: class `stdio` in the namespace `libc` |
| [hello](hello/Program.cs) | SEVM | Prints `Hello, World!` |
| [echo](echo/Program.cs) | SEVM | Copies standard input to standard output |
| [javascript](javascript) | SEVM | The same library and both programs in JavaScript |

## Running it

In PowerShell, from the root of the repository. Build SEVM and tell the host where the native library is:

```powershell
cmake --preset msvc-x64
cmake --build --preset msvc-x64
$env:PATH = "$PWD\build\msvc-x64\bin\Release;$env:PATH"
```

Build a program and run it. The build makes the `.sevm` file next to the `.dll`:

```powershell
dotnet build samples/stdio/echo -c Release
"one", "two" | dotnet run --project samples/stdio/host -- samples/stdio/echo/bin/Release/netstandard2.0/echo.sevm
```

The programs in JavaScript need the runtime `jsrt.sevm` next to them. The CMake build has made it, and the compiler `sevmjsc`:

```powershell
dotnet build/msvc-x64/tools/sevmjsc/sevmjsc.dll samples/stdio/javascript/echo.js -o build/msvc-x64/tests/js/normal/echo.sevm
"one", "two" | dotnet run --project samples/stdio/host -- build/msvc-x64/tests/js/normal/echo.sevm
```

On Linux, use the preset `gcc` and `export LD_LIBRARY_PATH=$PWD/build/gcc/bin`. On macOS, use the preset `clang` and copy `build/clang/bin/libsevm.dylib` to the output directory of the host.

## The syscalls

They are in namespace `0x0100`, the first one that is free for hosts. Arguments and results are those of the functions in BSD's `stdio.h`, and the numbers are those of BSD's `read`, `write`, `open` and `close`.

| Number | Function | After an error |
| :--- | :--- | :--- |
| 3 | `size_t fread(void *ptr, size_t size, size_t nmemb, FILE *stream)` | Fewer than `nmemb` |
| 4 | `size_t fwrite(const void *ptr, size_t size, size_t nmemb, FILE *stream)` | Fewer than `nmemb` |
| 5 | `FILE *fopen(const char *path, const char *mode)` | `NULL` |
| 6 | `int fclose(FILE *stream)` | `EOF` (-1) |

- **Types.** `size_t` is a `uint64`. `FILE *` is a number that the host gives out, not an address. Text ends with NUL.
- **Standard streams.** The program opens `/dev/stdin`, `/dev/stdout` and `/dev/stderr`, as on BSD. The host knows these names on every operating system. `stdio.stdin`, `stdio.stdout` and `stdio.stderr` are already open.
- **Modes.** `r`, `w`, `a`, each also with `+` and `b`. All files are binary.
- **Wrong use.** A stream that is not open, or a buffer that is too small, ends the program with an error.
- **Not included.** There is no `errno`, `ferror` or `feof`, so a program cannot tell an error of `fread` from the end of the file.

The programs can open every file that the host can. To run programs that you do not trust, check the path in `StdioSyscalls.Open`.
