/* The interface to the operating system. Only files below pal/ include OS headers.
 *
 * Functions that return int64_t or int give a value >= 0, or -errno with the
 * portable numbers below. Strings are UTF-8 and NUL-terminated. Output strings
 * go to a pal_text that the caller frees. */
#ifndef SEVM_PAL_H
#define SEVM_PAL_H

#include <stddef.h>
#include <stdint.h>

enum {
    U_EPERM = 1, U_ENOENT = 2, U_ESRCH = 3, U_EINTR = 4, U_EIO = 5, U_E2BIG = 7, U_ENOEXEC = 8,
    U_EBADF = 9, U_ECHILD = 10, U_EAGAIN = 11, U_ENOMEM = 12, U_EACCES = 13, U_EBUSY = 16,
    U_EEXIST = 17, U_EXDEV = 18, U_ENODEV = 19, U_ENOTDIR = 20, U_EISDIR = 21, U_EINVAL = 22,
    U_ENFILE = 23, U_EMFILE = 24, U_ENOTTY = 25, U_EFBIG = 27, U_ENOSPC = 28, U_ESPIPE = 29,
    U_EROFS = 30, U_EMLINK = 31, U_EPIPE = 32, U_ERANGE = 34, U_EDEADLK = 35, U_ENAMETOOLONG = 36,
    U_ENOSYS = 38, U_ENOTEMPTY = 39, U_ELOOP = 40, U_EPROTO = 71, U_EOVERFLOW = 75, U_ENOTSOCK = 88,
    U_EDESTADDRREQ = 89, U_EMSGSIZE = 90, U_EPROTOTYPE = 91, U_ENOPROTOOPT = 92,
    U_EPROTONOSUPPORT = 93, U_EOPNOTSUPP = 95, U_EAFNOSUPPORT = 97, U_EADDRINUSE = 98,
    U_EADDRNOTAVAIL = 99, U_ENETDOWN = 100, U_ENETUNREACH = 101, U_ECONNABORTED = 103,
    U_ECONNRESET = 104, U_ENOBUFS = 105, U_EISCONN = 106, U_ENOTCONN = 107, U_ETIMEDOUT = 110,
    U_ECONNREFUSED = 111, U_EHOSTUNREACH = 113, U_EALREADY = 114, U_EINPROGRESS = 115
};

/* Set by --trace: codes without a mapping are printed before they become EIO. */
extern int pal_trace;
/* errno on POSIX; GetLastError() or WSAGetLastError() on Windows. Returns -U_E*. */
int pal_map_error(int os_error);

/* ---- Process-wide setup --------------------------------------------------------- */

int pal_init(void);
/* For a library in the process of somebody else: only what pipes and, with `net`, sockets need. */
int pal_init_shared(int net);
/* Returns argv in UTF-8. */
char** pal_arguments(int* argc, char** argv);
int pal_exit_code(int64_t code); /* what the system can pass on */
/* Ends the process now: no cleanup, other threads just stop. */
void pal_exit(int64_t code);
void pal_restore(void); /* undoes pal_init before a normal end */

typedef struct pal_text {
    char* p; /* malloc'd, NUL-terminated */
    size_t n;
} pal_text;

/* ---- Files ------------------------------------------------------------------------- */

typedef enum { PAL_FILE, PAL_PIPE, PAL_CHAR, PAL_SOCKET, PAL_DIR, PAL_SIGNAL } pal_kind;
typedef struct pal_file pal_file;

enum {
    U_WRONLY = 1, U_RDWR = 2, U_CREAT = 0x40, U_EXCL = 0x80, U_TRUNC = 0x200, U_APPEND = 0x400,
    U_NONBLOCK = 0x800
};
enum {
    U_FIFO = 0x1000, U_CHR = 0x2000, U_DIR = 0x4000, U_BLK = 0x6000, U_REG = 0x8000,
    U_LNK = 0xA000, U_SOCK = 0xC000
};
enum { U_POLLIN = 1, U_POLLOUT = 4, U_POLLERR = 8, U_POLLHUP = 0x10, U_POLLNVAL = 0x20 };

typedef struct pal_stat {
    uint64_t dev, ino;
    uint32_t mode, nlink, uid, gid;
    int64_t size, atime_ns, mtime_ns, ctime_ns;
} pal_stat;

typedef struct pal_pollfd {
    pal_file* file; /* NULL: ignored */
    int16_t events, revents;
} pal_pollfd;

pal_kind pal_file_kind(const pal_file* f);
int pal_std(int index, pal_file** out); /* 0, 1 or 2. -U_EBADF if the process has none */
int pal_null(pal_file** out);
void pal_close(pal_file* f); /* frees f */
int64_t pal_read(pal_file* f, void* p, size_t n);
int64_t pal_write(pal_file* f, const void* p, size_t n);
int64_t pal_pread(pal_file* f, void* p, size_t n, int64_t offset);
int64_t pal_pwrite(pal_file* f, const void* p, size_t n, int64_t offset);
int64_t pal_seek(pal_file* f, int64_t offset, int whence);
int pal_sync(pal_file* f);
int pal_truncate(pal_file* f, int64_t n);
int pal_isatty(pal_file* f);
int pal_pipe(pal_file** read_end, pal_file** write_end);
int pal_set_nonblock(pal_file* f, int on);
int pal_poll(pal_pollfd* fds, size_t count, int64_t timeout_ms); /* negative: forever */

/* ---- File system ---------------------------------------------------------------------- */

int pal_open(const char* path, uint32_t flags, uint32_t mode, pal_file** out);
int pal_stat_path(const char* path, int follow, pal_stat* out);
int pal_stat_file(pal_file* f, pal_stat* out);
int pal_mkdir(const char* path, uint32_t mode);
int pal_rmdir(const char* path);
int pal_unlink(const char* path);
int pal_rename(const char* from, const char* to);
int pal_link(const char* from, const char* to);
int pal_symlink(const char* target, const char* path);
int pal_readlink(const char* path, pal_text* out);
int pal_chmod(const char* path, uint32_t mode);
int pal_access(const char* path, uint32_t mode);
int pal_opendir(const char* path, pal_file** out);
int pal_readdir(pal_file* dir, pal_text* out); /* 1: an entry, 0: the end */
int pal_utimens(const char* path, int64_t atime_ns, int64_t mtime_ns);
int pal_realpath(const char* path, pal_text* out);
int pal_chown(const char* path, uint32_t uid, uint32_t gid);
int pal_umask(uint32_t mode);

/* ---- Processes ---------------------------------------------------------------------------- */

typedef struct pal_child pal_child;
typedef struct pal_spawn_args {
    const char* path;
    int search_path;
    const char* const* args; /* from argument 1, NULL at the end */
    const char* const* env;  /* NULL: inherit */
    const char* cwd;         /* NULL: inherit */
    pal_file* std[3];
} pal_spawn_args;

int64_t pal_getpid(void);
int64_t pal_getppid(void);
/* The caller serialises access to the environment. */
int pal_getenv(const char* name, pal_text* out);
int pal_setenv(const char* name, const char* value); /* NULL removes it */
char** pal_environ(void); /* NULL-terminated, free with pal_free_list; NULL: no memory */
void pal_free_list(char** list);
int pal_getcwd(pal_text* out);
int pal_chdir(const char* path);
int64_t pal_spawn(const pal_spawn_args* a, pal_child** out); /* process id */
int pal_wait(pal_child* c, int block, int32_t* status);      /* 1: ended, 0: still running */
void pal_child_free(pal_child* c);
int pal_kill(int64_t pid, int sig);
int pal_sig_open(uint32_t mask, pal_file** out);
int64_t pal_getuid(void);
int64_t pal_getgid(void);

/* ---- Time and system information ------------------------------------------------------------ */

int pal_clock(int monotonic, int64_t* ns);
int pal_clock_resolution(int monotonic, int64_t* ns);
void pal_sleep(int64_t ns);
int pal_utc_offset(int64_t unix_seconds, int32_t* out);
int pal_os(void);
int pal_arch(void);
int64_t pal_cpu_count(void);
int64_t pal_page_size(void);
int64_t pal_total_memory(void);
int pal_os_version(pal_text* out);

/* ---- Threads ------------------------------------------------------------------------------------ */

typedef struct pal_mutex pal_mutex;
typedef struct pal_cond pal_cond;
typedef void (*pal_thread_func)(void* arg);

pal_mutex* pal_mutex_new(void); /* NULL: no memory */
void pal_mutex_free(pal_mutex* m);
void pal_mutex_lock(pal_mutex* m);
void pal_mutex_unlock(pal_mutex* m);
pal_cond* pal_cond_new(void);
void pal_cond_free(pal_cond* c);
void pal_cond_wait(pal_cond* c, pal_mutex* m);
/* `deadline` is a monotonic clock value. Returns 0 if it has passed. */
int pal_cond_wait_until(pal_cond* c, pal_mutex* m, int64_t deadline);
void pal_cond_signal(pal_cond* c);
void pal_cond_broadcast(pal_cond* c);
int pal_thread_start(pal_thread_func fn, void* arg); /* detached */
void* pal_current(void); /* one pointer per thread, at first NULL */
void pal_set_current(void* p);
void pal_yield(void);

/* ---- Sockets --------------------------------------------------------------------------------------- */

typedef struct pal_address {
    uint16_t family, port;
    uint32_t flowinfo, scope_id;
    uint8_t address[16];
} pal_address;
enum { U_INET = 2, U_INET6 = 10, U_STREAM = 1, U_DGRAM = 2, U_MSG_PEEK = 2 };
enum {
    U_SOL_SOCKET = 1, U_SOL_TCP = 6, U_SOL_IPV6 = 41,
    U_SO_REUSEADDR = 2, U_SO_ERROR = 4, U_SO_BROADCAST = 6, U_SO_SNDBUF = 7, U_SO_RCVBUF = 8,
    U_SO_KEEPALIVE = 9, U_SO_RCVTIMEO = 20, U_SO_SNDTIMEO = 21, U_TCP_NODELAY = 1, U_IPV6_V6ONLY = 26
};

int pal_socket(int family, int type, int protocol, pal_file** out);
int pal_bind(pal_file* f, const pal_address* a);
int pal_listen(pal_file* f, int backlog);
int pal_accept(pal_file* f, pal_address* a, pal_file** out);
int pal_connect(pal_file* f, const pal_address* a);
int64_t pal_send(pal_file* f, const void* p, size_t n, int flags, const pal_address* to);
int64_t pal_recv(pal_file* f, void* p, size_t n, int flags, pal_address* from);
int pal_shutdown(pal_file* f, int how);
int pal_sockname(pal_file* f, int peer, pal_address* a);
int pal_setsockopt(pal_file* f, int level, int option, int32_t value);
int pal_getsockopt(pal_file* f, int level, int option, int32_t* value);
/* Returns how many addresses exist and stores up to `count`. */
int64_t pal_resolve(const char* host, int port, int family, int type, pal_address* out, size_t count);
int pal_gethostname(pal_text* out);

int pal_is_address(const char* host); /* and not a name */

/* ---- TLS --------------------------------------------------------------------------------------------- */
/* The client side, on buffers. Encrypted bytes from the network go in with `put`, and those for it come out of `get`.
 * -U_EAGAIN: more input is needed, or for `put` and `write`, that something is taken out first.
 * One thread at a time. Nothing waits, except that `verify` can download certificates. */

typedef struct pal_tls pal_tls;
enum { U_TLS_1_2 = 1, U_TLS_1_3 = 2 };
enum { U_TLS_NO_CERTIFICATE = 1, U_TLS_WRONG_NAME = 2, U_TLS_UNTRUSTED = 4 };
#define PAL_TLS_BUFFER 0x40000u /* The buffers of a session become hardly larger. */

int pal_tls_new(const char* host, uint32_t versions, pal_tls** out); /* -U_ENOSYS: there is no TLS */
void pal_tls_free(pal_tls* t);
int pal_tls_trust(pal_tls* t, const void* der, size_t n); /* From the first call on, only such roots are trusted. */
int64_t pal_tls_put(pal_tls* t, const void* p, size_t n); /* n = 0: the connection has ended */
int64_t pal_tls_get(pal_tls* t, void* p, size_t n);       /* 0: nothing to send */
int pal_tls_handshake(pal_tls* t);                        /* 1: finished */
int64_t pal_tls_read(pal_tls* t, void* p, size_t n);      /* 0: the server has said that this is the end */
int64_t pal_tls_write(pal_tls* t, const void* p, size_t n);
int pal_tls_finish(pal_tls* t);                           /* tells the server that this is the end */
int pal_tls_verify(pal_tls* t);                           /* what is wrong with the certificate */
int pal_tls_version(pal_tls* t);
int pal_tls_certificate(pal_tls* t, pal_text* out);       /* DER */
int pal_tls_error(pal_tls* t, pal_text* out);             /* why the last function failed, "" if none did */

/* ---- Dynamic libraries ----------------------------------------------------------------------------- */

void* pal_dlopen(const char* path); /* NULL on failure */
void* pal_dlsym(void* library, const char* name);
void pal_dlclose(void* library);

#endif
