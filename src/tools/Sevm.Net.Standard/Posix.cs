// The syscalls of sevm-urt as docs/Tools/URT-SYSCALLS.md describes them: the result
// is negative, -errno, after a failure. Overloads with strings only pass pointer and length.
using sevmciltcore;

namespace Sevm.Net.Standard.Posix
{
    public static class Core
    {
        [SevmSyscall(0x0001, 0x01)] public static extern long AbiVersion();
        [SevmSyscall(0x0001, 0x02)] public static extern long Panic(MemPtr ptr, long len);
        [SevmSyscall(0x0001, 0x03)] public static extern long Exit(long code);
        [SevmSyscall(0x0001, 0x04)] public static extern long ArgsCount();
        [SevmSyscall(0x0001, 0x05)] public static extern long ArgGet(long i, MemPtr buf, long cap);
    }

    public static class Io
    {
        [SevmSyscall(0x0002, 0x01)] public static extern long Read(int fd, MemPtr buf, long len);
        [SevmSyscall(0x0002, 0x02)] public static extern long Write(int fd, MemPtr buf, long len);
        [SevmSyscall(0x0002, 0x03)] public static extern long Pread(int fd, MemPtr buf, long len, long offset);
        [SevmSyscall(0x0002, 0x04)] public static extern long Pwrite(int fd, MemPtr buf, long len, long offset);
        [SevmSyscall(0x0002, 0x05)] public static extern long Lseek(int fd, long offset, int whence);
        [SevmSyscall(0x0002, 0x06)] public static extern long Close(int fd);
        [SevmSyscall(0x0002, 0x07)] public static extern long Dup(int fd);
        [SevmSyscall(0x0002, 0x08)] public static extern long Dup2(int oldFd, int newFd);
        [SevmSyscall(0x0002, 0x09)] public static extern long Fsync(int fd);
        [SevmSyscall(0x0002, 0x0A)] public static extern long Ftruncate(int fd, long len);
        [SevmSyscall(0x0002, 0x0B)] public static extern long Isatty(int fd);
        [SevmSyscall(0x0002, 0x0C)] public static extern long Pipe(MemPtr outFds);
        [SevmSyscall(0x0002, 0x0D)] public static extern long Poll(MemPtr fds, int count, int timeoutMs);
        [SevmSyscall(0x0002, 0x0E)] public static extern long SetNonblock(int fd, int on);
    }

    public static class Fs
    {
        [SevmSyscall(0x0003, 0x01)] public static extern long Open(MemPtr path, int len, int flags, int mode);
        public static long Open(string path, int flags, int mode) => Open(Memory.DataOf(path), path.Length, flags, mode);
        [SevmSyscall(0x0003, 0x02)] public static extern long Stat(MemPtr path, int len, MemPtr result);
        public static long Stat(string path, MemPtr result) => Stat(Memory.DataOf(path), path.Length, result);
        [SevmSyscall(0x0003, 0x03)] public static extern long Lstat(MemPtr path, int len, MemPtr result);
        public static long Lstat(string path, MemPtr result) => Lstat(Memory.DataOf(path), path.Length, result);
        [SevmSyscall(0x0003, 0x04)] public static extern long Fstat(int fd, MemPtr result);
        [SevmSyscall(0x0003, 0x05)] public static extern long Mkdir(MemPtr path, int len, int mode);
        public static long Mkdir(string path, int mode) => Mkdir(Memory.DataOf(path), path.Length, mode);
        [SevmSyscall(0x0003, 0x06)] public static extern long Rmdir(MemPtr path, int len);
        public static long Rmdir(string path) => Rmdir(Memory.DataOf(path), path.Length);
        [SevmSyscall(0x0003, 0x07)] public static extern long Unlink(MemPtr path, int len);
        public static long Unlink(string path) => Unlink(Memory.DataOf(path), path.Length);
        [SevmSyscall(0x0003, 0x08)] public static extern long Rename(MemPtr a, int aLen, MemPtr b, int bLen);
        public static long Rename(string a, string b) => Rename(Memory.DataOf(a), a.Length, Memory.DataOf(b), b.Length);
        [SevmSyscall(0x0003, 0x09)] public static extern long Link(MemPtr a, int aLen, MemPtr b, int bLen);
        public static long Link(string a, string b) => Link(Memory.DataOf(a), a.Length, Memory.DataOf(b), b.Length);
        [SevmSyscall(0x0003, 0x0A)] public static extern long Symlink(MemPtr target, int targetLen, MemPtr path, int len);
        public static long Symlink(string target, string path) => Symlink(Memory.DataOf(target), target.Length, Memory.DataOf(path), path.Length);
        [SevmSyscall(0x0003, 0x0B)] public static extern long Readlink(MemPtr path, int len, MemPtr buf, long cap);
        public static long Readlink(string path, MemPtr buf, long cap) => Readlink(Memory.DataOf(path), path.Length, buf, cap);
        [SevmSyscall(0x0003, 0x0C)] public static extern long Chmod(MemPtr path, int len, int mode);
        public static long Chmod(string path, int mode) => Chmod(Memory.DataOf(path), path.Length, mode);
        [SevmSyscall(0x0003, 0x0D)] public static extern long Access(MemPtr path, int len, int mode);
        public static long Access(string path, int mode) => Access(Memory.DataOf(path), path.Length, mode);
        [SevmSyscall(0x0003, 0x0E)] public static extern long Opendir(MemPtr path, int len);
        public static long Opendir(string path) => Opendir(Memory.DataOf(path), path.Length);
        [SevmSyscall(0x0003, 0x0F)] public static extern long Readdir(int dir, MemPtr buf, long cap);
        [SevmSyscall(0x0003, 0x10)] public static extern long Closedir(int dir);
        [SevmSyscall(0x0003, 0x11)] public static extern long Utimens(MemPtr path, int len, MemPtr times);
        public static long Utimens(string path, MemPtr times) => Utimens(Memory.DataOf(path), path.Length, times);
        [SevmSyscall(0x0003, 0x12)] public static extern long Realpath(MemPtr path, int len, MemPtr buf, long cap);
        public static long Realpath(string path, MemPtr buf, long cap) => Realpath(Memory.DataOf(path), path.Length, buf, cap);
        [SevmSyscall(0x0003, 0x13)] public static extern long Chown(MemPtr path, int len, int uid, int gid);
        public static long Chown(string path, int uid, int gid) => Chown(Memory.DataOf(path), path.Length, uid, gid);
        [SevmSyscall(0x0003, 0x14)] public static extern long Umask(int mode);
    }

    public static class Process
    {
        [SevmSyscall(0x0004, 0x01)] public static extern long Getpid();
        [SevmSyscall(0x0004, 0x02)] public static extern long Getppid();
        [SevmSyscall(0x0004, 0x03)] public static extern long Getenv(MemPtr name, int len, MemPtr buf, long cap);
        public static long Getenv(string name, MemPtr buf, long cap) => Getenv(Memory.DataOf(name), name.Length, buf, cap);
        [SevmSyscall(0x0004, 0x04)] public static extern long Setenv(MemPtr name, int nameLen, MemPtr value, int valueLen);
        public static long Setenv(string name, string value) => Setenv(Memory.DataOf(name), name.Length, Memory.DataOf(value), value.Length);
        [SevmSyscall(0x0004, 0x05)] public static extern long Unsetenv(MemPtr name, int len);
        public static long Unsetenv(string name) => Unsetenv(Memory.DataOf(name), name.Length);
        [SevmSyscall(0x0004, 0x06)] public static extern long EnvCount();
        [SevmSyscall(0x0004, 0x07)] public static extern long EnvGet(long i, MemPtr buf, long cap);
        [SevmSyscall(0x0004, 0x08)] public static extern long Getcwd(MemPtr buf, long cap);
        [SevmSyscall(0x0004, 0x09)] public static extern long Chdir(MemPtr path, int len);
        public static long Chdir(string path) => Chdir(Memory.DataOf(path), path.Length);
        [SevmSyscall(0x0004, 0x0A)] public static extern long Spawn(MemPtr desc);
        [SevmSyscall(0x0004, 0x0B)] public static extern long Waitpid(int pid, MemPtr outStatus, int options);
        [SevmSyscall(0x0004, 0x0C)] public static extern long Kill(int pid, int sig);
        [SevmSyscall(0x0004, 0x0D)] public static extern long SigOpen(uint mask);
        [SevmSyscall(0x0004, 0x0E)] public static extern long Getuid();
        [SevmSyscall(0x0004, 0x0F)] public static extern long Getgid();
    }

    public static class Time
    {
        [SevmSyscall(0x0005, 0x01)] public static extern long ClockGettime(int clock, out long outNs);
        [SevmSyscall(0x0005, 0x02)] public static extern long ClockGetres(int clock, out long outNs);
        [SevmSyscall(0x0005, 0x03)] public static extern long Nanosleep(long ns);
        [SevmSyscall(0x0005, 0x04)] public static extern long UtcOffset(long unixSeconds, out int outSeconds);
    }

    public static class Threads
    {
        [SevmSyscall(0x0006, 0x01)] public static extern long Create(MemPtr fn, ulong arg, long stackSize);
        [SevmSyscall(0x0006, 0x02)] public static extern long Join(int tid, MemPtr outValue);
        [SevmSyscall(0x0006, 0x03)] public static extern long Detach(int tid);
        [SevmSyscall(0x0006, 0x04)] public static extern long Self();
        [SevmSyscall(0x0006, 0x05)] public static extern long Yield();
        [SevmSyscall(0x0006, 0x06)] public static extern long Exit(long value);
        [SevmSyscall(0x0006, 0x10)] public static extern long MutexCreate(int flags);
        [SevmSyscall(0x0006, 0x11)] public static extern long MutexLock(int m);
        [SevmSyscall(0x0006, 0x12)] public static extern long MutexTrylock(int m);
        [SevmSyscall(0x0006, 0x13)] public static extern long MutexTimedlock(int m, long ns);
        [SevmSyscall(0x0006, 0x14)] public static extern long MutexUnlock(int m);
        [SevmSyscall(0x0006, 0x15)] public static extern long MutexDestroy(int m);
        [SevmSyscall(0x0006, 0x20)] public static extern long CondCreate();
        [SevmSyscall(0x0006, 0x21)] public static extern long CondWait(int c, int m);
        [SevmSyscall(0x0006, 0x22)] public static extern long CondTimedwait(int c, int m, long ns);
        [SevmSyscall(0x0006, 0x23)] public static extern long CondSignal(int c);
        [SevmSyscall(0x0006, 0x24)] public static extern long CondBroadcast(int c);
        [SevmSyscall(0x0006, 0x25)] public static extern long CondDestroy(int c);
        [SevmSyscall(0x0006, 0x30)] public static extern long RwlockCreate();
        [SevmSyscall(0x0006, 0x31)] public static extern long RwlockRdlock(int l);
        [SevmSyscall(0x0006, 0x32)] public static extern long RwlockWrlock(int l);
        [SevmSyscall(0x0006, 0x33)] public static extern long RwlockUnlock(int l);
        [SevmSyscall(0x0006, 0x34)] public static extern long RwlockDestroy(int l);
        [SevmSyscall(0x0006, 0x40)] public static extern long SemCreate(long initial);
        [SevmSyscall(0x0006, 0x41)] public static extern long SemWait(int s);
        [SevmSyscall(0x0006, 0x42)] public static extern long SemTimedwait(int s, long ns);
        [SevmSyscall(0x0006, 0x43)] public static extern long SemPost(int s);
        [SevmSyscall(0x0006, 0x44)] public static extern long SemDestroy(int s);
        [SevmSyscall(0x0006, 0x50)] public static extern long TlsCreate();
        [SevmSyscall(0x0006, 0x51)] public static extern long TlsGet(long key, out ulong result);
        [SevmSyscall(0x0006, 0x52)] public static extern long TlsSet(long key, ulong value);
        [SevmSyscall(0x0006, 0x53)] public static extern long TlsDelete(long key);
    }

    public static class Atomic
    {
        [SevmSyscall(0x0007, 0x01)] public static extern ulong Load(MemPtr address, int dtype);
        [SevmSyscall(0x0007, 0x02)] public static extern long Store(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x03)] public static extern ulong Exchange(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x04)] public static extern ulong CompareExchange(MemPtr address, int dtype, ulong expected, ulong desired);
        [SevmSyscall(0x0007, 0x05)] public static extern ulong FetchAdd(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x06)] public static extern ulong FetchAnd(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x07)] public static extern ulong FetchOr(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x08)] public static extern ulong FetchXor(MemPtr address, int dtype, ulong value);
        [SevmSyscall(0x0007, 0x09)] public static extern long Fence();
    }

    public static class Net
    {
        [SevmSyscall(0x0008, 0x01)] public static extern long Socket(int family, int type, int protocol);
        [SevmSyscall(0x0008, 0x02)] public static extern long Bind(int fd, MemPtr addr);
        [SevmSyscall(0x0008, 0x03)] public static extern long Listen(int fd, int backlog);
        [SevmSyscall(0x0008, 0x04)] public static extern long Accept(int fd, MemPtr outAddr);
        [SevmSyscall(0x0008, 0x05)] public static extern long Connect(int fd, MemPtr addr);
        [SevmSyscall(0x0008, 0x06)] public static extern long Send(int fd, MemPtr buf, long len, int flags);
        [SevmSyscall(0x0008, 0x07)] public static extern long Recv(int fd, MemPtr buf, long len, int flags);
        [SevmSyscall(0x0008, 0x08)] public static extern long Sendto(int fd, MemPtr buf, long len, int flags, MemPtr addr);
        [SevmSyscall(0x0008, 0x09)] public static extern long Recvfrom(int fd, MemPtr buf, long len, int flags, MemPtr outAddr);
        [SevmSyscall(0x0008, 0x0A)] public static extern long Shutdown(int fd, int how);
        [SevmSyscall(0x0008, 0x0B)] public static extern long Getsockname(int fd, MemPtr outAddr);
        [SevmSyscall(0x0008, 0x0C)] public static extern long Getpeername(int fd, MemPtr outAddr);
        [SevmSyscall(0x0008, 0x0D)] public static extern long Setsockopt(int fd, int level, int option, int value);
        [SevmSyscall(0x0008, 0x0E)] public static extern long Getsockopt(int fd, int level, int option, out int result);
        [SevmSyscall(0x0008, 0x0F)] public static extern long Resolve(MemPtr host, int hostLen, int port, int family, int type, MemPtr result, int count);
        public static long Resolve(string host, int port, int family, int type, MemPtr result, int count) => Resolve(Memory.DataOf(host), host.Length, port, family, type, result, count);
        [SevmSyscall(0x0008, 0x10)] public static extern long Gethostname(MemPtr buf, long cap);
    }

    /// <summary>The client side of TLS, on buffers. The rules are in URT-SYSCALLS.md.</summary>
    public static class TlsSession
    {
        [SevmSyscallExists(0x000A, 0x01)] public static extern bool Exists();
        [SevmSyscall(0x000A, 0x01)] public static extern long Open(MemPtr host, long hostLen, int versions);
        public static long Open(string host, int versions) => Open(Memory.DataOf(host), host.Length, versions);
        [SevmSyscall(0x000A, 0x02)] public static extern long Close(int tls);
        [SevmSyscall(0x000A, 0x03)] public static extern long Trust(int tls, MemPtr der, long len);
        [SevmSyscall(0x000A, 0x04)] public static extern long Put(int tls, MemPtr buf, long len);
        [SevmSyscall(0x000A, 0x05)] public static extern long Get(int tls, MemPtr buf, long cap);
        [SevmSyscall(0x000A, 0x06)] public static extern long Handshake(int tls);
        [SevmSyscall(0x000A, 0x07)] public static extern long Read(int tls, MemPtr buf, long cap);
        [SevmSyscall(0x000A, 0x08)] public static extern long Write(int tls, MemPtr buf, long len);
        [SevmSyscall(0x000A, 0x09)] public static extern long Finish(int tls);
        [SevmSyscall(0x000A, 0x0A)] public static extern long Verify(int tls);
        [SevmSyscall(0x000A, 0x0B)] public static extern long Version(int tls);
        [SevmSyscall(0x000A, 0x0C)] public static extern long Certificate(int tls, MemPtr buf, long cap);
        [SevmSyscall(0x000A, 0x0D)] public static extern long Error(int tls, MemPtr buf, long cap);
    }

    public static class Info
    {
        [SevmSyscall(0x0009, 0x01)] public static extern long Os();
        [SevmSyscall(0x0009, 0x02)] public static extern long Arch();
        [SevmSyscall(0x0009, 0x03)] public static extern long CpuCount();
        [SevmSyscall(0x0009, 0x04)] public static extern long PageSize();
        [SevmSyscall(0x0009, 0x05)] public static extern long TotalMemory();
        [SevmSyscall(0x0009, 0x06)] public static extern long OsVersion(MemPtr buf, long cap);
        [SevmSyscall(0x0009, 0x07)] public static extern long UrtVersion(MemPtr buf, long cap);
        [SevmSyscall(0x0009, 0x0A)] public static extern long Threads();
        [SevmSyscall(0x0009, 0x08)] public static extern long SlotCount();
        [SevmSyscall(0x0009, 0x09)] public static extern long StackSize();
    }

    public static class Errno
    {
        public const int EPERM = 1;
        public const int ENOENT = 2;
        public const int ESRCH = 3;
        public const int EINTR = 4;
        public const int EIO = 5;
        public const int E2BIG = 7;
        public const int ENOEXEC = 8;
        public const int EBADF = 9;
        public const int ECHILD = 10;
        public const int EAGAIN = 11;
        public const int ENOMEM = 12;
        public const int EACCES = 13;
        public const int EBUSY = 16;
        public const int EEXIST = 17;
        public const int EXDEV = 18;
        public const int ENODEV = 19;
        public const int ENOTDIR = 20;
        public const int EISDIR = 21;
        public const int EINVAL = 22;
        public const int ENFILE = 23;
        public const int EMFILE = 24;
        public const int ENOTTY = 25;
        public const int EFBIG = 27;
        public const int ENOSPC = 28;
        public const int ESPIPE = 29;
        public const int EROFS = 30;
        public const int EMLINK = 31;
        public const int EPIPE = 32;
        public const int ERANGE = 34;
        public const int EDEADLK = 35;
        public const int ENAMETOOLONG = 36;
        public const int ENOSYS = 38;
        public const int ENOTEMPTY = 39;
        public const int ELOOP = 40;
        public const int EPROTO = 71;
        public const int EOVERFLOW = 75;
        public const int ENOTSOCK = 88;
        public const int EDESTADDRREQ = 89;
        public const int EMSGSIZE = 90;
        public const int EPROTOTYPE = 91;
        public const int ENOPROTOOPT = 92;
        public const int EPROTONOSUPPORT = 93;
        public const int EOPNOTSUPP = 95;
        public const int EAFNOSUPPORT = 97;
        public const int EADDRINUSE = 98;
        public const int EADDRNOTAVAIL = 99;
        public const int ENETDOWN = 100;
        public const int ENETUNREACH = 101;
        public const int ECONNABORTED = 103;
        public const int ECONNRESET = 104;
        public const int ENOBUFS = 105;
        public const int EISCONN = 106;
        public const int ENOTCONN = 107;
        public const int ETIMEDOUT = 110;
        public const int ECONNREFUSED = 111;
        public const int EHOSTUNREACH = 113;
        public const int EALREADY = 114;
        public const int EINPROGRESS = 115;
    }

    public static class OpenFlags
    {
        public const int RDONLY = 0;
        public const int WRONLY = 1;
        public const int RDWR = 2;
        public const int CREAT = 0x40;
        public const int EXCL = 0x80;
        public const int TRUNC = 0x200;
        public const int APPEND = 0x400;
        public const int NONBLOCK = 0x800;
    }

    public static class Seek
    {
        public const int SET = 0;
        public const int CUR = 1;
        public const int END = 2;
    }

    public static class FileMode
    {
        public const int TYPE_MASK = 0xF000;
        public const int FIFO = 0x1000;
        public const int CHR = 0x2000;
        public const int DIR = 0x4000;
        public const int BLK = 0x6000;
        public const int REG = 0x8000;
        public const int LNK = 0xA000;
        public const int SOCK = 0xC000;
    }

    public static class Access
    {
        public const int F = 0;
        public const int X = 1;
        public const int W = 2;
        public const int R = 4;
    }

    public static class PollEvents
    {
        public const int IN = 1;
        public const int OUT = 4;
        public const int ERR = 8;
        public const int HUP = 0x10;
        public const int NVAL = 0x20;
    }

    public static class Signals
    {
        public const int HUP = 1;
        public const int INT = 2;
        public const int QUIT = 3;
        public const int KILL = 9;
        public const int USR1 = 10;
        public const int USR2 = 12;
        public const int PIPE = 13;
        public const int ALRM = 14;
        public const int TERM = 15;
        public const int CHLD = 17;
    }

    public static class Clocks
    {
        public const int REALTIME = 0;
        public const int MONOTONIC = 1;
    }

    public static class Sockets
    {
        public const int AF_UNSPEC = 0;
        public const int AF_INET = 2;
        public const int AF_INET6 = 10;
        public const int SOCK_STREAM = 1;
        public const int SOCK_DGRAM = 2;
        public const int SHUT_RD = 0;
        public const int SHUT_WR = 1;
        public const int SHUT_RDWR = 2;
        public const int MSG_PEEK = 2;
        public const int SOL_SOCKET = 1;
        public const int SO_REUSEADDR = 2;
        public const int SO_ERROR = 4;
        public const int SO_BROADCAST = 6;
        public const int SO_SNDBUF = 7;
        public const int SO_RCVBUF = 8;
        public const int SO_KEEPALIVE = 9;
        public const int SO_RCVTIMEO = 20;
        public const int SO_SNDTIMEO = 21;
        public const int IPPROTO_TCP = 6;
        public const int TCP_NODELAY = 1;
        public const int IPPROTO_IPV6 = 41;
        public const int IPV6_V6ONLY = 26;
    }

    public static class OsId
    {
        public const int WINDOWS = 1;
        public const int LINUX = 2;
        public const int MACOS = 3;
        public const int OTHER = 255;
    }

    public static class ArchId
    {
        public const int X64 = 1;
        public const int X86 = 2;
        public const int ARM64 = 3;
        public const int ARM32 = 4;
        public const int OTHER = 255;
    }
}
