# Writing programs in C#

How to write a C# program for SEVM, and what differs from .NET. The exact rules are in [CILTranspiler.md](CILTranspiler.md). Working examples are in [samples/csharp](../../samples/csharp), and in [samples/stdio](../../samples/stdio) for a host of your own. [samples/files](../../samples/files) runs a program with files in a host of its own.

## First program

A project uses the package `Sevm.Sdk` in place of `Microsoft.NET.Sdk`. It replaces the .NET libraries with `SevmCore`, so the C# compiler reports everything that is not available. A program for `sevm-urt` also sets `UseSevmNetStandard`, which adds `Console`, `File` and everything else that needs the runtime.

```xml
<Project Sdk="Sevm.Sdk/0.1.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <UseSevmNetStandard>true</UseSevmNetStandard>
  </PropertyGroup>
</Project>
```

The package must be in one of your package sources. [Below](#getting-the-sdk) is how to make it, and how to do without it.

```csharp
using System;

public static class Program
{
    public static void Main() => Console.WriteLine("Hello, World!");
}
```

Build it and run it. The build also translates the program with `sevmciltc`. `sevm-urt` comes from the CMake build.

```text
dotnet build hello -c Release
sevm-urt hello/bin/Release/netstandard2.0/hello.sevm
```

`sevmciltc` translates only code that the program can reach, and rejects only what it finds there. Errors have a code (`SCIL004`) and, if there is a `.pdb`, a source line. The build and the IDE show them like errors of the C# compiler.

## Build settings

A project with `OutputType` `Exe` becomes a module. Other projects are libraries, which become a part of the modules that use them. These properties change the result:

| Property | Effect |
| :--- | :--- |
| `SevmModule` | `true` makes a module of a library, for a host or for other modules. `false` leaves the translation out |
| `UseSevmNetStandard` | `true` adds the library `Sevm.Net.Standard` |
| `SevmModuleName` | Name of the module and its file. Default: `AssemblyName` |
| `SevmModuleVersion` | Default: `Version` |
| `SevmOutput` | Path of the `.sevm` file. Default: the output directory of the project |
| `SevmAuthor`, `SevmLicense`, `SevmUrl` | Metadata of the module |
| `SevmStripLocals` | `true` removes the names of internal functions |
| `SevmLockWithoutThreads` | What `lock` does in a [host without threads](Exceptions.md#lock): `fail`, the default, throws a `NotSupportedException`, and `ignore` does nothing |
| `SevmGarbageCollector` | `true` releases unused objects, see [below](#garbage-collector) |
| `SevmSourceLines` | `true` adds files and lines to stack traces, such as `in Game/Items.cs:16`. The module gets larger, by 12 bytes for each statement, but not slower. The libraries of SEVM have no lines |
| `SevmSourceRoot` | The names of the files are relative to this directory. Default: that of the project. A file outside of it has only its name. So the module is the same on every machine |
| `SevmDumpAsm` | `true` also writes a `.sevmasm` file |
| `SevmSignFile`, `SevmSignPassword` | Signs the module with a `.pfx` file. Do not write the password into the project: pass it with `-p:SevmSignPassword=…` or as an environment variable |
| `SevmTranslator` | Path of a `sevmciltc.dll` that is used instead of building it |

Set them in the project or on the command line, for example `dotnet build -p:SevmDumpAsm=true`.

## Getting the SDK

Make the package and add its directory as a source. Or push it to a NuGet server of your own with `dotnet nuget push`.

```text
dotnet pack /path/to/SEVM/src/tools/Sevm.Sdk -o /path/to/packages
dotnet nuget add source /path/to/packages --name sevm
```

For several projects, write the version once in `global.json`, and only `Sdk="Sevm.Sdk"` in the projects:

```json
{ "msbuild-sdks": { "Sevm.Sdk": "0.1.0" } }
```

A project that needs another SDK can take only the settings from the package:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="Sevm.Program.props" Sdk="Sevm.Sdk" Version="0.1.0" />
</Project>
```

Inside a copy of the repository, as in the samples, a project can use the sources of SEVM without a package. The build then also builds `sevmciltc`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="/path/to/SEVM/src/tools/sevmciltcore/Sevm.Program.props" />
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <UseSevmNetStandard>true</UseSevmNetStandard>
  </PropertyGroup>
</Project>
```

## Which libraries to use

| Library | Content | A module for your own host | A program for `sevm-urt` |
| :--- | :--- | :--- | :--- |
| `SevmCore` | Primitives, `String`, `StringBuilder`, `Math`, `BitConverter`, `TimeSpan`, `Random` with a seed, arrays, collections | Always there | Always there |
| `sevmciltcore` | Attributes, `Memory` | In the package. Without it, reference the project | The same, or through `Sevm.Net.Standard` |
| `Sevm.Net.Standard` | `Console`, `System.IO`, `Environment`, `DateTime`, `Stopwatch`, `Posix`, `DllImport`, the arguments of `Main` | Leave it out, or use it with [SEVM.Bcl](BCL.md) in the host | Set `UseSevmNetStandard` |

Without `Sevm.Net.Standard`, the C# compiler reports every use of `Console` and the others, so a module for your own host cannot depend on the runtime by accident.

## What works

- Classes with inheritance, virtual and abstract methods, static constructors, properties, indexers, operators
- Interfaces, `is`, `as`, casts, pattern matching on types, and `object` for values of every type
- Structs, enums, `ref`, `out` and `in`
- Arrays, arrays of arrays, `foreach`, also over an `IEnumerable` of your own, `switch`, pattern matching on values
- Generic classes, structs, interfaces and methods, with constraints, `in` and `out`. `int?` and tuples
- Delegates, lambdas with closures, and events
- `List<T>`, `Dictionary<K, V>`, `HashSet<T>` and the other [collections](#collections), `yield`, and LINQ
- `string.Format`, `$"…"`, and numbers with formats such as `F2` and `#,##0.0`
- `try`, `catch`, `when`, `finally`, `throw`, `using`, and exception classes of your own
- [Strings](#text) with `Split`, `Trim`, `PadLeft`, `ToUpper`, `StringComparison` and the others, `Rune`, `Encoding`, `Math`, `BitConverter`, and `Parse`, `TryParse` and `ToString` of numbers
- With `Sevm.Net.Standard`: `Console`, `Environment`, files, directories, streams and dates, see the [list](BCL.md#guest-library)
- `async`, `await`, `await foreach`, `Task`, `Thread` and [the others](#threads-and-tasks), with `Sevm.Net.Standard`. `lock` and `Monitor` in hosts with threads
- `Regex`, with `Sevm.Net.Standard`, see [Text](#text)
- [Sockets and `HttpClient`](#network), also with `https`, with `Sevm.Net.Standard`
- Files, processes, threads, atomic operations and sockets through `Sevm.Net.Standard.Posix`

## What does not

| Not available | Instead |
| :--- | :--- |
| Virtual methods and interface methods with type parameters of their own, `T Get<T>()` | Type parameters of the class or interface |
| Casts from one array type to another, `string[]` as `object[]`, `Cat[]` as `IList<Animal>` | Copy the elements, or use `IEnumerable<Animal>` |
| `checked`, multi-dimensional arrays, `stackalloc`, `volatile`, `[ThreadStatic]`, reflection | – |
| TLS for servers, checks for revoked certificates, see [TLS](#tls) | A native library |
| `decimal`, cultures other than the invariant one | `double`, or integers for money |

## Differences from .NET

**The garbage collector is off** unless the project turns it on. Without it, every object, array and string stays in memory until the program ends, or until `Memory.Free(x)`. A short program can ignore this. A program that runs for long must release what it creates in its loops, including the results of `+` on strings. Never free a string literal, and never use an object after freeing it: the program then stops with an error.

**Strings are UTF-8.** `Length`, `s[i]`, `IndexOf` and `Substring` count bytes. For ASCII text this is the same as in .NET. `"é".Length` is 2, and `foreach` over a string gives bytes, not characters. See [Text](#text).

**Exceptions** can be caught, whether they come from your own code, from the library (a failed `Parse`, a missing file) or from the language (an index out of range, a null reference, an integer division by zero, a wrong cast, no memory for an array or object). One that nothing catches prints a message to standard error, and the program exits with code 134. In another host, the call from the host fails. Some messages differ from those of .NET, so check the type, not the text. `StackTrace` has a line for each method, with an offset in its code in place of the source line. For a null reference or a division by zero, it begins at the method that catches it.

**Strings are compared by their bytes.** `string.Compare` and `CompareTo` do not follow the rules of a language: `"B"` comes before `"a"`.

**Every set of type arguments makes the program larger.** `Stack<int>` and `Stack<string>` are two classes, each with the methods that you call.

**Boxes cost memory.** `object o = 5` allocates, as in .NET. A string or an array also gets a small box when it becomes an `object` or an interface. Without the garbage collector, these stay until the program ends, so avoid them in loops that run for long. `Memory.Free` of a variable of type `object` releases only the box.

**Numbers as text** are those of the invariant culture in .NET, to the last digit, with all standard and custom formats. A `CultureInfo` argument changes nothing. Formats with several arguments put numbers into boxes; `$"…"` does not from C# 10 on (`<LangVersion>10</LangVersion>`).

## Collections

| Namespace | Types |
| :--- | :--- |
| `System` | `Array` with `Sort`, `BinarySearch`, `IndexOf`, `Find`, `Resize` and the others |
| `System.Collections.Generic` | `List`, `Dictionary`, `HashSet`, `SortedDictionary`, `SortedList`, `SortedSet`, `Queue`, `Stack`, `LinkedList`, `Comparer`, `EqualityComparer` |
| `System.Collections.ObjectModel` | `Collection`, `ReadOnlyCollection`, `ReadOnlyDictionary`, `KeyedCollection` |
| `System.Collections` | `ArrayList`, `Hashtable`, `Queue`, `Stack`, `BitArray` |

They behave as in .NET, also in the order of a `Dictionary` or `HashSet` and in what `Sort` does with equal elements. These differ:

- A `Hashtable` has the order in which you added the keys.
- `ICollection.CopyTo(Array, int)` throws a `NotSupportedException`, because a `System.Array` does not know its elements. The methods with a typed array work.
- A string as an `IEnumerable<char>` gives its bytes.
- An array that you use through an interface gets a small box, and every access is a call. In code that has to be fast, use the array itself.

`System.Linq` has the methods of .NET Standard 2.0 and works on every `IEnumerable<T>`, also with the query syntax (`from … where … select`). There is no `IQueryable`. A query makes several small objects, and each combination of types is a copy of the code, so a loop is faster and smaller.

Without the garbage collector, a collection that grows leaves its old arrays in memory. Give it a capacity: `new List<int>(1000)`.

## Text

What you find with `IndexOf`, `Split`, `Replace` or a regular expression is right for every text: positions are in bytes, and all methods agree on them. Only code that looks at a single `s[i]`, or that calculates with lengths, sees the difference to .NET. To look at characters, use a `Rune`:

```csharp
foreach (Rune r in "aé→😀".EnumerateRunes())
    Console.WriteLine(r + " " + Rune.IsLetter(r));

int c = Rune.DecodeAt(text, position, out int size); // not in .NET. Also DecodeBefore
```

- `ToUpper`, `ToLower`, `StringComparison.OrdinalIgnoreCase`, `Rune` and `CharUnicodeInfo` know all of Unicode, with the tables of .NET 10.
- The methods of `Char` know only ASCII letters, digits and white space, because a `char` of a string is a byte. `Rune` has the same methods for all characters.
- `Encoding` has UTF-8, UTF-16, ASCII and Latin-1. `GetBytes` and `GetString` convert between these and a string.

`System.Text.RegularExpressions` has the patterns, options and classes of .NET: named groups, lookbehind, balancing groups, `RightToLeft` and time limits too. Results and messages are the same. These differ:

- `Index`, `Length` and offsets in errors are in bytes.
- `.` and sets match whole characters. In .NET, `😀` is two of them.
- Names of blocks such as `\p{IsGreek}` and `RegexOptions.NonBacktracking` are not supported. They throw an exception.
- A pattern is interpreted. `Compiled` has no effect. Create a `Regex` once, not in a loop.
- A time limit needs a host with a clock.

## Threads and tasks

These need `Sevm.Net.Standard`:

| Namespace | Types |
| :--- | :--- |
| `System.Threading.Tasks` | `Task`, `TaskCompletionSource`, `ValueTask`, `Parallel`, `TaskFactory` |
| `System.Threading` | `Thread`, `ThreadPool`, `Timer`, `CancellationTokenSource`, `Interlocked`, `Volatile`, `Monitor`, `ThreadLocal`, `Mutex`, `Semaphore`, `SemaphoreSlim`, `ManualResetEvent`, `AutoResetEvent`, `ManualResetEventSlim`, `CountdownEvent`, `Barrier`, `ReaderWriterLockSlim` |
| `System.Collections.Concurrent` | `ConcurrentDictionary`, `ConcurrentQueue`, `ConcurrentStack`, `ConcurrentBag`, `BlockingCollection` |
| `System` | `Lazy`, `IAsyncDisposable` |

`Main` can be `async` and return `Task` or `Task<int>`. Streams, readers, writers and `File` have methods such as `ReadAsync`. They use a thread of the pool for the time of the call.

What happens depends on the host:

| Host | Tasks |
| :--- | :--- |
| `sevm-urt` | Run on several threads of the system |
| With [emulated threads](../DESIGN.md#emulated-threads) | The same, on one thread of the host |
| Without threads | Wait until the program waits for one of them, in `Wait`, `Result`, or at the end of an `async Main`, and then run one after the other. `Thread.Start` throws a `NotSupportedException`, and a wait that can never end an `InvalidOperationException` |

Differences from .NET:

- There is no `SynchronizationContext`, no `AsyncLocal`, no `TaskScheduler` of your own, and no child tasks (`AttachedToParent`).
- A thread has no `Abort`, `Interrupt` or culture. `Mutex` and events have no names for other processes.
- An exception that nobody looks at in a failed `Task` is lost, without an event.
- A chain of calls can be 4096 methods deep. An `async` method that calls itself before its first wait needs three of them for each call.
- Tasks are objects, and an `async` method that waits also allocates its variables. Turn on the garbage collector in programs that run for long.

## Network

These need `Sevm.Net.Standard`, and a host that allows the network: `sevm-urt`, or [SEVM.Bcl](BCL.md) with its flag for it. In other hosts, a new `Socket` throws a `NotSupportedException`.

| Namespace | Types |
| :--- | :--- |
| `System.Net.Sockets` | `Socket`, `NetworkStream`, `TcpClient`, `TcpListener`, `UdpClient` |
| `System.Net` | `IPAddress`, `IPEndPoint`, `DnsEndPoint`, `Dns`, `Cookie`, `CookieContainer`, `WebUtility` |
| `System.Net.Http` | `HttpClient` with its messages, contents, headers and handlers |
| `System` | `Uri`, `Version`, `Convert`, `DateTimeOffset` |

```csharp
using (var client = new HttpClient())
    Console.WriteLine(await client.GetStringAsync("http://example.com/"));
```

`HttpClient` keeps connections open for more requests, follows redirects, stores cookies, and reads and writes bodies in chunks. A test compares it and the sockets with .NET.

### TLS

`https` works like in .NET. The host brings the encryption and checks the certificates: Windows does it itself, and elsewhere `sevm-urt` and SEVM.Bcl use OpenSSL 3 or 1.1, if it is installed. Only TLS 1.2 and 1.3 are possible.

| Namespace | Types |
| :--- | :--- |
| `System.Net.Security` | `SslStream`, for the client side, `SslClientAuthenticationOptions`, `SslPolicyErrors` |
| `System.Security.Authentication` | `SslProtocols`, `AuthenticationException` |
| `System.Security.Cryptography.X509Certificates` | `X509Certificate2`, `X509CertificateLoader`, `X509Certificate2Collection`, `X509ChainPolicy` |

The server must have a certificate for its name, signed by a root that the system trusts. A program can trust other roots instead, for example that of a company:

```csharp
var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
policy.CustomTrustStore.ImportFromPemFile("company.pem");
var handler = new SocketsHttpHandler();
handler.SslOptions.CertificateChainPolicy = policy;
using (var client = new HttpClient(handler))
```

`SslOptions.RemoteCertificateValidationCallback`, or `ServerCertificateCustomValidationCallback` of `HttpClientHandler`, can decide itself. Its `chain` is always null.

Without TLS in the host, `https` fails with an `HttpRequestException` whose `HttpRequestError` is `SecureConnectionError`. A program can also bring an implementation of its own, which `HttpClient` then uses in place of the host's:

```csharp
Sevm.Net.Standard.Tls.Connect = (stream, serverName, cancellationToken) => MyTls.OpenAsync(stream, serverName, cancellationToken);
```

The function gets the connection, checks the certificate for the name of the server, and returns a `Task<Stream>` with the stream for the data.

Differences from .NET:

- **Nothing checks whether a certificate has been revoked.** `RevocationMode` is always `NoCheck`; .NET checks by default when it gets an `X509ChainPolicy`.
- No TLS for servers, and no certificates for clients.
- A certificate is only its bytes, without properties such as `Subject`.

### Other differences

- Only HTTP/1.1. A request for a newer version uses 1.1, or fails if its `VersionPolicy` forbids that.
- No proxies, no automatic decompression, no `Credentials` (set the header `Authorization`), no `HttpListener`, no web sockets.
- No `LingerState`, and only the socket options that `sevm-urt` has.
- Close sockets and responses, best with `using`. Nothing closes them for you, not even the garbage collector.
- An asynchronous call uses a thread of the pool until it ends. In a host without threads, other tasks run while one waits for the network.
- `new Uri("/a")` is always relative. In .NET on Linux, it is a file. A `mailto:` address has only a path.

## Garbage collector

```xml
<SevmGarbageCollector>true</SevmGarbageCollector>
```

Objects, arrays and strings then go away on their own, as in the samples [trees](../../samples/csharp/trees/Program.cs) and, with threads, [palindromes](../../samples/csharp/palindromes/Program.cs). The program runs in `sevm-urt` and in hosts that turn on the collector of the VM. Elsewhere it ends with `System.NotSupportedException`.

- `Memory.Alloc` is still released only by `Memory.Free`, and an object to which only such a block refers is released. Keep a normal reference as well.
- A `MemPtr` to an object or into it keeps it alive. A `ulong` does not.
- `Memory.Free(x)` still works, and is faster than waiting for the collector. Remove it where something may still use `x`.
- `GC.Collect()`, `GC.GetTotalMemory(…)` and `GC.CollectionCount(0)` exist. There are no finalizers and no weak references.
- Modules that exchange objects all need the collector.
- A method that runs for long can keep an object alive that it has used before. Move such work to a method of its own.
- `Threads.Create` needs an exported function. Give an object to the new thread as `(ulong)Memory.AddressOf(x)`, and take it with a cast there. An object that threads exchange needs a mutex or `Atomic`, as in any program with threads.
- Allocations of several threads wait for each other. A collection stops the program with all its threads. Numbers are in [GarbageCollector.md](GarbageCollector.md#cost). Leave it off for programs that end soon.

What a host of your own has to do is in [EMBEDDING.md](../EMBEDDING.md#with-the-garbage-collector).

## Memory and system calls

`MemPtr` is a pointer inside SEVM. `Memory.Alloc`, `Load…`, `Store` and `Free` work with it, and every access is checked. `Memory.DataOf` gives the address of the content of an array or string, which most system calls want:

```csharp
byte[] buffer = new byte[256];
long n = Io.Read(0, Memory.DataOf(buffer), buffer.Length);
if (n < 0) { /* -n is a number from Errno */ }
```

A thread starts in an exported function that takes a `ulong` and returns a `long`. See [primes](../../samples/csharp/primes/Program.cs).

## Other modules, hosts and native libraries

| Attribute | Effect |
| :--- | :--- |
| `[SevmExport("name")]` | Other modules and the host can call the method or use the static field |
| `[SevmImport("module", "name")]` | Uses a function or variable of another module, found next to the program or with `--lib-path` |
| `[SevmSyscall(ns, fn)]` | Calls a function that the host registered with `SEVM_SetSyscall` |
| `[SevmSyscallExists(ns, fn)]` | A `static extern bool` without parameters: whether the host has this function |
| `[SevmSyscall]`, `[SevmSyscallExists]` | The same, with the two numbers as the first parameters of the method, for numbers that are only known at run time |
| `[DllImport("library")]`, `[SevmDllImport("library")]` | Calls a native function. Needs `Sevm.Net.Standard` and `sevm-urt --allow-ffi` |

Native functions take and return integers, floating-point numbers and pointers. A string or array is passed as the address of its content. Declare a returned pointer as `ulong`. A wrong declaration can crash the process, because native code is not checked.

A host that embeds a module with static constructors makes its first call from one thread only.

## Releasing a module

Use the [build settings](#build-settings), or call `sevmciltc` yourself:

```text
sevmciltc app.dll -o app.sevm --author "Me" --license MIT --strip-locals --sign key.pfx --sign-password <password>
sevmasm inspect --verify app.sevm
```

`sevm-urt` cannot check signatures yet. It refuses signed modules unless it is started with `--allow-unverified-signature`.
