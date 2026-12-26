# SEVM-URT Syscalls

The syscall interface of `sevm-urt`. The library [SEVM.Bcl](BCL.md) offers a part of it in other hosts, with files of the host. Released numbers are never reused.

# Rules

- The result is an `int64`. A negative result is `-errno` with the numbers below, on every host. `ENOSYS` marks a function a platform cannot offer.
- Values that can be negative or use all 64 bits go through an out pointer. Exceptions: atomic operations return raw values, FFI returns `0` on failure.
- Input strings are `(ptr, len)`: UTF-8, length in bytes, no terminator needed. An embedded NUL gives `EINVAL`. On Windows, `/` is accepted as a separator.
- Output strings are `(buf, cap)`. The result is the full length in bytes without a terminator, which is not written. If the result is larger than `cap`, nothing was written: retry with more space.
- `out` pointers that are optional may be null where noted.
- A bad guest pointer, an unknown function or a wrong number of arguments is a program bug and traps.
- Flags and options that are not listed give `EINVAL`.
- Functions that block do not stop other threads.

# Constants

| Group | Values |
| :--- | :--- |
| errno | `EPERM 1, ENOENT 2, ESRCH 3, EINTR 4, EIO 5, E2BIG 7, ENOEXEC 8, EBADF 9, ECHILD 10, EAGAIN 11, ENOMEM 12, EACCES 13, EBUSY 16, EEXIST 17, EXDEV 18, ENODEV 19, ENOTDIR 20, EISDIR 21, EINVAL 22, ENFILE 23, EMFILE 24, ENOTTY 25, EFBIG 27, ENOSPC 28, ESPIPE 29, EROFS 30, EMLINK 31, EPIPE 32, ERANGE 34, EDEADLK 35, ENAMETOOLONG 36, ENOSYS 38, ENOTEMPTY 39, ELOOP 40, EPROTO 71, EOVERFLOW 75, ENOTSOCK 88, EDESTADDRREQ 89, EMSGSIZE 90, EPROTOTYPE 91, ENOPROTOOPT 92, EPROTONOSUPPORT 93, EOPNOTSUPP 95, EAFNOSUPPORT 97, EADDRINUSE 98, EADDRNOTAVAIL 99, ENETDOWN 100, ENETUNREACH 101, ECONNABORTED 103, ECONNRESET 104, ENOBUFS 105, EISCONN 106, ENOTCONN 107, ETIMEDOUT 110, ECONNREFUSED 111, EHOSTUNREACH 113, EALREADY 114, EINPROGRESS 115` |
| open flags | `RDONLY 0, WRONLY 1, RDWR 2, CREAT 0x40, EXCL 0x80, TRUNC 0x200, APPEND 0x400, NONBLOCK 0x800` |
| seek | `SET 0, CUR 1, END 2` |
| mode type bits | `FIFO 0x1000, CHR 0x2000, DIR 0x4000, BLK 0x6000, REG 0x8000, LNK 0xA000, SOCK 0xC000` |
| access | `F 0, X 1, W 2, R 4` |
| poll | `IN 1, OUT 4, ERR 8, HUP 0x10, NVAL 0x20` |
| signals | `HUP 1, INT 2, QUIT 3, KILL 9, USR1 10, USR2 12, PIPE 13, ALRM 14, TERM 15, CHLD 17` |
| clocks | `REALTIME 0, MONOTONIC 1` |
| sockets | families `UNSPEC 0, INET 2, INET6 10`; types `STREAM 1, DGRAM 2`; `SHUT_RD 0, SHUT_WR 1, SHUT_RDWR 2`; `MSG_PEEK 2` |
| socket options (`int32` values) | level `SOCKET 1`: `REUSEADDR 2, ERROR 4, BROADCAST 6, SNDBUF 7, RCVBUF 8, KEEPALIVE 9, RCVTIMEO 20, SNDTIMEO 21` (milliseconds); level `TCP 6`: `NODELAY 1`; level `IPV6 41`: `V6ONLY 26` |
| os | `WINDOWS 1, LINUX 2, MACOS 3, OTHER 255` |
| arch | `X64 1, X86 2, ARM64 3, ARM32 4, OTHER 255` |

# Structures

All little endian.

| Structure | Layout (offset: type name) |
| :--- | :--- |
| `stat`, 64 bytes | `0: u64 dev`, `8: u64 ino`, `16: u32 mode`, `20: u32 nlink`, `24: u32 uid`, `28: u32 gid`, `32: i64 size`, `40: i64 atime_ns`, `48: i64 mtime_ns`, `56: i64 ctime_ns` |
| `pollfd`, 8 bytes | `0: i32 fd`, `4: i16 events`, `6: i16 revents` |
| `sockaddr`, 32 bytes | `0: u16 family`, `2: u16 port` (a number, not network order), `4: u32 flowinfo`, `8: u8[16] address`, `24: u32 scope_id`, `28: u32 reserved` |
| `spawn`, 72 bytes | `0: ptr path`, `8: u32 path_len`, `12: u32 flags` (`1`: search `PATH`, `2`: use `env`), `16: ptr args`, `24: u32 args_len`, `28: u32 reserved`, `32: ptr env`, `40: u32 env_len`, `44: u32 cwd_len`, `48: ptr cwd` (null: inherit), `56: i32 stdin_fd`, `60: i32 stdout_fd`, `64: i32 stderr_fd` (`-1`: inherit), `68: u32 reserved`. `args` and `env` are sequences of NUL-terminated strings; `args` starts with argument 1 |

# 0x0001 core

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `abi_version()` | `1` |
| `0x02` | `panic(ptr, len)` | Traps with this message, of which the first 319 bytes are kept. Does not return |
| `0x03` | `exit(code)` | Ends the process, whatever other threads do |
| `0x04` | `args_count()` | Without the program name |
| `0x05` | `arg_get(i, buf, cap)` | `EINVAL` if `i` is out of range |

# 0x0002 io

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `read(fd, buf, len)` | `0` at end of file |
| `0x02` | `write(fd, buf, len)` | May write less than `len` |
| `0x03` | `pread(fd, buf, len, offset)` | Does not move the position |
| `0x04` | `pwrite(fd, buf, len, offset)` | Does not move the position |
| `0x05` | `lseek(fd, offset, whence)` | |
| `0x06` | `close(fd)` | An operation that another thread is doing on it still finishes |
| `0x07` | `dup(fd)` | Both share the position and modes |
| `0x08` | `dup2(old, new)` | |
| `0x09` | `fsync(fd)` | |
| `0x0A` | `ftruncate(fd, len)` | |
| `0x0B` | `isatty(fd)` | `1` or `0` |
| `0x0C` | `pipe(out_fds)` | Two `int32`: read end, write end |
| `0x0D` | `poll(fds, count, timeout_ms)` | Negative timeout waits forever. Entries with a negative `fd` are skipped. Files are always ready. On Windows, pipes always report `OUT` |
| `0x0E` | `set_nonblock(fd, on)` | Sockets and pipes |

# 0x0003 fs

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `open(path, len, flags, mode)` | New descriptors are not inherited by child processes. A directory gives `EISDIR`; `TRUNC` without write access gives `EINVAL` |
| `0x02` | `stat(path, len, out)` | |
| `0x03` | `lstat(path, len, out)` | |
| `0x04` | `fstat(fd, out)` | `EOPNOTSUPP` for directories on Windows |
| `0x05` | `mkdir(path, len, mode)` | `mode` is ignored on Windows |
| `0x06` | `rmdir(path, len)` | |
| `0x07` | `unlink(path, len)` | `EISDIR` for a directory |
| `0x08` | `rename(a, a_len, b, b_len)` | Replaces an existing file |
| `0x09` | `link(a, a_len, b, b_len)` | |
| `0x0A` | `symlink(target, target_len, path, len)` | `EPERM` on Windows without the privilege |
| `0x0B` | `readlink(path, len, buf, cap)` | |
| `0x0C` | `chmod(path, len, mode)` | Windows: only the owner write bit |
| `0x0D` | `access(path, len, mode)` | |
| `0x0E` | `opendir(path, len)` | Returns a descriptor |
| `0x0F` | `readdir(dir, buf, cap)` | Length of the next name, `0` at the end. `.` and `..` are omitted. If the name does not fit, the same entry is returned again |
| `0x10` | `closedir(dir)` | Same as `close` |
| `0x11` | `utimens(path, len, times)` | Two `int64`: access and modification time in ns |
| `0x12` | `realpath(path, len, buf, cap)` | The path must exist |
| `0x13` | `chown(path, len, uid, gid)` | `ENOSYS` on Windows |
| `0x14` | `umask(mode)` | Returns the old mask. `ENOSYS` on Windows |

# 0x0004 process

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `getpid()` | |
| `0x02` | `getppid()` | |
| `0x03` | `getenv(name, len, buf, cap)` | `ENOENT` if not set |
| `0x04` | `setenv(name, name_len, value, value_len)` | |
| `0x05` | `unsetenv(name, len)` | |
| `0x06` | `env_count()` | |
| `0x07` | `env_get(i, buf, cap)` | `NAME=value`, `EINVAL` if out of range |
| `0x08` | `getcwd(buf, cap)` | |
| `0x09` | `chdir(path, len)` | |
| `0x0A` | `spawn(desc)` | Returns the process id. See below |
| `0x0B` | `waitpid(pid, out_status, options)` | Only processes started with `spawn`. Returns `pid`, or `0` with option `1` (do not wait) if still running. `int32` status: exit code, or `256 + signal`. Each process is reported once, then `ECHILD`; also `ECHILD` while another thread waits for it |
| `0x0C` | `kill(pid, sig)` | Signal `0` tests for existence. Windows: `TERM` and `KILL` end the process, others give `EINVAL`. The own process can get `INT` and `TERM` through `sig_open` |
| `0x0D` | `sig_open(mask)` | Bit `n` selects signal `n`. The descriptor yields `int32` signal numbers, at least 4 bytes per `read`. `KILL` gives `EINVAL`. While any descriptor for a signal is open, it has no other effect. Windows: `INT` and `TERM` only |
| `0x0E` | `getuid()` | `ENOSYS` on Windows |
| `0x0F` | `getgid()` | `ENOSYS` on Windows |

There is no `fork` or `exec`. `spawn` starts a program:

- A relative `path` is resolved before `cwd` applies. With flag `1`, a name without a separator is searched in `PATH`. Windows also tries the name with `.exe`.
- `-1` for a standard stream means the guest's descriptor 0, 1 or 2. If that is closed, the child gets the null device. Directories and signal descriptors give `EINVAL`.
- Arguments arrive unchanged. On Windows this holds for programs that split their command line by the usual rules. Batch files follow other rules and give `ENOEXEC`.
- `args` or `env` without a NUL at the end give `EINVAL`.

# 0x0005 time

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `clock_gettime(clock, out_ns)` | `int64` |
| `0x02` | `clock_getres(clock, out_ns)` | `int64` |
| `0x03` | `nanosleep(ns)` | |
| `0x04` | `utc_offset(unix_seconds, out_seconds)` | `int32`, local time minus UTC |

# 0x0006 thread

Objects are identified by handles greater than 0. Using a destroyed or foreign handle gives `EINVAL`. Destroying an object in use gives `EBUSY`. Negative times give `EINVAL`.

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `create(fn, arg, stack_size)` | Runs `fn(arg)`. Size `0` is the default. Returns the thread id |
| `0x02` | `join(tid, out_value)` | `out_value` may be null |
| `0x03` | `detach(tid)` | |
| `0x04` | `self()` | Main thread: `1` |
| `0x05` | `yield()` | |
| `0x06` | `exit(value)` | Ends the calling thread. On the main thread it ends the process |
| `0x10` | `mutex_create(flags)` | Flag `1`: recursive |
| `0x11` | `mutex_lock(m)` | `EDEADLK` if already owned and not recursive |
| `0x12` | `mutex_trylock(m)` | `EBUSY` |
| `0x13` | `mutex_timedlock(m, ns)` | `ETIMEDOUT` |
| `0x14` | `mutex_unlock(m)` | `EPERM` if not the owner |
| `0x15` | `mutex_destroy(m)` | |
| `0x20` | `cond_create()` | |
| `0x21` | `cond_wait(c, m)` | May wake up spuriously |
| `0x22` | `cond_timedwait(c, m, ns)` | `ETIMEDOUT`. `m` is locked again in any case. May wake up spuriously |
| `0x23` | `cond_signal(c)` | |
| `0x24` | `cond_broadcast(c)` | |
| `0x25` | `cond_destroy(c)` | |
| `0x30` | `rwlock_create()` | |
| `0x31` | `rwlock_rdlock(l)` | `EDEADLK` if this thread is the writer |
| `0x32` | `rwlock_wrlock(l)` | |
| `0x33` | `rwlock_unlock(l)` | |
| `0x34` | `rwlock_destroy(l)` | |
| `0x40` | `sem_create(initial)` | |
| `0x41` | `sem_wait(s)` | |
| `0x42` | `sem_timedwait(s, ns)` | `0` nanoseconds: try |
| `0x43` | `sem_post(s)` | `EOVERFLOW` above 2147483647 |
| `0x44` | `sem_destroy(s)` | |
| `0x50` | `tls_create()` | |
| `0x51` | `tls_get(key, out)` | `uint64`, initially 0 in each thread |
| `0x52` | `tls_set(key, value)` | |
| `0x53` | `tls_delete(key)` | |

The process ends when the entry function returns, on `core.exit`, and on a trap in any thread. It does not wait for other threads.

A VM can offer this namespace, `atomic` and `time.nanosleep` without threads of the system, see [emulated threads](../DESIGN.md#emulated-threads). With them, a thread also ends the program if every thread waits for another one, and `create` gives `EAGAIN` above 256 threads. Without a clock, everything that waits for a time gives `ENOSYS`.

# 0x0007 atomic

All take `(ptr, dtype, …)`, with `int32`, `uint32`, `int64`, `uint64` or `memptr`, naturally aligned, and are sequentially consistent. Anything else traps. All except `store` and `fence` return the old value.

| `fn_id` | Function |
| :--- | :--- |
| `0x01` | `load(ptr, dtype)` |
| `0x02` | `store(ptr, dtype, value)` |
| `0x03` | `exchange(ptr, dtype, value)` |
| `0x04` | `compare_exchange(ptr, dtype, expected, desired)` |
| `0x05` | `fetch_add(ptr, dtype, value)` |
| `0x06` | `fetch_and(ptr, dtype, value)` |
| `0x07` | `fetch_or(ptr, dtype, value)` |
| `0x08` | `fetch_xor(ptr, dtype, value)` |
| `0x09` | `fence()` |

# 0x0008 net

`read`, `write`, `close`, `dup` and `poll` work on sockets as well. `SIGPIPE` never happens; writing to a closed connection gives `EPIPE`.

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `socket(family, type, protocol)` | `V6ONLY` is off at first. Not inherited by child processes |
| `0x02` | `bind(fd, addr)` | |
| `0x03` | `listen(fd, backlog)` | |
| `0x04` | `accept(fd, out_addr)` | `out_addr` may be null. The new socket is in blocking mode |
| `0x05` | `connect(fd, addr)` | Non-blocking: `EINPROGRESS`, then `poll` for `OUT` and read option `ERROR` |
| `0x06` | `send(fd, buf, len, flags)` | |
| `0x07` | `recv(fd, buf, len, flags)` | `EAGAIN` after `RCVTIMEO` |
| `0x08` | `sendto(fd, buf, len, flags, addr)` | `addr` may be null on a connected socket |
| `0x09` | `recvfrom(fd, buf, len, flags, out_addr)` | `out_addr` may be null. The rest of a longer datagram is lost |
| `0x0A` | `shutdown(fd, how)` | |
| `0x0B` | `getsockname(fd, out_addr)` | |
| `0x0C` | `getpeername(fd, out_addr)` | |
| `0x0D` | `setsockopt(fd, level, option, value)` | `REUSEADDR` has no effect on Windows stream sockets, where its meaning would differ and is not needed |
| `0x0E` | `getsockopt(fd, level, option, out)` | `int32` |
| `0x0F` | `resolve(host, host_len, port, family, type, out, count)` | Writes up to `count` `sockaddr`s, returns how many exist. Unknown host: `ENOENT` |
| `0x10` | `gethostname(buf, cap)` | |

# 0x0009 info

| `fn_id` | Function |
| :--- | :--- |
| `0x01` | `os()` |
| `0x02` | `arch()` |
| `0x03` | `cpu_count()` |
| `0x04` | `page_size()` |
| `0x05` | `total_memory()` |
| `0x06` | `os_version(buf, cap)` |
| `0x07` | `urt_version(buf, cap)` |
| `0x08` | `slot_count()`: memory slots in use |
| `0x09` | `stack_size()`: bytes of this thread's slot 1 |
| `0x0A` | `threads()`: 0 without threads, 1 with threads of the system, 2 with emulated ones, which a blocking call holds up |

# 0x000A tls

The client side of TLS 1.2 and 1.3, with Schannel on Windows and with OpenSSL elsewhere. `sevm-urt` loads OpenSSL 3 or 1.1 when a program first calls `open`. Without it, or on Windows before version 1809 of Windows 10, `open` gives `ENOSYS`. Hosts with [SEVM.Bcl](BCL.md) offer these calls together with `net`.

A session works on buffers. The program moves the encrypted bytes itself, over a socket or anything else, so these calls do not wait:

1. After every call of `handshake`, `read`, `write` and `finish`, send what `get` returns until it returns 0. Do this also after an error, because the server should learn of it.
2. When `handshake` or `read` gives `EAGAIN`, receive bytes, pass them to `put`, and repeat the call. Call `put` with the length 0 when the connection has ended.
3. After the handshake, **call `verify` before sending or trusting anything**. A session with a wrong certificate works as well as any other.

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `open(host, host_len, versions)` | A handle. `host` is the name or address that the certificate must be for. An empty one, or a dot in front, gives `EINVAL`. Versions: `1` for TLS 1.2, `2` for 1.3, `0` for both |
| `0x02` | `close(tls)` | `EBUSY` while another thread uses it |
| `0x03` | `trust(tls, der, len)` | Before the handshake: trust this root certificate. From the first call on, those of the system are not trusted. `EINVAL`: not a certificate |
| `0x04` | `put(tls, buf, len)` | Encrypted bytes from the server. Returns how many were taken. `EAGAIN` if 256 KiB wait to be read, `EPIPE` after the end |
| `0x05` | `get(tls, buf, cap)` | Encrypted bytes for the server. `0`: none |
| `0x06` | `handshake(tls)` | `1` when it is finished |
| `0x07` | `read(tls, buf, cap)` | `0` if the server has ended the session. `ECONNRESET` if the connection ended without that, and `EPROTO` if it ended in the middle of a record |
| `0x08` | `write(tls, buf, len)` | Can take less than `len`. `EAGAIN` if 256 KiB wait for `get` |
| `0x09` | `finish(tls)` | Says that no more data follows. Reading still works |
| `0x0A` | `verify(tls)` | `0`: good. Otherwise a sum of `1` for no certificate, `2` for another name, and `4` for one that is not trusted, expired or not for servers. Can wait while the system downloads missing certificates. Does not check for revocation |
| `0x0B` | `version(tls)` | `1` or `2`, as in `open` |
| `0x0C` | `certificate(tls, buf, cap)` | That of the server, as DER |
| `0x0D` | `error(tls, buf, cap)` | Text about the last failure, for people |

The server cannot renegotiate a session of TLS 1.2, because it could show another certificate then. A failure of the protocol gives `EPROTO`, and a call before the end of the handshake `ENOTCONN`.

# 0x0010 FFI

Traps unless `sevm-urt` is started with `--allow-ffi`, or if it was built without libffi. The rules for types, pointers, closures and errors are in [DESIGN.md](../DESIGN.md#sevm-urt). `std.sevmasm` has no function for `ffi_invoke`, because its number of arguments varies.

| `fn_id` | Function | Notes |
| :--- | :--- | :--- |
| `0x01` | `ffi_load_lib(path)` | NUL-terminated. `0` on failure. The system searches for a name without a directory; `name` also finds `name.dll`, `libname.so` or `libname.dylib`, so programs need not know the platform |
| `0x02` | `ffi_bind_fn(lib, name, ret_dtype, param_dtypes)` | `0` on failure |
| `0x03` | `ffi_invoke(call_id, …)` | Arguments 0 to 13 in `r1`-`r14`, the rest in an overflow buffer in `r15` |
| `0x04` | `ffi_create_closure(fn, ret_dtype, param_dtypes)` | Native address, `0` on failure |
| `0x05` | `ffi_free_lib(lib)` | |
| `0x06` | `ffi_map(address, len)` | `MemPtr`, `0` on failure |
| `0x07` | `ffi_unmap(ptr)` | |
| `0x08` | `ffi_free_closure(address)` | |
