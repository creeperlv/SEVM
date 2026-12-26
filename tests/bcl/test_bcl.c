/* SEVM.Bcl in the VM of a host. The guest is one function for each syscall. */
#include "pal/pal.h"
#include "sevm_bcl.h"
#include "sevm_build.h"
#include "sevm_test.h"

#ifdef __GNUC__ /* SYS() takes signed and unsigned values alike */
#pragma GCC diagnostic ignored "-Wsign-conversion"
#elif defined(_MSC_VER)
#pragma warning(disable : 4245 4334)
#endif

#define ENOENT_ (-SEVMBCL_ENOENT)
#define TRAPPED INT64_C(-1000000)

typedef struct call {
    uint16_t ns, fn;
    int argc;
    const char* name;
    uint32_t offset;
} call;

static call calls[] = {
    { 1, 3, 1, "exit", 0 },      { 1, 4, 0, "args_count", 0 }, { 1, 5, 3, "arg_get", 0 },
    { 2, 1, 3, "read", 0 },      { 2, 2, 3, "write", 0 },      { 2, 3, 4, "pread", 0 },
    { 2, 4, 4, "pwrite", 0 },    { 2, 5, 3, "lseek", 0 },      { 2, 6, 1, "close", 0 },
    { 2, 7, 1, "dup", 0 },       { 2, 9, 1, "fsync", 0 },      { 2, 10, 2, "ftruncate", 0 },
    { 2, 11, 1, "isatty", 0 },   { 2, 12, 1, "pipe", 0 },      { 2, 13, 3, "poll", 0 },
    { 3, 1, 4, "open", 0 },      { 3, 2, 3, "stat", 0 },       { 3, 3, 3, "lstat", 0 },
    { 3, 4, 2, "fstat", 0 },     { 3, 5, 3, "mkdir", 0 },      { 3, 6, 2, "rmdir", 0 },
    { 3, 7, 2, "unlink", 0 },    { 3, 8, 4, "rename", 0 },     { 3, 9, 4, "link", 0 },
    { 3, 10, 4, "symlink", 0 },  { 3, 11, 4, "readlink", 0 },  { 3, 12, 3, "chmod", 0 },
    { 3, 13, 3, "access", 0 },   { 3, 14, 2, "opendir", 0 },   { 3, 15, 3, "readdir", 0 },
    { 3, 16, 1, "closedir", 0 }, { 3, 17, 3, "utimens", 0 },   { 3, 18, 4, "realpath", 0 },
    { 3, 20, 1, "umask", 0 },    { 4, 1, 0, "getpid", 0 },     { 4, 3, 4, "getenv", 0 },
    { 4, 4, 4, "setenv", 0 },    { 4, 5, 2, "unsetenv", 0 },   { 4, 6, 0, "env_count", 0 },
    { 4, 7, 3, "env_get", 0 },   { 4, 8, 2, "getcwd", 0 },     { 4, 9, 2, "chdir", 0 },
    { 4, 10, 1, "spawn", 0 },    { 5, 1, 2, "clock", 0 },      { 5, 3, 1, "sleep", 0 },
    { 6, 20, 1, "mutex_unlock", 0 }, { 6, 19, 2, "mutex_timedlock", 0 }, { 6, 16, 1, "mutex_create", 0 },
         { 6, 4, 0, "thread_self", 0 },
    { 8, 1, 3, "socket", 0 },    { 9, 7, 2, "version", 0 },   { 9, 10, 0, "threads", 0 },
    { 10, 1, 3, "tls_open", 0 }, { 10, 6, 1, "tls_handshake", 0 }
};
#define CALLS (sizeof calls / sizeof calls[0])

typedef struct machine {
    SEVM* vm;
    SEVMCpu* cpu;
    SEVMBcl* bcl;
    uint64_t base, buf;
} machine;
static machine M;

static SEVM_Status start(machine* m, const SEVMBcl_Config* config)
{
    Mod code = { 0 };
    size_t i;
    SEVM_Status s;
    memset(m, 0, sizeof *m);
    code.name = "calls";
    mod_func(&code, "base");
    for (i = 0; i < CALLS; i++) {
        calls[i].offset = (uint32_t)code.code.n;
        op_sys(&code, (uint8_t)calls[i].argc, 0, calls[i].ns, calls[i].fn);
        op_ret(&code, 0);
    }
    if (SEVM_CreateVM(&m->vm) != SEVM_OK)
        abort();
    s = SEVMBcl_Attach(m->vm, config, &m->bcl);
    if (s == SEVM_OK && (mod_load(m->vm, &code, NULL) != SEVM_OK || SEVM_PrepareCall(m->vm, &m->cpu) != SEVM_OK ||
                         SEVM_FindSymbol(m->vm, "base", &m->base) != SEVM_OK || !(m->buf = SEVM_AllocMem(m->cpu, 65536))))
        abort();
    mod_free(&code);
    return s;
}

static void stop(machine* m)
{
    SEVM_DestroyVM(m->vm);
    SEVMBcl_Free(m->bcl);
}

static int64_t run(machine* m, const char* name, int n, const uint64_t* a)
{
    size_t i = 0;
    int k;
    while (strcmp(calls[i].name, name))
        i++;
    if (calls[i].argc != n)
        abort();
    for (k = 0; k < n; k++)
        SEVM_SetRegValue_uint64(m->cpu, (uint8_t)k, a[k]);
    return SEVM_CallPtr(m->cpu, m->base + calls[i].offset) == SEVM_OK ? SEVM_GetExitCode(m->cpu) : TRAPPED;
}
#define ARGS(...) (const uint64_t[]){ 0, __VA_ARGS__ }
#define SYS0(name) run(&M, name, 0, NULL)
#define SYS(name, ...) run(&M, name, (int)(sizeof(ARGS(__VA_ARGS__)) / 8) - 1, ARGS(__VA_ARGS__) + 1)
#define B M.buf, 65536

static uint64_t bytes(const void* p, size_t n)
{
    uint64_t g = SEVM_AllocMem(M.cpu, (uint32_t)n + 1);
    if (!g || (n && SEVM_WriteMemValuePtr(M.cpu, g, p, (uint32_t)n) != SEVM_OK))
        abort();
    return g;
}
#define S(text) bytes(text, strlen(text)), strlen(text)

static const char* text(int64_t n) /* what a call wrote to the buffer */
{
    static char b[65537];
    if (n < 0 || n > 65536 || (n && SEVM_GetMemValuePtrWrite(M.cpu, M.buf, (uint32_t)n, (uint8_t*)b) != SEVM_OK))
        return n == TRAPPED ? SEVM_GetLastErrorCPU(M.cpu) : "(invalid)";
    b[n] = 0;
    return b;
}
#define WORD(offset) SEVM_GetMemValue_int64(M.cpu, M.buf + (offset))
#define MODE() SEVM_GetMemValue_int32(M.cpu, M.buf + 16)

static int64_t put(const char* path, const char* content)
{
    int64_t fd = SYS("open", S(path), SEVMBCL_WRONLY | SEVMBCL_CREAT | SEVMBCL_TRUNC, 0666), r;
    if (fd < 0)
        return fd;
    r = SYS("write", fd, S(content));
    SYS("close", fd);
    return r;
}

static const char* get(const char* path)
{
    int64_t fd = SYS("open", S(path), 0, 0), n;
    if (fd < 0)
        return "(cannot open)";
    n = SYS("read", fd, B);
    SYS("close", fd);
    return text(n);
}

/* The sorted names in a directory, with a space after each. */
static const char* list(const char* path)
{
    static char result[1024];
    char names[32][64];
    int64_t dir = SYS("opendir", S(path)), n;
    int count = 0, i;
    if (dir < 0)
        return "(cannot open)";
    while ((n = SYS("readdir", dir, B)) > 0 && count < 32) {
        for (i = count++; i > 0 && strcmp(names[i - 1], text(n)) > 0; i--)
            strcpy(names[i], names[i - 1]);
        strcpy(names[i], text(n));
    }
    CHECK_EQ(n, 0);
    CHECK_EQ(SYS("closedir", dir), 0);
    result[0] = 0;
    for (i = 0; i < count; i++)
        strcat(strcat(result, names[i]), " ");
    return result;
}

static void begin(const SEVMBcl_Mount* mounts, uint32_t count)
{
    SEVMBcl_Config c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.mounts = mounts;
    c.mount_count = count;
    if (start(&M, &c) != SEVM_OK)
        abort();
}

/* ---- Every file system behaves like this --------------------------------------------- */

static void common(void)
{
    int64_t fd, dup;
    uint64_t times;
    CHECK_STR(list("/"), "");
    CHECK_EQ(SYS("open", S("/none"), 0, 0), ENOENT_);
    CHECK_EQ(SYS("open", S("/none/x"), SEVMBCL_WRONLY | SEVMBCL_CREAT, 0666), ENOENT_);
    CHECK_EQ(SYS("open", S(""), 0, 0), ENOENT_);
    CHECK_EQ(SYS("open", S("/"), 0, 0), -SEVMBCL_EISDIR);

    fd = SYS("open", S("/a.txt"), SEVMBCL_RDWR | SEVMBCL_CREAT | SEVMBCL_EXCL, 0666);
    CHECK(fd >= 0);
    CHECK_EQ(SYS("open", S("/a.txt"), SEVMBCL_RDWR | SEVMBCL_CREAT | SEVMBCL_EXCL, 0666), -SEVMBCL_EEXIST);
    CHECK_EQ(SYS("write", fd, S("0123456789")), 10);
    CHECK_EQ(SYS("read", fd, B), 0);
    CHECK_EQ(SYS("lseek", fd, 2, 0), 2);
    CHECK_EQ(SYS("read", fd, M.buf, 3), 3);
    CHECK_STR(text(3), "234");
    CHECK_EQ(SYS("pread", fd, B, 7), 3);
    CHECK_STR(text(3), "789");
    CHECK_EQ(SYS("pwrite", fd, S("ab"), 0), 2);
    CHECK_EQ(SYS("lseek", fd, 0, 1), 5);
    CHECK_EQ(SYS("lseek", fd, -1, 0), -SEVMBCL_EINVAL);
    CHECK_EQ(SYS("lseek", fd, INT64_MIN, 1), -SEVMBCL_EINVAL);
    CHECK_EQ(SYS("lseek", fd, -4, 2), 6);
    dup = SYS("dup", fd);
    CHECK_EQ(SYS("read", dup, M.buf, 1), 1);
    CHECK_STR(text(1), "6");
    CHECK_EQ(SYS("lseek", fd, 0, 1), 7);
    CHECK_EQ(SYS("close", dup), 0);
    CHECK_EQ(SYS("ftruncate", fd, 4), 0);
    CHECK_EQ(SYS("ftruncate", fd, 6), 0);
    CHECK_EQ(SYS("pread", fd, B, 0), 6);
    CHECK(!memcmp(text(6), "ab23\0\0", 6));
    CHECK_EQ(SYS("fsync", fd), 0);
    CHECK_EQ(SYS("isatty", fd), 0);
    CHECK_EQ(SYS("fstat", fd, M.buf), 0);
    CHECK_EQ(WORD(32), 6);
    CHECK_EQ(MODE() & 0xF000, SEVMBCL_S_IFREG);
    CHECK_EQ(SYS("close", fd), 0);
    CHECK_EQ(SYS("read", fd, B), -SEVMBCL_EBADF);

    fd = SYS("open", S("/a.txt"), SEVMBCL_WRONLY | SEVMBCL_APPEND, 0);
    CHECK_EQ(SYS("read", fd, B), -SEVMBCL_EBADF);
    CHECK_EQ(SYS("ftruncate", fd, 4), 0);
    CHECK_EQ(SYS("write", fd, S("+")), 1);
    SYS("close", fd);
    CHECK_STR(get("/a.txt"), "ab23+");
    fd = SYS("open", S("/a.txt"), 0, 0);
    CHECK_EQ(SYS("write", fd, S("+")), -SEVMBCL_EBADF);
    CHECK_EQ(SYS("read", fd, M.buf, 0), 0);
    SYS("close", fd);
    CHECK_EQ(put("/a.txt", "new"), 3);
    CHECK_STR(get("/a.txt"), "new");

    /* Directories */
    CHECK_EQ(SYS("mkdir", S("/d"), 0777), 0);
    CHECK_EQ(SYS("mkdir", S("/d"), 0777), -SEVMBCL_EEXIST);
    CHECK_EQ(SYS("mkdir", S("/x/y"), 0777), ENOENT_);
    CHECK_EQ(put("/d/b.txt", "b"), 1);
    CHECK_EQ(put("/d/zw\xC3\xB6lf", "12"), 2);
    CHECK_STR(list("/d"), "b.txt zw\xC3\xB6lf ");
    CHECK_STR(list("/"), "a.txt d ");
    CHECK_EQ(SYS("opendir", S("/a.txt")), -SEVMBCL_ENOTDIR);
    CHECK_EQ(SYS("open", S("/a.txt/b"), 0, 0), -SEVMBCL_ENOTDIR);
    CHECK_EQ(SYS("rmdir", S("/d")), -SEVMBCL_ENOTEMPTY);
    CHECK_EQ(SYS("rmdir", S("/a.txt")), -SEVMBCL_ENOTDIR);
    CHECK_EQ(SYS("unlink", S("/d")), -SEVMBCL_EISDIR);
    CHECK_EQ(SYS("unlink", S("/d/none")), ENOENT_);
    CHECK_EQ(SYS("rmdir", S("/")), -SEVMBCL_EBUSY);
    fd = SYS("opendir", S("/d")); /* a name that does not fit comes again */
    CHECK_EQ(SYS("read", fd, B), -SEVMBCL_EISDIR);
    dup = SYS("readdir", fd, M.buf, 1);
    CHECK(dup == 5 || dup == 6);
    CHECK_EQ(SYS("readdir", fd, B), dup);
    SYS("closedir", fd);

    /* Changes of names */
    CHECK_EQ(SYS("rename", S("/a.txt"), S("/d/c.txt")), 0);
    CHECK_STR(get("/d/c.txt"), "new");
    CHECK_EQ(SYS("stat", S("/a.txt"), M.buf), ENOENT_);
    CHECK_EQ(SYS("rename", S("/d/c.txt"), S("/d/b.txt")), 0);
    CHECK_STR(get("/d/b.txt"), "new");
    CHECK_EQ(SYS("rename", S("/none"), S("/d/b.txt")), ENOENT_);
    CHECK_EQ(SYS("rename", S("/d"), S("/")), -SEVMBCL_EBUSY);
    CHECK_EQ(SYS("rename", S("/d"), S("/e")), 0);
    CHECK_STR(list("/"), "e ");
    CHECK(SYS("rename", S("/e"), S("/e/f")) < 0); /* into itself */
    CHECK_STR(list("/e"), "b.txt zw\xC3\xB6lf ");

    /* Properties */
    times = bytes("\0\0\0\0\0\0\0\0\0\xCA\x9A\x3B\0\0\0\0", 16); /* 0 and 1 second */
    CHECK_EQ(SYS("utimens", S("/e/b.txt"), times), 0);
    CHECK_EQ(SYS("stat", S("/e/b.txt"), M.buf), 0);
    CHECK_EQ(WORD(48), 1000000000);
    CHECK_EQ(SYS("access", S("/e/b.txt"), 6), 0);
    CHECK_EQ(SYS("access", S("/e/none"), 0), ENOENT_);
    CHECK_EQ(SYS("chmod", S("/e/b.txt"), 0444), 0);
    CHECK_EQ(SYS("stat", S("/e/b.txt"), M.buf), 0);
    CHECK_EQ(MODE() & 0222, 0);
    CHECK_EQ(SYS("chmod", S("/e/b.txt"), 0644), 0);
    CHECK_EQ(SYS("symlink", S("/e"), S("/link")) < 0, 1);

    /* An open file survives its name */
    fd = SYS("open", S("/e/b.txt"), 0, 0);
    CHECK_EQ(SYS("unlink", S("/e/b.txt")), 0);
    CHECK_EQ(SYS("stat", S("/e/b.txt"), M.buf), ENOENT_);
    CHECK_EQ(SYS("read", fd, B), 3);
    CHECK_STR(text(3), "new");
    SYS("close", fd);

    /* The current directory, and paths that are not clean */
    CHECK_STR(text(SYS("getcwd", B)), "/");
    CHECK_EQ(SYS("chdir", S("/none")), ENOENT_);
    CHECK_EQ(SYS("chdir", S("/e/zw\xC3\xB6lf")), -SEVMBCL_ENOTDIR);
    CHECK_EQ(SYS("chdir", S("e")), 0);
    CHECK_STR(text(SYS("getcwd", B)), "/e");
    CHECK_STR(get("zw\xC3\xB6lf"), "12");
    CHECK_STR(get("./../../..//e/./zw\xC3\xB6lf"), "12");
    CHECK_STR(text(SYS("realpath", S("../e/"), B)), "/e");
    CHECK_EQ(SYS("realpath", S("x"), B), ENOENT_);
    CHECK_EQ(SYS("chdir", S("/")), 0);
    CHECK_EQ(SYS("unlink", S("/e/zw\xC3\xB6lf")), 0);
    CHECK_EQ(SYS("rmdir", S("/e")), 0);
    CHECK_STR(list("/"), "");
}

/* ---- Directories of the host --------------------------------------------------------------- */

static SEVMBcl_FileSystem* directory(const char* path, uint32_t flags)
{
    SEVMBcl_FileSystem* fs;
    if (SEVMBcl_NewDirectoryFileSystem(path, flags, &fs) < 0)
        abort();
    return fs;
}

static void one_mount(SEVMBcl_FileSystem* fs)
{
    SEVMBcl_Mount m;
    m.path = "/";
    m.fs = fs;
    begin(&m, 1);
}

static void test_directory(void)
{
    SEVMBcl_FileSystem* fs;
    pal_mkdir("box", 0777);
    fs = directory("box", 0);
    one_mount(fs);
    common();
    CHECK_EQ(put("/test", "hello"), 5);
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);
    fs = directory(".", 0);
    one_mount(fs);
    CHECK_STR(get("/box/test"), "hello"); /* where the host finds it */
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);
    CHECK_EQ(SEVMBcl_NewDirectoryFileSystem("none", 0, &fs), ENOENT_);
    CHECK_EQ(SEVMBcl_NewDirectoryFileSystem("box/test", 0, &fs), -SEVMBCL_ENOTDIR);
}

static void test_escape(void)
{
    pal_text here = { NULL, 0 };
    char target[4200];
    SEVMBcl_FileSystem *fs, *outside = directory(".", 0);
    int links;
    CHECK_EQ(SEVMBcl_WriteFile(outside, "/secret", "secret", 6), 6);
    pal_mkdir("box/sub", 0777);
    pal_mkdir("box/inside", 0777);
    pal_getcwd(&here);
    snprintf(target, sizeof target, "%s", here.p);
    links = pal_symlink("../secret", "box/up") == 0;
    if (links) {
        CHECK_EQ(pal_symlink(target, "box/absolute"), 0);
        CHECK_EQ(pal_symlink("..", "box/parent"), 0);
        CHECK_EQ(pal_symlink("../..", "box/sub/far"), 0);
        CHECK_EQ(pal_symlink("sub", "box/good"), 0);
        CHECK_EQ(pal_symlink("loop", "box/loop"), 0);
        CHECK_EQ(pal_symlink("made", "box/dangling"), 0);
    } else {
        printf("     this account cannot create symbolic links: only names are tested\n");
    }
    fs = directory("box", 0);
    one_mount(fs);
    CHECK_STR(get("/../secret"), "(cannot open)");
    CHECK_STR(get("../../secret"), "(cannot open)");
    CHECK_STR(get("/sub/../../secret"), "(cannot open)");
    CHECK_EQ(SYS("open", bytes("/a\0b", 4), 4, 0, 0), -SEVMBCL_EINVAL);
    if (links) {
        CHECK_STR(get("/up"), "(cannot open)");
        CHECK_STR(get("/parent/secret"), "(cannot open)");
        CHECK_STR(get("/sub/far/secret"), "(cannot open)");
        CHECK_STR(get("/absolute/secret"), "(cannot open)");
        CHECK_STR(get("/absolute"), "(cannot open)");
        CHECK_EQ(SYS("open", S("/loop"), 0, 0), -SEVMBCL_ELOOP);
        CHECK_EQ(put("/good/x", "x"), 1); /* links that stay inside work */
        CHECK_STR(get("/sub/x"), "x");
        CHECK_STR(get("/parent/good/x"), "x");
        CHECK_EQ(SYS("lstat", S("/good"), M.buf), 0);
        CHECK_EQ(MODE() & 0xF000, SEVMBCL_S_IFLNK);
        CHECK_EQ(SYS("stat", S("/good"), M.buf), 0);
        CHECK_EQ(MODE() & 0xF000, SEVMBCL_S_IFDIR);
        CHECK_STR(text(SYS("readlink", S("/good"), B)), "sub");
        CHECK_EQ(put("/dangling", "y"), 1);
        CHECK_STR(get("/made"), "y");
        CHECK(SYS("link", S("/up"), S("/copy")) < 0);
        CHECK_EQ(put("/up", "changed"), 7); /* a file of that name inside */
        CHECK_STR(get("/secret"), "changed");
        CHECK_EQ(SYS("unlink", S("/absolute")), 0); /* the link, not its target */
    }
    CHECK_EQ(SYS("symlink", S("/"), S("/new")), -SEVMBCL_EPERM);
    if (pal_os() == 1) {
        static const char* const names[] = { "/..\\secret", "/sub\\..\\..\\secret", "/C:", "/C:/Windows", "/test:stream",
                                             "/NUL", "/nul.txt", "/sub/COM1", "/lpt9.x", "/con .txt", "/test.", "/test ",
                                             "/COM\xC2\xB9", "/a?", "/a\x01" };
        size_t i;
        for (i = 0; i < sizeof names / sizeof names[0]; i++)
            CHECK_EQ(SYS("open", S(names[i]), SEVMBCL_RDWR | SEVMBCL_CREAT, 0666), -SEVMBCL_EINVAL);
        CHECK(put("/COMMON", "") == 0 && put("/com12", "") == 0 && put("/.x", "") == 0);
    } else {
        CHECK_EQ(SYS("open", S("/sub/null"), 0, 0), ENOENT_);
    }
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);
    {
        void* p = NULL;
        CHECK_EQ(SEVMBcl_ReadFile(outside, "/secret", &p), 6);
        CHECK_STR(p ? (const char*)p : "", "secret");
        SEVMBcl_FreeBytes(p);
    }
    SEVMBcl_FreeFileSystem(outside);
    free(here.p);
}

static void test_read_only(void)
{
    SEVMBcl_FileSystem* fs = directory("box", SEVMBCL_READ_ONLY);
    one_mount(fs);
    CHECK_STR(get("/test"), "hello");
    CHECK_EQ(put("/test", "x"), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("open", S("/test"), SEVMBCL_CREAT, 0), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("mkdir", S("/m"), 0777), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("rmdir", S("/sub")), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("unlink", S("/test")), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("rename", S("/test"), S("/t")), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("link", S("/test"), S("/t")), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("chmod", S("/test"), 0), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("utimens", S("/test"), bytes("0123456789abcdef", 16)), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("access", S("/test"), 2), -SEVMBCL_EROFS);
    CHECK_EQ(SYS("access", S("/test"), 4), 0);
    CHECK_STR(get("/test"), "hello");
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);
}

/* ---- Memory and mounts -------------------------------------------------------------------------- */

static void test_memory(void)
{
    SEVMBcl_FileSystem* fs;
    int64_t fd, i;
    CHECK_EQ(SEVMBcl_NewMemoryFileSystem(0, &fs), 0);
    one_mount(fs);
    common();
    fd = SYS("open", S("/big"), SEVMBCL_RDWR | SEVMBCL_CREAT, 0666);
    for (i = 0; i < 40; i++)
        CHECK_EQ(SYS("write", fd, B), 65536);
    CHECK_EQ(SYS("lseek", fd, 0, 1), 40 * 65536);
    SYS("unlink", S("/big")); /* and never closed */
    CHECK_EQ(put("/left", "for the next VM"), 15);
    CHECK_EQ(SYS("ftruncate", fd, INT64_MAX), -SEVMBCL_EFBIG);
    stop(&M);
    one_mount(fs);
    CHECK_STR(get("/left"), "for the next VM");
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);

    CHECK_EQ(SEVMBcl_NewMemoryFileSystem(10000, &fs), 0);
    one_mount(fs);
    fd = SYS("open", S("/f"), SEVMBCL_RDWR | SEVMBCL_CREAT, 0666);
    CHECK_EQ(SYS("write", fd, M.buf, 9000), 9000);
    CHECK_EQ(SYS("write", fd, M.buf, 1000), -SEVMBCL_ENOSPC);
    CHECK_EQ(SYS("write", fd, M.buf, 100), 100);
    CHECK_EQ(SYS("ftruncate", fd, INT64_MAX), -SEVMBCL_EFBIG);
    CHECK_EQ(SYS("ftruncate", fd, 0), 0); /* gives the space back */
    CHECK_EQ(SYS("pwrite", fd, M.buf, 9100, 0), 9100);
    SYS("close", fd);
    SYS("unlink", S("/f"));
    for (i = 1; i < 10000; i++) { /* empty files need space too */
        char name[16];
        snprintf(name, sizeof name, "/%d", (int)i);
        if (put(name, "") < 0)
            break;
    }
    CHECK(i > 10 && i < 200);
    stop(&M);
    SEVMBcl_FreeFileSystem(fs);
}

static void test_mounts(void)
{
    SEVMBcl_FileSystem *box, *a, *b;
    SEVMBcl_Mount m[4], bad;
    SEVMBcl_Config c;
    box = directory("box", 0);
    SEVMBcl_NewMemoryFileSystem(0, &a);
    SEVMBcl_NewMemoryFileSystem(0, &b);
    m[0].path = "/tmp", m[0].fs = a;
    m[1].path = "/", m[1].fs = box;
    m[2].path = "/sub", m[2].fs = b; /* hides the directory */
    m[3].path = "/sub/deep", m[3].fs = a;
    begin(m, 4);
    CHECK_EQ(put("/tmp/x", "tmp"), 3);
    CHECK_EQ(put("/tmpx", "root"), 4);
    CHECK_STR(get("/sub/deep/x"), "tmp");
    CHECK_STR(list("/sub"), "deep ");
    CHECK_STR(list("/tmp"), "x ");
    CHECK(strstr(list("/"), "sub test tmp tmpx ") != NULL);
    CHECK_EQ(SYS("rename", S("/tmp/x"), S("/x")), -SEVMBCL_EXDEV);
    CHECK_EQ(SYS("rename", S("/tmp/x"), S("/sub/deep/y")), 0); /* the same one */
    CHECK_EQ(SYS("rename", S("/tmp"), S("/y")), -SEVMBCL_EBUSY);
    CHECK_EQ(SYS("rmdir", S("/tmp")), -SEVMBCL_EBUSY);
    CHECK_EQ(SYS("stat", S("/tmp"), M.buf), 0);
    CHECK_EQ(MODE() & 0xF000, SEVMBCL_S_IFDIR);
    CHECK_EQ(SYS("chdir", S("/tmp")), 0);
    CHECK_STR(get("../tmpx"), "root");
    CHECK_STR(get("y"), "tmp");
    SYS("unlink", S("/tmpx"));
    stop(&M);

    begin(NULL, 0); /* no files at all */
    CHECK_EQ(SYS("open", S("/x"), SEVMBCL_WRONLY | SEVMBCL_CREAT, 0666), ENOENT_);
    CHECK_EQ(SYS("opendir", S("/")), ENOENT_);
    stop(&M);

    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.mounts = &bad;
    c.mount_count = 1;
    bad.fs = a;
    {
        static const char* const paths[] = { "", "tmp", "/tmp/", "//tmp", "/a/../b", "/.", NULL };
        size_t i;
        for (i = 0; i < sizeof paths / sizeof paths[0]; i++) {
            bad.path = paths[i];
            CHECK_EQ(start(&M, &c), SEVM_ERR_INVALID_ARGUMENT);
            CHECK(M.bcl == NULL);
            stop(&M);
        }
    }
    m[3].path = "/tmp";
    c.mounts = m;
    c.mount_count = 4;
    CHECK_EQ(start(&M, &c), SEVM_ERR_INVALID_ARGUMENT);
    stop(&M);
    SEVMBcl_FreeFileSystem(box);
    SEVMBcl_FreeFileSystem(a);
    SEVMBcl_FreeFileSystem(b);
}

/* ---- A file system of this host: it stores everything turned around in another one ---------------- */

typedef struct turned {
    const SEVMBcl_FileSystem* inner;
    int open_files;
    int64_t next_result; /* not 0: what the next read gives */
} turned;
typedef struct turned_file {
    turned* fs;
    SEVMBcl_File inner;
} turned_file;

static int64_t turned_read(void* user, void* p, size_t n)
{
    turned_file* f = (turned_file*)user;
    int64_t r = f->inner.ops->read(f->inner.data, p, n), i;
    for (i = 0; i < r; i++)
        ((uint8_t*)p)[i] = (uint8_t)~((uint8_t*)p)[i];
    if (f->fs->next_result) {
        r = f->fs->next_result;
        f->fs->next_result = 0;
    }
    return r;
}
static int64_t turned_write(void* user, const void* p, size_t n)
{
    turned_file* f = (turned_file*)user;
    uint8_t part[7]; /* so it writes less than asked for */
    size_t i, count = n < sizeof part ? n : sizeof part;
    for (i = 0; i < count; i++)
        part[i] = (uint8_t)~((const uint8_t*)p)[i];
    return f->inner.ops->write(f->inner.data, part, count);
}
static int64_t turned_seek(void* user, int64_t offset, int32_t whence)
{
    turned_file* f = (turned_file*)user;
    return f->inner.ops->seek(f->inner.data, offset, whence);
}
static int64_t turned_close(void* user)
{
    turned_file* f = (turned_file*)user;
    f->inner.ops->close(f->inner.data);
    f->fs->open_files--;
    free(f);
    return -SEVMBCL_ENOSPC; /* as if the last bytes did not fit */
}
static const SEVMBcl_FileOps turned_ops = { sizeof(SEVMBcl_FileOps), 0, turned_read, turned_write, turned_seek, NULL,
                                            NULL, NULL, NULL, NULL, NULL, turned_close };

static int64_t turned_open(void* user, const char* path, uint32_t flags, uint32_t mode, SEVMBcl_File* out)
{
    turned* fs = (turned*)user;
    turned_file* f;
    int64_t r;
    if (!strcmp(path, "/fatal"))
        return SEVMBCL_FATAL;
    if (!strcmp(path, "/nothing"))
        return 0; /* a bug: no file */
    if (!strcmp(path, "/strange"))
        return -123456;
    f = (turned_file*)calloc(1, sizeof *f);
    if (!f)
        return -SEVMBCL_ENOMEM;
    f->fs = fs;
    r = fs->inner->open(fs->inner->user, path, flags, mode, &f->inner);
    if (r < 0) {
        free(f);
        return r;
    }
    fs->open_files++;
    out->ops = &turned_ops;
    out->data = f;
    return 0;
}

static void test_custom(void)
{
    SEVMBcl_FileSystem* memory;
    SEVMBcl_FileSystem table;
    turned fs;
    int64_t fd, fd2;
    void* p = NULL;
    SEVMBcl_NewMemoryFileSystem(0, &memory);
    memset(&fs, 0, sizeof fs);
    memset(&table, 0, sizeof table);
    fs.inner = memory;
    table.struct_size = sizeof table;
    table.user = &fs;
    table.open = turned_open;
    CHECK_EQ(SEVMBcl_WriteFile(&table, "/f", "0123456789", 10), -SEVMBCL_ENOSPC); /* the result of close */
    CHECK_EQ(SEVMBcl_ReadFile(memory, "/f", &p), 10);
    CHECK(p && ((uint8_t*)p)[1] == (uint8_t)~'1');
    SEVMBcl_FreeBytes(p);

    one_mount(&table);
    CHECK_STR(get("/f"), "0123456789");
    fd = SYS("open", S("/f"), SEVMBCL_RDWR, 0);
    CHECK_EQ(SYS("lseek", fd, 3, 0), 3);
    CHECK_EQ(SYS("pread", fd, B, 8), 2); /* made of seek and read */
    CHECK_STR(text(2), "89");
    CHECK_EQ(SYS("pwrite", fd, S("abcdefgh"), 0), 7);
    CHECK_EQ(SYS("lseek", fd, 0, 1), 3);
    CHECK_EQ(SYS("read", fd, B), 7);
    CHECK_STR(text(7), "defg789");
    CHECK_EQ(SYS("fsync", fd), 0);
    CHECK_EQ(SYS("ftruncate", fd, 1), -SEVMBCL_EINVAL);
    CHECK_EQ(SYS("fstat", fd, M.buf), -SEVMBCL_EOPNOTSUPP);
    SEVM_SetMemValue_uint32(M.cpu, M.buf, (uint32_t)fd);
    SEVM_SetMemValue_uint32(M.cpu, M.buf + 4, 5);
    CHECK_EQ(SYS("poll", M.buf, 1, -1), 1);
    CHECK_EQ(SEVM_GetMemValue_uint16(M.cpu, M.buf + 6), 5);
    fs.next_result = 100000; /* more than asked for */
    CHECK_EQ(SYS("read", fd, B), -SEVMBCL_EIO);
    fs.next_result = -5000;
    CHECK_EQ(SYS("read", fd, B), -SEVMBCL_EIO);
    fs.next_result = -77;
    CHECK_EQ(SYS("read", fd, B), -77);
    fs.next_result = SEVMBCL_FATAL;
    CHECK_EQ(SYS("read", fd, B), TRAPPED);
    CHECK(strstr(SEVM_GetLastErrorCPU(M.cpu), "a file function of the host failed") != NULL);
    fd2 = SYS("dup", fd);
    CHECK_EQ(SYS("close", fd), 0);
    CHECK_EQ(SYS("close", fd2), -SEVMBCL_ENOSPC);
    CHECK_EQ(SYS("close", fd2), -SEVMBCL_EBADF);

    CHECK_EQ(SYS("open", S("/fatal"), 0, 0), TRAPPED);
    CHECK_EQ(SYS("open", S("/nothing"), 0, 0), TRAPPED);
    CHECK_EQ(SYS("open", S("/strange"), 0, 0), -SEVMBCL_EIO);
    CHECK_EQ(SYS("stat", S("/f"), M.buf), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("access", S("/f"), 0), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("opendir", S("/")), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("mkdir", S("/m"), 0), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("rename", S("/f"), S("/g")), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("chdir", S("/f")), -SEVMBCL_ENOSYS);
    SYS("open", S("/f"), 0, 0); /* left open */
    CHECK_EQ(fs.open_files, 1);
    stop(&M);
    CHECK_EQ(fs.open_files, 0);
    SEVMBcl_FreeFileSystem(memory);
}

/* ---- Everything else that a program gets ------------------------------------------------------------ */

typedef struct console {
    char out[100];
    size_t n;
    int closed;
} console;
static int64_t console_write(void* user, const void* p, size_t n)
{
    console* c = (console*)user;
    if (n > sizeof c->out - c->n)
        return -SEVMBCL_ENOSPC;
    memcpy(c->out + c->n, p, n);
    c->n += n;
    return (int64_t)n;
}
static int64_t console_close(void* user)
{
    ((console*)user)->closed++;
    return 0;
}

static void test_program_data(void)
{
    static const SEVMBcl_FileOps ops = { sizeof ops, 0, NULL, console_write, NULL, NULL, NULL, NULL, NULL, NULL, NULL, console_close };
    static const char* const args[] = { "one", "zw\xC3\xB6", NULL };
    static const char* const env[] = { "A=1", "B=x=y", NULL };
    static const char* const bad_env[] = { "A", NULL };
    console con;
    SEVMBcl_Config c;
    pal_text before = { NULL, 0 }, after = { NULL, 0 };
    SEVMBcl_FileSystem* memory;
    SEVMBcl_Mount m;
    SEVMBcl_NewMemoryFileSystem(0, &memory);
    memory->mkdir(memory->user, "/home", 0755);
    m.path = "/", m.fs = memory;
    memset(&con, 0, sizeof con);
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.args = args;
    c.env = env;
    c.mounts = &m;
    c.mount_count = 1;
    c.directory = "/home";
    c.stdio[1].ops = &ops;
    c.stdio[1].data = &con;
    pal_getcwd(&before);
    CHECK_EQ(start(&M, &c), SEVM_OK);
    CHECK_EQ(SYS("write", 1, S("hello ")), 6);
    CHECK_EQ(SYS("write", 1, S("world")), 5);
    CHECK_STR(con.out, "hello world");
    CHECK_EQ(SYS("write", 2, S("x")), -SEVMBCL_EBADF);
    CHECK_EQ(SYS("read", 0, B), -SEVMBCL_EBADF);
    CHECK_EQ(SYS("read", 1, B), -SEVMBCL_EBADF);
    CHECK_EQ(SYS("lseek", 1, 0, 0), -SEVMBCL_ESPIPE);
    CHECK_EQ(SYS0("args_count"), 2);
    CHECK_STR(text(SYS("arg_get", 1, B)), "zw\xC3\xB6");
    CHECK_EQ(SYS("arg_get", 2, B), -SEVMBCL_EINVAL);

    CHECK_EQ(SYS0("env_count"), 2);
    CHECK_STR(text(SYS("getenv", S("B"), B)), "x=y");
    CHECK_EQ(SYS("getenv", S("PATH"), B), ENOENT_);
    CHECK_EQ(SYS("setenv", S("PATH"), S("mine")), 0);
    CHECK_EQ(SYS("setenv", S("A"), S("2")), 0);
    CHECK_EQ(SYS("unsetenv", S("B")), 0);
    CHECK_EQ(SYS("unsetenv", S("B")), 0);
    CHECK_STR(text(SYS("getenv", S("PATH"), B)), "mine");
    CHECK_EQ(SYS0("env_count"), 2);
    CHECK_STR(text(SYS("env_get", 0, B)), "A=2");
    CHECK_STR(text(SYS("env_get", 1, B)), "PATH=mine");

    CHECK_STR(text(SYS("getcwd", B)), "/home");
    CHECK_EQ(SYS("chdir", S("/")), 0);
    pal_getcwd(&after);
    CHECK_STR(after.p, before.p);
    CHECK_EQ(SYS("umask", 077), 022);
    CHECK_EQ(SYS("umask", 022), 077);
    CHECK_EQ(SYS("clock", 0, M.buf), 0);
    CHECK(strstr(text(SYS("version", B)), "sevm-bcl ") != NULL);
    CHECK_EQ(SYS0("getpid"), pal_getpid());

    /* What this host did not allow */
    CHECK_EQ(SYS("pipe", M.buf), -SEVMBCL_ENOSYS);
    CHECK_EQ(SYS("socket", 2, 1, 0), TRAPPED);
    CHECK_EQ(SYS("tls_open", S("example.test"), 0), TRAPPED);
    CHECK_EQ(SYS("spawn", M.buf), TRAPPED);
    CHECK_EQ(SYS0("thread_self"), TRAPPED);
    CHECK(strstr(SEVM_GetLastErrorCPU(M.cpu), "unknown syscall") != NULL);
    CHECK_EQ(SYS("exit", 42), 42);
    CHECK_EQ(SYS0("args_count"), 2); /* the CPU can go on */
    CHECK_EQ(con.closed, 0);
    stop(&M);
    CHECK_EQ(con.closed, 1);

    c.env = bad_env; /* a failure closes the files too */
    CHECK_EQ(start(&M, &c), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(con.closed, 2);
    stop(&M);
    c.env = NULL;
    c.flags = 0x80000000u;
    CHECK_EQ(start(&M, &c), SEVM_ERR_INVALID_ARGUMENT);
    stop(&M);
    c.flags = SEVMBCL_INHERIT_STDIO | SEVMBCL_NET | SEVMBCL_PROCESS;
    CHECK_EQ(start(&M, &c), SEVM_OK);
    CHECK_EQ(SYS("write", 2, S("     (from the guest)\n")), 22);
    CHECK_EQ(SYS("write", 1, S("+")), 1); /* still the one of the host */
    CHECK(SYS("socket", 2, 1, 0) > 2);
    {
        int64_t t = SYS("tls_open", S("example.test"), 0); /* stop() frees it */
        CHECK(t > 0 ? SYS("tls_handshake", t) == -11 /* EAGAIN */ : t == -SEVMBCL_ENOSYS);
    }
    CHECK_EQ(SYS("pipe", M.buf), 0);
    { /* writing to a closed pipe must not end this process */
        int32_t r = SEVM_GetMemValue_int32(M.cpu, M.buf), w = SEVM_GetMemValue_int32(M.cpu, M.buf + 4);
        CHECK_EQ(SYS("close", r), 0);
        CHECK_EQ(SYS("write", w, S("x")), -SEVMBCL_EPIPE);
    }
    stop(&M);
    c.struct_size = 8;
    CHECK_EQ(start(&M, &c), SEVM_ERR_INVALID_ARGUMENT);
    stop(&M);
    CHECK_EQ(start(&M, NULL), SEVM_OK); /* all defaults */
    CHECK_EQ(SYS0("args_count"), 0);
    CHECK_EQ(SYS0("env_count"), 0);
    stop(&M);
    SEVMBcl_Free(NULL);
    CHECK_EQ(SEVMBcl_GetAbiVersion(), SEVMBCL_ABI_VERSION);
    SEVMBcl_FreeFileSystem(memory);
    free(before.p);
    free(after.p);
}

/* Several VMs at once with the same files. */
typedef struct worker {
    SEVMBcl_FileSystem* fs[2];
    pal_mutex* lock;
    pal_cond* changed;
    int number, running, failures;
} worker;

static void work(void* arg)
{
    worker* w = (worker*)arg;
    char own[32], content[32];
    int i, k, bad = 0, number;
    pal_mutex_lock(w->lock);
    number = w->number++;
    pal_mutex_unlock(w->lock);
    snprintf(own, sizeof own, "/own%d", number);
    for (i = 0; i < 100; i++) {
        for (k = 0; k < 2; k++) {
            SEVMBcl_FileSystem* fs = w->fs[k];
            void* p = NULL;
            int n = snprintf(content, sizeof content, "%d", i);
            bad += SEVMBcl_WriteFile(fs, own, content, (size_t)n) != n;
            bad += fs->rename(fs->user, own, "/shared") < 0 && pal_os() != 1; /* Windows: someone may have it open */
            if (SEVMBcl_ReadFile(fs, "/shared", &p) > 3)
                bad++;
            SEVMBcl_FreeBytes(p);
        }
    }
    pal_mutex_lock(w->lock);
    w->failures += bad;
    w->running--;
    pal_cond_signal(w->changed);
    pal_mutex_unlock(w->lock);
}

static void test_threads(void)
{
    worker w;
    int i;
    memset(&w, 0, sizeof w);
    pal_mkdir("shared", 0777);
    w.fs[0] = directory("shared", 0);
    SEVMBcl_NewMemoryFileSystem(0, &w.fs[1]);
    w.lock = pal_mutex_new();
    w.changed = pal_cond_new();
    w.running = 4;
    for (i = 0; i < 4; i++)
        if (pal_thread_start(work, &w) < 0)
            abort();
    pal_mutex_lock(w.lock);
    while (w.running)
        pal_cond_wait(w.changed, w.lock);
    pal_mutex_unlock(w.lock);
    CHECK_EQ(w.failures, 0);
    pal_cond_free(w.changed);
    pal_mutex_free(w.lock);
    SEVMBcl_FreeFileSystem(w.fs[0]);
    SEVMBcl_FreeFileSystem(w.fs[1]);
}

#ifndef SEVM_NO_SCHEDULER
/* What SEVMBCL_EMULATED_THREADS adds. tests/vm/test_sched.c and the programs of sevm-urt test the threads. */
static void test_emulated_threads(void)
{
    SEVMBcl_Config c;
    int64_t before, m;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    CHECK_EQ(start(&M, &c), SEVM_OK);
    CHECK_EQ(SYS0("thread_self"), TRAPPED);
    CHECK_EQ(SYS0("threads"), 0);
    CHECK_EQ(SYS("sleep", 0), 0);
    stop(&M);
    c.flags = SEVMBCL_EMULATED_THREADS;
    CHECK_EQ(start(&M, &c), SEVM_OK);
    CHECK_EQ(SYS0("thread_self"), 1);
    CHECK_EQ(SYS0("threads"), 2);
    CHECK_EQ(SYS("clock", 1, M.buf), 0);
    before = SEVM_GetMemValue_int64(M.cpu, M.buf);
    CHECK_EQ(SYS("sleep", 30000000), 0);
    CHECK_EQ(SYS("clock", 1, M.buf), 0);
    CHECK(SEVM_GetMemValue_int64(M.cpu, M.buf) - before >= 30000000);
    m = SYS("mutex_create", 0);
    CHECK(m > 1);
    CHECK_EQ(SYS("mutex_timedlock", m, 5), 0);
    CHECK_EQ(SYS("mutex_unlock", m), 0);
    CHECK_EQ(SYS("exit", 9), 9);
    CHECK_EQ(SYS0("thread_self"), 1); /* the VM still works */
    stop(&M);
}
#endif

int main(void)
{
    RUN(test_directory);
    RUN(test_escape);
    RUN(test_read_only);
    RUN(test_memory);
    RUN(test_mounts);
    RUN(test_custom);
    RUN(test_program_data);
    RUN(test_threads);
#ifndef SEVM_NO_SCHEDULER
    RUN(test_emulated_threads);
#endif
    return TEST_RESULT();
}
