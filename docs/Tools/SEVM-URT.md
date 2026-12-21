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
  --allow-unverified-signature   run signed modules without checking the signature
  --allow-ffi                    let programs load and call native libraries
  --no-native-gc                 leave garbage collection to sevmgc.sevm
  --trace                        print every syscall to stderr
  --version
  --help
```

- `sevm-urt` turns on the [garbage collector inside the VM](SEVMGC.md#native-collector). `sevmgc.sevm` then uses it.
- A library module `name` is the file `name.sevm` in the program's directory, then in each `--lib-path`, then in the directories of the variable `SEVM_PATH`. Names with path separators or `..` are rejected.
- The exit code is the value that the entry function returns, as far as the system can represent it. Load and usage errors give 126. A trap prints its message and the stack trace to standard error and gives 134.
- Syscalls: [URT-SYSCALLS.md](URT-SYSCALLS.md). `std.sevmasm` in `src/tools/sevm-urt/guest` wraps each of them as a function, for example `.io_write`, and adds helpers such as `.print_line`.
