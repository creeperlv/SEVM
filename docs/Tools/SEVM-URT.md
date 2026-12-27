# SEVM-URT

The Universal PC Runtime is an example runtime for SEVM that provide most of POSIX function and features.

This Runtime aims on being cross-platform compatible:

# Tier-1 Platforms

- Windows x86, x64, arm64
- Linux x86, x64, arm32, arm64
- macOS x64, arm64

# Tier-2 Platforms

Only implement after Tier-1 is done

- Android x64, arm32, arm64

# Tier-3 Platforms

Hard to verify as require devices and macOS devices to build and verify.

- iOS, iPadOS, etc.

# Features

- POSIX features, include but not limit to:
    - IO
    - Threading
    - Runtime Information
    - Networking
- Limited Core .Net Standard 2.1 features:
    - Collections
    - Regex
    - `System`
    - `System.Collection`
    - `System.Collections.Generic`
    - `System.Threading.Tasks`
    - `System.Net.Http`
    - `System.Diagnostics`
    - `System.IO`
    - `System.Buffers`
    - `System.Text`
- GUI features
    - Uses `OpenRTS.Net.UI` which supports XAML as GUI framework which is cross-platform.

# Usage

```text
sevm-urt [options] <program.sevm> [arguments...]
  --lib-path <dir>               also look for modules here; can be repeated
  --stack-size <bytes>           slot 1 of each thread, default 65536
  --max-depth <n>                nested calls, default 4096
  --gc-work <n>                  collect garbage in steps with this much work, such as 1000
  --root <dir>                   the program sees this directory as /, and no other files
  --mount <path>=<dir>           also this directory, as <path>; can be repeated
  --memory <path>                files at <path> are only in memory; can be repeated
  --allow-unverified-signature   run signed modules without checking the signature
  --allow-ffi                    let programs load and call native libraries
  --emulate-threads              run all threads in turns on one thread of the system
  --trace                        print every syscall to stderr
  --version
  --help
```

- `sevm-urt` turns on the [garbage collector](GarbageCollector.md) of the VM. Programs that do not use it are not affected.
- A library module `name` is the file `name.sevm` in the program's directory, then in each `--lib-path`, then in the directories of the variable `SEVM_PATH`. Names with path separators or `..` are rejected.
- `--emulate-threads` uses the [emulated threads](../DESIGN.md#emulated-threads) of the VM. The order of the threads is then the same in every run, which helps to find errors, and a deadlock ends the program with a message. A thread that waits for a file, a socket or a process holds up all others. Not together with `--allow-ffi`.
- `--root`, `--mount` and `--memory` restrict the files of the program, see [BCL.md](BCL.md#sevm-urt).
- The exit code is the value that the entry function returns, as far as the system can represent it. Load and usage errors give 126. A trap prints its message and the stack trace to standard error and gives 134.
- Syscalls: [URT-SYSCALLS.md](URT-SYSCALLS.md). `std.sevmasm` in `src/tools/sevm-urt/guest` wraps each of them as a function, for example `.io_write`, and adds helpers such as `.print_line`.
