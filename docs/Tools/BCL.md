# SEVM.Bcl

The .NET class library for guest programs, in two parts that belong together:

| Part | Where | Content |
| :--- | :--- | :--- |
| **Guest library** `Sevm.Net.Standard` | In the `.sevm` file of the program | `System.IO`, `System.Console`, `System.Environment` and so on, in C#. `SevmCore` has the types that need nothing from the host |
| **Native library** `sevmbcl` | In the host | The syscalls that the guest library needs. `sevm-urt` contains it, and any other program can load it: from C with [sevm_bcl.h](../../src/tools/sevm-urt/include/sevm_bcl.h), from C++ with `sevm_bcl.hpp`, and from .NET with the package `Sevm.Bcl` |

The native library offers the syscalls of [URT-SYSCALLS.md](URT-SYSCALLS.md) under the same numbers. So one `.sevm` file runs in `sevm-urt`, in a C program and in a C# program. This includes programs that use `Sevm.Net.Standard.Posix`, assembly programs with `std.sevmasm`, and JavaScript programs for `sevm-urt`, as long as they need only the syscalls in the table [below](#syscalls).

**All files come from the host.** A program that is embedded sees no file, no variable and no stream of the host process unless the host gives it to the program.

# Use

```c
SEVMBcl_FileSystem *files, *temporary;
SEVMBcl_NewDirectoryFileSystem("/home/me/.app/vm/instance", 0, &files);
SEVMBcl_NewMemoryFileSystem(16 << 20, &temporary);

SEVMBcl_Mount mounts[] = { { "/", files }, { "/tmp", temporary } };
SEVMBcl_Config config = { sizeof config };
config.flags = SEVMBCL_INHERIT_STDIO;
config.mounts = mounts;
config.mount_count = 2;

SEVMBcl* bcl;
SEVMBcl_Attach(vm, &config, &bcl); /* before any CPU runs */
/* load modules, run the program */
SEVM_DestroyVM(vm);
SEVMBcl_Free(bcl);
SEVMBcl_FreeFileSystem(files);
SEVMBcl_FreeFileSystem(temporary);
```

The guest opens `/test`, and the file is `/home/me/.app/vm/instance/test`.

`SEVMBcl_Config` also has the arguments of the program, its environment variables, its first directory, and files for the descriptors 0 to 2. The variables belong to the program: changes do not reach the process, and it does not see those of the process. The same holds for the current directory.

# File systems

A file system is a table of functions, `SEVMBcl_FileSystem`. Opening a file gives another table, `SEVMBcl_FileOps`, for reading, writing and so on. The host can implement both. That allows, for example:

- **Other paths:** a table that changes the path and calls another file system.
- **Changed content**, such as compression or encryption: a table whose files read and write through another file.
- **No files at all:** content from memory, an archive, a database or a network.

Rules for the functions:

- They return a value ≥ 0, or an error as a negative number, such as `-SEVMBCL_ENOENT`. `SEVMBCL_FATAL` stops the program with a trap; it is for bugs of the host.
- Paths are UTF-8, absolute and clean: the library has added the current directory and resolved `.`, `..` and double separators. `..` ends at the root. `/` is the root of this file system, wherever it is mounted.
- Functions may be `NULL`. Then the guest gets `ENOSYS`, or a result that the header describes: files without `pread` and `pwrite` use `seek`, `read` and `write`, and `access` is decided with `stat`.
- The library checks the results. A `read` that claims more bytes than there was space gives `EIO`.
- Functions run on the thread of the CPU that made the syscall. While they run, other CPUs of the VM go on. They must not use this CPU. If a VM has several CPUs, or several VMs share a file system, functions run at the same time.

**Mounts.** Each file system has a path, and the longest match wins. A directory lists the mounts in it. A file cannot be renamed from one file system to another (`EXDEV`), and a mount cannot be removed or renamed (`EBUSY`). Without a mount for `/`, paths outside of the mounts do not exist.

## In C++

`sevm_bcl.hpp` has classes on top of `sevm.hpp`. The host derives from `FileSystem` and `File`. Decorators call the functions of another `FileSystem`, such as the built-in ones:

```cpp
#include "sevm_bcl.hpp"

/* Names in lower case, whatever the program writes. */
class LowerCase : public sevm::bcl::FileSystem {
public:
    explicit LowerCase(std::shared_ptr<FileSystem> inner) : inner_(std::move(inner)) {}
    std::int64_t open(const std::string& path, std::uint32_t flags, std::uint32_t mode, std::unique_ptr<sevm::bcl::File>& out) override
    {
        return inner_->open(lower(path), flags, mode, out);
    }
    /* stat, list and so on in the same way; those that are left out give ENOSYS */
};

sevm::bcl::Options options;
options.mounts = {{"/", std::make_shared<LowerCase>(sevm::bcl::directory("instance").value())}};
options.inherit_stdio = true;
sevm::bcl::attach(vm, std::move(options)).value();
```

The VM keeps the file systems until it is destroyed. `std::bad_alloc` gives the guest `ENOMEM`. Any other exception ends the program, and `sevm::bcl::last_exception()` has its text.

## In C#

The package `Sevm.Bcl` adds `Attach` to `SevmVm`. The host derives from `SevmFileSystem`, and its files are ordinary .NET streams:

```csharp
class LowerCase(SevmFileSystem inner) : SevmFileSystem
{
    public override Stream Open(string path, SevmOpenFlags flags, int permissions) =>
        inner.Open(path.ToLowerInvariant(), flags, permissions);
    // GetInfo, List and so on in the same way; those that are left out give ENOSYS
}

var options = new SevmBclOptions { InheritStdio = true };
options.Mounts["/"] = new LowerCase(new SevmDirectoryFileSystem("instance"));
options.Mounts["/tmp"] = new SevmMemoryFileSystem(limit: 16 << 20);
vm.Attach(options);
```

- The library closes a stream when the guest closes the file. It does not close `In`, `Out` and `Error` of the options.
- `SevmOpenFlags.Append` needs no work: the library moves the stream to its end before every write.
- `File.Exists`, `Directory` and `File.Move` of the guest need `GetInfo`. Implement at least `Open` and `GetInfo`.
- Exceptions become errors of the guest: `FileNotFoundException`, `DirectoryNotFoundException`, `UnauthorizedAccessException`, `PathTooLongException`, `NotSupportedException`, `OutOfMemoryException`, `InvalidDataException`, `IOException`, and `SevmFileException` with a number of your choice. All others end the program, and are the inner exception of the `SevmException`.
- The VM keeps the file systems. The two built-in ones can be disposed at any time, and are released when nothing uses them.

[samples/files](../../samples/files) is a complete host, with a file system that compresses files with gzip.

## Built-in file systems

**`SEVMBcl_NewDirectoryFileSystem`**: the files below a directory of the host. The guest cannot leave it:

- Symbolic links are followed by the library and not by the system. Their targets are paths of the guest: a link to `/etc` leads to `etc` in the directory, and `..` ends at the directory. The guest cannot create symbolic links.
- Only regular files and directories can be opened, no devices, pipes or sockets.
- On Windows, names with one of `\ : * ? " < > |`, names that end with a dot or space, and device names such as `NUL` or `COM1` give `EINVAL`.
- `SEVMBCL_READ_ONLY` refuses all changes with `EROFS`.
- Programs of the host are trusted. If one replaces directories by links while the guest runs, or creates hard links to other files, this protection does not hold. Neither does it limit how much the guest writes.

**`SEVMBcl_NewMemoryFileSystem`**: files that exist only in memory, with a limit in bytes for contents, names and the bookkeeping of each file. Files stay when the program ends, so another VM can use the same file system. It has no links.

`SEVMBcl_ReadFile` and `SEVMBcl_WriteFile` let the host prepare files and look at results, with every file system.

# Syscalls

| Namespace | In an embedded VM |
| :--- | :--- |
| `core`, `time`, `info`, `atomic` | All. `core.exit` halts the CPU, and the host reads its exit code |
| `io` | All. `pipe` needs `SEVMBCL_PROCESS`. `poll` reports files of the host as ready |
| `fs` | All, answered by the file systems. `chown` gives `ENOSYS`, `realpath` the clean path |
| `process` | `getpid`, the variables and the current directory. The rest needs `SEVMBCL_PROCESS` |
| `net`, `tls` | With `SEVMBCL_NET`. TLS comes from Windows or from an installed OpenSSL, see [URT syscalls](URT-SYSCALLS.md#0x000a-tls) |
| `thread` | With `SEVMBCL_EMULATED_THREADS`, as [emulated threads](../DESIGN.md#emulated-threads). `core.exit` then ends all of them. A thread that waits for `io` or `net` holds up the others |
| `ffi` | Not offered, only by `sevm-urt` |

Syscalls that are not offered do not exist: they trap, and `[SevmSyscallExists]` gives `false`.

`SEVMBCL_NET` and `SEVMBCL_PROCESS` give the guest the rights of the host process. A program that the guest starts sees the real files of the system. On POSIX systems, `SEVMBcl_Attach` with any flag except `SEVMBCL_EMULATED_THREADS` makes the process ignore `SIGPIPE`, unless it already handles it, because otherwise a guest could end the process by writing to a closed pipe.

# Guest library

A program sets `UseSevmNetStandard` in its project, see the [guide](CSHARP-GUIDE.md).

| Library | Types |
| :--- | :--- |
| `SevmCore`, for every host | `String`, `StringBuilder`, `TimeSpan`, `Random` with a seed, `Math`, `BitConverter`, the primitive types and the [collections](CSHARP-GUIDE.md#collections) |
| `Sevm.Net.Standard`, for hosts with `sevmbcl` | `Console` with `In`, `Out`, `Error` and `SetOut`; `Environment` |
| | `System.IO`: `File`, `Directory`, `Path`, `Stream`, `FileStream`, `MemoryStream`, `TextReader`, `StreamReader`, `StringReader`, `TextWriter`, `StreamWriter`, `StringWriter` |
| | `DateTime` with `ToString(format)`, `System.Diagnostics.Stopwatch` |
| | [Threads and tasks](CSHARP-GUIDE.md#threads-and-tasks), also in hosts without threads |
| | [Sockets, `HttpClient` and `SslStream`](CSHARP-GUIDE.md#network), in hosts that allow the network |

A test runs the same source on .NET and in SEVM and compares the output. These differences are intended:

- Exceptions have the types of .NET, but some have another message. An error without a type of its own is an `IOException` with its number in the message. `Sevm.Net.Standard.Posix.Fs` returns error numbers instead.
- A `StreamWriter` that is not closed loses what is in its buffer, so use it with `using`. Nothing closes a file that the program forgot, not even the garbage collector.
- Text is UTF-8. `Length`, `Read` and `Peek` count bytes.
- `Environment.NewLine` and `TextWriter.NewLine` are `"\n"`. `Path` uses `/`; with the files of Windows, in `sevm-urt` without `--root`, it also accepts `\` and drives.
- `Directory.CreateDirectory` returns nothing. Dates use the invariant culture.
- TLS only for clients, and without checks for revoked certificates, see [TLS](CSHARP-GUIDE.md#tls).

# sevm-urt

```text
sevm-urt --root <dir> --mount /data=<dir> --memory /tmp program.sevm
```

With one of these options, the program sees only these places, and `process.spawn` and `process.kill` give `EPERM`. `--allow-ffi` cannot be combined with them. The program can still use the network.
