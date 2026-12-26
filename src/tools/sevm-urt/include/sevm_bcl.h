/* SEVM.Bcl: what .NET programs for SEVM need from their host, as a library for any host.
 * See docs/Tools/BCL.md.
 *
 * SEVMBcl_Attach gives a VM the syscalls of docs/Tools/URT-SYSCALLS.md that Console, File,
 * Directory, Environment and so on use. The host decides what is behind them: all files
 * come from SEVMBcl_FileSystem tables, which it can implement itself. */
#ifndef SEVM_BCL_H
#define SEVM_BCL_H

#include "sevm.h"

#if defined(SEVMBCL_STATIC)
#  define SEVMBCL_API
#elif defined(_WIN32)
#  if defined(SEVMBCL_BUILD)
#    define SEVMBCL_API __declspec(dllexport)
#  else
#    define SEVMBCL_API __declspec(dllimport)
#  endif
#elif defined(__GNUC__)
#  define SEVMBCL_API __attribute__((visibility("default")))
#else
#  define SEVMBCL_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define SEVMBCL_ABI_VERSION 1u

/* ---- Results of file functions -------------------------------------------- */

/* Functions return a value >= 0, or one of these numbers with a minus sign. The numbers
 * are the same on every platform. Any other number is allowed too, up to 4095. */
enum {
    SEVMBCL_EPERM = 1, SEVMBCL_ENOENT = 2, SEVMBCL_EIO = 5, SEVMBCL_EBADF = 9, SEVMBCL_ENOMEM = 12,
    SEVMBCL_EACCES = 13, SEVMBCL_EBUSY = 16, SEVMBCL_EEXIST = 17, SEVMBCL_EXDEV = 18,
    SEVMBCL_ENOTDIR = 20, SEVMBCL_EISDIR = 21, SEVMBCL_EINVAL = 22, SEVMBCL_EMFILE = 24,
    SEVMBCL_EFBIG = 27, SEVMBCL_ENOSPC = 28, SEVMBCL_ESPIPE = 29, SEVMBCL_EROFS = 30,
    SEVMBCL_EPIPE = 32, SEVMBCL_ENAMETOOLONG = 36, SEVMBCL_ENOSYS = 38, SEVMBCL_ENOTEMPTY = 39,
    SEVMBCL_ELOOP = 40, SEVMBCL_EOVERFLOW = 75, SEVMBCL_EOPNOTSUPP = 95
};
/* A failure that the program must not handle, such as a bug in the host: the guest traps. */
#define SEVMBCL_FATAL INT64_MIN

/* ---- Files ------------------------------------------------------------------ */

enum { /* flags of open */
    SEVMBCL_RDONLY = 0, SEVMBCL_WRONLY = 1, SEVMBCL_RDWR = 2, SEVMBCL_ACCESS_MASK = 3,
    SEVMBCL_CREAT = 0x40, SEVMBCL_EXCL = 0x80, SEVMBCL_TRUNC = 0x200, SEVMBCL_APPEND = 0x400
};
enum { SEVMBCL_SEEK_SET = 0, SEVMBCL_SEEK_CUR = 1, SEVMBCL_SEEK_END = 2 };
enum { /* the kind of a file, in the high bits of its mode */
    SEVMBCL_S_IFMT = 0xF000, SEVMBCL_S_IFIFO = 0x1000, SEVMBCL_S_IFCHR = 0x2000,
    SEVMBCL_S_IFDIR = 0x4000, SEVMBCL_S_IFREG = 0x8000, SEVMBCL_S_IFLNK = 0xA000
};

/* Times are nanoseconds since 1970-01-01 UTC. */
typedef struct SEVMBcl_Stat {
    uint64_t dev, ino;
    uint32_t mode, nlink, uid, gid;
    int64_t size, atime_ns, mtime_ns, ctime_ns;
} SEVMBcl_Stat;

/* The functions of an open file. Set struct_size to sizeof(SEVMBcl_FileOps). Functions that are NULL
 * give a suitable error. `file` is the `data` of the SEVMBcl_File.
 * A program with several threads can call them at the same time, also for one file. */
typedef struct SEVMBcl_FileOps {
    uint32_t struct_size;
    uint32_t reserved;
    /* Returns the number of bytes, 0 at the end of the file. */
    int64_t (*read)(void* file, void* buffer, size_t length);
    int64_t (*write)(void* file, const void* bytes, size_t length); /* may write less */
    int64_t (*seek)(void* file, int64_t offset, int32_t whence);    /* returns the new position */
    /* These leave the position as it is. */
    int64_t (*pread)(void* file, void* buffer, size_t length, int64_t offset);
    int64_t (*pwrite)(void* file, const void* bytes, size_t length, int64_t offset);
    int64_t (*truncate)(void* file, int64_t length);
    int64_t (*sync)(void* file);
    int64_t (*stat)(void* file, SEVMBcl_Stat* out);
    int64_t (*isatty)(void* file); /* 1 or 0 */
    /* The last call for a file. The result goes to the guest, the file is gone in any case. */
    int64_t (*close)(void* file);
} SEVMBcl_FileOps;

typedef struct SEVMBcl_File {
    const SEVMBcl_FileOps* ops;
    void* data;
} SEVMBcl_File;

/* ---- File systems ------------------------------------------------------------- */

/* A place for files. Set struct_size to sizeof(SEVMBcl_FileSystem). Functions that are NULL
 * give ENOSYS, or do what their comment says. `fs` is `user`.
 *
 * Paths are UTF-8 and always absolute and clean: they start with '/', have no empty, "." or
 * ".." parts and no '/' at the end. "/" is the root of this file system, wherever it is mounted.
 * So an implementation can append the path to a directory of its own. It must still take care
 * of symbolic links, and on Windows of names such as "a\\b" or "NUL";
 * SEVMBcl_NewDirectoryFileSystem does all that. */
typedef struct SEVMBcl_FileSystem {
    uint32_t struct_size;
    uint32_t reserved;
    void* user;
    int64_t (*open)(void* fs, const char* path, uint32_t flags, uint32_t mode, SEVMBcl_File* out);
    int64_t (*stat)(void* fs, const char* path, int32_t follow, SEVMBcl_Stat* out);
    int64_t (*access)(void* fs, const char* path, uint32_t mode); /* NULL: decided with stat */
    /* A list of names, without "." and "..". `readdir` gives the length of the next name, without a
     * NUL, or 0 at the end. If it is larger than `capacity`, the next call gives the same name again. */
    int64_t (*opendir)(void* fs, const char* path, void** out);
    int64_t (*readdir)(void* fs, void* dir, char* name, size_t capacity);
    void (*closedir)(void* fs, void* dir);
    int64_t (*mkdir)(void* fs, const char* path, uint32_t mode);
    int64_t (*rmdir)(void* fs, const char* path);
    int64_t (*unlink)(void* fs, const char* path);
    int64_t (*rename)(void* fs, const char* from, const char* to); /* replaces an existing file */
    int64_t (*link)(void* fs, const char* from, const char* to);
    int64_t (*symlink)(void* fs, const char* target, const char* path); /* `target` as the guest gave it */
    /* Like readdir: gives the length, and writes the text if it fits. */
    int64_t (*readlink)(void* fs, const char* path, char* buffer, size_t capacity);
    int64_t (*chmod)(void* fs, const char* path, uint32_t mode);
    int64_t (*utimens)(void* fs, const char* path, int64_t atime_ns, int64_t mtime_ns);
} SEVMBcl_FileSystem;

/* The file systems below, and those of the host, work with several VMs at once. Free them after
 * the SEVMBcl objects that use them. */

/* The files below a directory of the host: the guest sees `directory` as "/". It cannot leave it,
 * neither with "..", nor through symbolic links, whose targets also start at the directory. It cannot
 * create symbolic links or open devices. The directory must exist. */
enum { SEVMBCL_READ_ONLY = 1 };
SEVMBCL_API int64_t SEVMBcl_NewDirectoryFileSystem(const char* directory, uint32_t flags,
                                                   SEVMBcl_FileSystem** out);
/* Files in memory. `limit`: bytes for contents and names, 0 for no limit; then writing gives ENOSPC. */
SEVMBCL_API int64_t SEVMBcl_NewMemoryFileSystem(uint64_t limit, SEVMBcl_FileSystem** out);
/* Only for the two above. */
SEVMBCL_API void SEVMBcl_FreeFileSystem(SEVMBcl_FileSystem* fs);

/* For hosts, with any file system: replaces a whole file, or reads one. Returns the length.
 * Free the bytes, which are followed by a NUL, with SEVMBcl_FreeBytes. */
SEVMBCL_API int64_t SEVMBcl_WriteFile(const SEVMBcl_FileSystem* fs, const char* path, const void* bytes,
                                      size_t length);
SEVMBCL_API int64_t SEVMBcl_ReadFile(const SEVMBcl_FileSystem* fs, const char* path, void** out);
SEVMBCL_API void SEVMBcl_FreeBytes(void* bytes);

/* ---- The library in a VM ----------------------------------------------------------- */

typedef struct SEVMBcl SEVMBcl;

enum {
    SEVMBCL_INHERIT_STDIO = 1, /* descriptors 0 to 2 that are not given: those of this process */
    SEVMBCL_NET = 2,           /* sockets and TLS, with all networks this process can reach */
    SEVMBCL_PROCESS = 4,       /* starting programs and sending signals, with all rights of this process */
    /* Threads, which take turns on the thread that calls the VM: SEVM_EnableEmulatedThreads with the clock of this
     * system. A thread that waits for a file or a socket holds up all others. */
    SEVMBCL_EMULATED_THREADS = 8
};

/* Put at `path`, for example "/tmp". The longest match wins. "/" is the root file system. */
typedef struct SEVMBcl_Mount {
    const char* path;
    const SEVMBcl_FileSystem* fs;
} SEVMBcl_Mount;

/* Zero-initialise, set struct_size, then set what is needed. The texts and lists are copied. */
typedef struct SEVMBcl_Config {
    uint32_t struct_size;
    uint32_t flags;
    const SEVMBcl_Mount* mounts; /* none: the program finds no files */
    uint32_t mount_count;
    uint32_t reserved;
    const char* directory;   /* the current directory at first; default "/" */
    const char* const* args; /* of the program, NULL at the end; default none */
    const char* const* env;  /* "NAME=value", NULL at the end; default none */
    /* Descriptors 0 to 2. `ops` NULL: closed, or inherited. SEVMBcl_Free closes them, and so does
     * SEVMBcl_Attach if it fails. */
    SEVMBcl_File stdio[3];
} SEVMBcl_Config;

SEVMBCL_API uint32_t SEVMBcl_GetAbiVersion(void);
/* Adds the syscalls to the VM. Call it before any CPU runs. A program that uses core.exit halts its
 * CPU; the exit code is that of the CPU. In a thread of the guest, it ends all threads and the call.
 * Fails with SEVM_ERR_INVALID_ARGUMENT if a mount or the directory is not a clean absolute path. */
SEVMBCL_API SEVM_Status SEVMBcl_Attach(SEVM* vm, const SEVMBcl_Config* config, SEVMBcl** out);
/* Closes all files that the guest left open. Call it after SEVM_DestroyVM, or when no CPU will run again. */
SEVMBCL_API void SEVMBcl_Free(SEVMBcl* bcl);

#ifdef __cplusplus
}
#endif

#endif /* SEVM_BCL_H */
