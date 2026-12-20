/* Namespaces core, io and fs, with real files in the current directory. */
#include "urt_test.h"

#include <time.h>

#define IS_WINDOWS (pal_os() == 1)
static uint64_t buf; /* 64 KiB */
#define B buf, 65536

static void test_core(void)
{
    CHECK_EQ(SYS0("core.abi_version"), 1);
    CHECK_EQ(SYS0("core.args_count"), 2);
    CHECK_EQ(SYS("core.arg_get", 1, B), 4);
    CHECK_STR(host(buf, 4), "zw\xC3\xB6");
    CHECK_EQ(SYS("core.arg_get", 1, buf, 3), 4); /* too short: nothing is written */
    CHECK_EQ(SYS("core.arg_get", 0, 0, 0), 3);
    CHECK_EQ(SYS("core.arg_get", 2, B), -U_EINVAL);
}

static void test_transfer(void)
{
    uint8_t all[256];
    int64_t fd, fd2, i;
    for (i = 0; i < 256; i++)
        all[i] = (uint8_t)i;
    CHECK_EQ(SYS("fs.open", S("none"), 0, 0), -U_ENOENT);
    fd = SYS("fs.open", S("a.bin"), U_RDWR | U_CREAT | U_TRUNC, 0644);
    CHECK(fd >= 3);
    CHECK_EQ(SYS("io.write", fd, bytes(all, 256), 256), 256);
    CHECK_EQ(SYS("io.lseek", fd, 0, 1), 256);
    CHECK_EQ(SYS("io.lseek", fd, (uint64_t)-6, 2), 250);
    CHECK_EQ(SYS("io.read", fd, B), 6);
    CHECK(!memcmp(host(buf, 6), all + 250, 6));
    CHECK_EQ(SYS("io.read", fd, B), 0);
    CHECK_EQ(SYS("io.pread", fd, buf, 10, 100), 10);
    CHECK(!memcmp(host(buf, 10), all + 100, 10));
    CHECK_EQ(SYS("io.pread", fd, buf, 10, 1000), 0);
    CHECK_EQ(SYS("io.pwrite", fd, S("xyz"), 1), 3);
    CHECK_EQ(SYS("io.pwrite", fd, S("xyz"), (uint64_t)-1), -U_EINVAL);
    CHECK_EQ(SYS("io.lseek", fd, 0, 1), 256); /* positioned transfers leave it alone */
    CHECK_EQ(SYS("io.lseek", fd, (uint64_t)-1, 0), -U_EINVAL);
    CHECK_EQ(SYS("io.lseek", fd, 0, 3), -U_EINVAL);
    CHECK_EQ(SYS("io.ftruncate", fd, 4), 0);
    CHECK_EQ(SYS("io.pread", fd, B, 0), 4);
    CHECK_STR(host(buf + 1, 3), "xyz");
    CHECK_EQ(SYS("io.ftruncate", fd, 1000), 0);
    CHECK_EQ(SYS("io.lseek", fd, 0, 2), 1000);
    CHECK_EQ(SYS("io.ftruncate", fd, (uint64_t)-1), -U_EINVAL);
    CHECK_EQ(SYS("io.fsync", fd), 0);
    CHECK_EQ(SYS("io.isatty", fd), 0);
    CHECK_EQ(SYS("io.write", fd, 0, 0), 0);

    /* dup shares the position; descriptors are the lowest free numbers */
    fd2 = SYS("io.dup", fd);
    CHECK_EQ(fd2, fd + 1);
    CHECK_EQ(SYS("io.lseek", fd, 7, 0), 7);
    CHECK_EQ(SYS("io.lseek", fd2, 0, 1), 7);
    CHECK_EQ(SYS("io.close", fd), 0);
    CHECK_EQ(SYS("io.close", fd), -U_EBADF);
    CHECK_EQ(SYS("io.read", fd, B), -U_EBADF);
    CHECK_EQ(SYS("io.write", fd, buf, 1), -U_EBADF);
    CHECK_EQ(SYS("io.read", 1u << 30, B), -U_EBADF);
    CHECK_EQ(SYS("io.read", (uint64_t)-1, B), -U_EBADF);
    CHECK_EQ(SYS("io.dup", fd), -U_EBADF);
    CHECK_EQ(SYS("io.dup2", fd2, 40), 40);
    CHECK_EQ(SYS("io.dup2", 40, 40), 40);
    CHECK_EQ(SYS("io.lseek", 40, 0, 1), 7);
    CHECK_EQ(SYS("io.dup2", fd, 41), -U_EBADF);
    CHECK_EQ(SYS("io.dup2", 40, 1u << 20), -U_EBADF);
    CHECK_EQ(SYS("io.close", 40), 0);
    CHECK_EQ(SYS("io.close", fd2), 0);
}

static void test_open_flags(void)
{
    int64_t fd;
    CHECK_EQ(SYS("fs.open", S("a.bin"), U_WRONLY | U_CREAT | U_EXCL, 0644), -U_EEXIST);
    CHECK_EQ(SYS("fs.open", S("a.bin"), 3, 0), -U_EINVAL);
    CHECK_EQ(SYS("fs.open", S("a.bin"), U_TRUNC, 0), -U_EINVAL);
    CHECK_EQ(SYS("fs.open", S("a.bin"), 0x100000, 0), -U_EINVAL);
    CHECK_EQ(SYS("fs.open", bytes("a\0b", 3), 3, 0, 0), -U_EINVAL);
    CHECK_EQ(SYS("fs.open", S(""), 0, 0), -U_ENOENT);
    CHECK_EQ(SYS("fs.open", S("."), 0, 0), -U_EISDIR);
    CHECK_EQ(SYS("fs.open", S("a.bin/x"), 0, 0), IS_WINDOWS ? -U_ENOENT : -U_ENOTDIR);
    fd = SYS("fs.open", S("log"), U_WRONLY | U_CREAT | U_APPEND, 0644);
    CHECK_EQ(SYS("io.read", fd, B), -U_EBADF);
    CHECK_EQ(SYS("io.write", fd, S("one")), 3);
    CHECK_EQ(SYS("io.lseek", fd, 0, 0), 0);
    CHECK_EQ(SYS("io.write", fd, S("two")), 3); /* always at the end */
    CHECK_EQ(SYS("io.lseek", fd, 0, 1), 6);
    CHECK_EQ(SYS("io.close", fd), 0);
    fd = SYS("fs.open", S("log"), 0, 0);
    CHECK_EQ(SYS("io.write", fd, buf, 1), -U_EBADF);
    CHECK_EQ(SYS("io.read", fd, B), 6);
    CHECK_STR(host(buf, 6), "onetwo");
    CHECK_EQ(SYS("io.close", fd), 0);
}

static void test_pipe(void)
{
    uint64_t fds = mem(8);
    int64_t r, w;
    CHECK_EQ(SYS("io.pipe", fds), 0);
    r = I32(fds);
    w = I32(fds + 4);
    CHECK_EQ(SYS("io.write", w, S("data")), 4);
    CHECK_EQ(SYS("io.read", r, buf, 3), 3);
    CHECK_EQ(SYS("io.read", r, B), 1);
    CHECK_EQ(SYS("io.lseek", r, 0, 1), -U_ESPIPE);
    CHECK_EQ(SYS("io.set_nonblock", r, 1), 0);
    CHECK_EQ(SYS("io.read", r, B), -U_EAGAIN);
    CHECK_EQ(SYS("io.set_nonblock", r, 0), 0);
    CHECK_EQ(SYS("io.close", w), 0);
    CHECK_EQ(SYS("io.read", r, B), 0); /* end of the stream */
    CHECK_EQ(SYS("io.close", r), 0);
    CHECK_EQ(SYS("io.pipe", fds), 0);
    CHECK_EQ(SYS("io.close", I32(fds)), 0);
    CHECK_EQ(SYS("io.write", I32(fds + 4), S("x")), -U_EPIPE);
    CHECK_EQ(SYS("io.set_nonblock", I32(fds + 4), 1), 0);
    CHECK_EQ(SYS("io.close", I32(fds + 4)), 0);
    CHECK_EQ(SYS("io.pipe", fds), 0);
    CHECK_EQ(SYS("io.set_nonblock", I32(fds + 4), 1), 0);
    { /* a full pipe: short writes, then EAGAIN */
        int64_t n, total = 0;
        while ((n = SYS("io.write", I32(fds + 4), B)) > 0 && total < 100000000)
            total += n;
        CHECK_EQ(n, -U_EAGAIN);
        CHECK(total > 0);
    }
    SYS("io.close", I32(fds));
    SYS("io.close", I32(fds + 4));
}

static void test_stat(void)
{
    uint64_t st = mem(64);
    int64_t fd, now = (int64_t)time(NULL);
    uint32_t mode;
    CHECK_EQ(SYS("fs.stat", S("log"), st), 0);
    mode = (uint32_t)I32(st + 16);
    CHECK_EQ(mode & 0xF000, U_REG);
    CHECK(mode & 0200);
    CHECK_EQ(I32(st + 20), 1);
    CHECK_EQ(I64(st + 32), 6);
    CHECK(I64(st + 48) / 1000000000 >= now - 60 && I64(st + 48) / 1000000000 <= now + 5);
    CHECK(I64(st + 56) / 1000000000 >= now - 60);
    CHECK_EQ(SYS("fs.utimens", S("log"), bytes("\0\xCA\x9A\x3B\0\0\0\0\0\x94\x35\x77\0\0\0\0", 16)), 0);
    CHECK_EQ(SYS("fs.stat", S("log"), st), 0);
    CHECK_EQ(I64(st + 40), 1000000000);
    CHECK_EQ(I64(st + 48), 2000000000);
    CHECK_EQ(SYS("fs.stat", S("."), st), 0);
    CHECK_EQ(I32(st + 16) & 0xF000, U_DIR);
    CHECK_EQ(SYS("fs.stat", S("none"), st), -U_ENOENT);
    fd = SYS("fs.open", S("log"), 0, 0);
    CHECK_EQ(SYS("fs.fstat", fd, st), 0);
    CHECK_EQ(I64(st + 32), 6);
    CHECK_EQ(SYS("io.close", fd), 0);
    CHECK_EQ(SYS("fs.fstat", fd, st), -U_EBADF);
    CHECK_EQ(SYS("io.pipe", buf), 0);
    CHECK_EQ(SYS("fs.fstat", I32(buf), st), 0);
    CHECK_EQ(I32(st + 16) & 0xF000, U_FIFO);
    SYS("io.close", I32(buf));
    SYS("io.close", I32(buf + 4));

    CHECK_EQ(SYS("fs.access", S("log"), 6), 0);
    CHECK_EQ(SYS("fs.access", S("log"), 1), -U_EACCES);
    CHECK_EQ(SYS("fs.access", S("none"), 0), -U_ENOENT);
    CHECK_EQ(SYS("fs.access", S("log"), 8), -U_EINVAL);
    CHECK_EQ(SYS("fs.chmod", S("log"), 0444), 0);
    CHECK_EQ(SYS("fs.stat", S("log"), st), 0);
    CHECK_EQ(I32(st + 16) & 0777, 0444);
    CHECK_EQ(SYS("fs.chmod", S("log"), 0644), 0);
    if (IS_WINDOWS) {
        CHECK_EQ(SYS("fs.umask", 022), -U_ENOSYS);
        CHECK_EQ(SYS("fs.chown", S("log"), 0, 0), -U_ENOSYS);
    } else {
        int64_t old = SYS("fs.umask", 077);
        CHECK_EQ(SYS("fs.umask", (uint64_t)old), 077);
        CHECK_EQ(SYS("fs.chown", S("log"), SYS0("process.getuid"), SYS0("process.getgid")), 0);
    }
}

static int has_entry(int64_t dir, const char* name, int* count)
{
    int64_t n;
    int found = 0;
    *count = 0;
    while ((n = SYS("fs.readdir", dir, B)) > 0) {
        found |= !strcmp(host(buf, n), name);
        ++*count;
    }
    CHECK_EQ(n, 0);
    return found;
}

static void test_tree(void)
{
    static const char name[] = "d/\xC3\xA4 \xE6\x97\xA5\xE6\x9C\xAC \xF0\x9F\x98\x80.txt";
    uint64_t st = mem(64);
    int64_t fd, dir, n;
    int count;
    CHECK_EQ(SYS("fs.mkdir", S("d"), 0755), 0);
    CHECK_EQ(SYS("fs.mkdir", S("d"), 0755), -U_EEXIST);
    CHECK_EQ(SYS("fs.mkdir", S("x/y"), 0755), -U_ENOENT);
    fd = SYS("fs.open", S(name), U_WRONLY | U_CREAT, 0644);
    CHECK(fd > 0);
    CHECK_EQ(SYS("io.write", fd, S("123")), 3);
    CHECK_EQ(SYS("io.close", fd), 0);
    dir = SYS("fs.opendir", S("d"));
    CHECK(dir > 0);
    CHECK_EQ(SYS("io.read", dir, B), -U_EISDIR);
    n = SYS("fs.readdir", dir, buf, 2); /* too short, so it comes again */
    CHECK_EQ(n, (int64_t)strlen(name + 2));
    CHECK(has_entry(dir, name + 2, &count));
    CHECK_EQ(count, 1);
    CHECK_EQ(SYS("fs.closedir", dir), 0);
    CHECK_EQ(SYS("fs.closedir", dir), -U_EBADF);
    CHECK_EQ(SYS("fs.opendir", S("log")), -U_ENOTDIR);
    CHECK_EQ(SYS("fs.readdir", 0, B), -U_ENOTDIR);
    CHECK_EQ(SYS("fs.rmdir", S("d")), -U_ENOTEMPTY);
    CHECK_EQ(SYS("fs.rmdir", S("log")), -U_ENOTDIR);
    CHECK(SYS("fs.unlink", S("d")) < 0);

    CHECK_EQ(SYS("fs.link", S(name), S("hard")), 0);
    CHECK_EQ(SYS("fs.link", S(name), S("hard")), -U_EEXIST);
    CHECK_EQ(SYS("fs.stat", S("hard"), st), 0);
    CHECK_EQ(I32(st + 20), 2);
    CHECK_EQ(SYS("fs.rename", S("log"), S("hard")), 0); /* replaces */
    CHECK_EQ(SYS("fs.stat", S("hard"), st), 0);
    CHECK_EQ(I64(st + 32), 6);
    CHECK_EQ(SYS("fs.stat", S("log"), st), -U_ENOENT);
    CHECK_EQ(SYS("fs.rename", S("log"), S("hard")), -U_ENOENT);

    /* An open file can be removed and goes on working. */
    fd = SYS("fs.open", S(name), U_RDWR, 0);
    CHECK_EQ(SYS("fs.unlink", S(name)), 0);
    CHECK_EQ(SYS("fs.stat", S(name), st), -U_ENOENT);
    CHECK_EQ(SYS("io.read", fd, B), 3);
    CHECK_EQ(SYS("io.close", fd), 0);
    CHECK_EQ(SYS("fs.unlink", S(name)), -U_ENOENT);
    CHECK_EQ(SYS("fs.rmdir", S("d")), 0);

    CHECK(SYS("process.getcwd", B) > 0);
    n = SYS("fs.realpath", S("./hard"), B);
    CHECK(n > 6 && !strcmp(host(buf, n) + n - 4, "hard"));
    CHECK_EQ(SYS("fs.realpath", S("none"), B), -U_ENOENT);
    CHECK_EQ(SYS("fs.unlink", S("hard")), 0);
}

static void test_symlink(void)
{
    uint64_t st = mem(64);
    int64_t n, fd = SYS("fs.open", S("target"), U_WRONLY | U_CREAT, 0644);
    SYS("io.write", fd, S("12345"));
    SYS("io.close", fd);
    n = SYS("fs.symlink", S("target"), S("sym"));
    if (n == -U_EPERM) {
        printf("SKIPPED symlinks: Windows does not allow this user to create them\n");
        CHECK_EQ(SYS("fs.unlink", S("target")), 0);
        return;
    }
    CHECK_EQ(n, 0);
    CHECK_EQ(SYS("fs.readlink", S("sym"), B), 6);
    CHECK_STR(host(buf, 6), "target");
    CHECK_EQ(SYS("fs.readlink", S("target"), B), -U_EINVAL);
    CHECK_EQ(SYS("fs.lstat", S("sym"), st), 0);
    CHECK_EQ(I32(st + 16) & 0xF000, U_LNK);
    CHECK_EQ(I64(st + 32), 6);
    CHECK_EQ(SYS("fs.stat", S("sym"), st), 0);
    CHECK_EQ(I64(st + 32), 5);
    CHECK_EQ(SYS("fs.unlink", S("target")), 0);
    CHECK_EQ(SYS("fs.stat", S("sym"), st), -U_ENOENT);
    CHECK_EQ(SYS("fs.unlink", S("sym")), 0);
    CHECK_EQ(SYS("fs.mkdir", S("dir"), 0755), 0);
    CHECK_EQ(SYS("fs.symlink", S("dir"), S("sym")), 0);
    fd = SYS("fs.opendir", S("sym"));
    CHECK(fd > 0);
    SYS("fs.closedir", fd);
    CHECK_EQ(SYS("fs.unlink", S("sym")), 0);
    CHECK_EQ(SYS("fs.rmdir", S("dir")), 0);
}

/* Longer than MAX_PATH, the old limit of Windows. */
static void test_long_path(void)
{
    char path[600];
    size_t ends[4], i, n = 0;
    uint64_t st = mem(64);
    int64_t fd;
    for (i = 0; i < 4; i++) {
        if (i)
            path[n++] = '/';
        memset(path + n, 'a' + (int)i, 120);
        n += 120;
        path[n] = 0;
        ends[i] = n;
        CHECK_EQ(SYS("fs.mkdir", S(path), 0755), 0);
    }
    strcpy(path + n, "/f");
    fd = SYS("fs.open", S(path), U_WRONLY | U_CREAT, 0644);
    CHECK(fd > 0);
    SYS("io.close", fd);
    CHECK_EQ(SYS("fs.stat", S(path), st), 0);
    CHECK(SYS("fs.realpath", S(path), B) > 480);
    path[n] = 0;
    fd = SYS("fs.opendir", S(path));
    CHECK_EQ(SYS("fs.readdir", fd, B), 1);
    SYS("fs.closedir", fd);
    strcpy(path + n, "/f");
    CHECK_EQ(SYS("fs.unlink", S(path)), 0);
    for (i = 4; i-- > 0;) {
        path[ends[i]] = 0;
        CHECK_EQ(SYS("fs.rmdir", S(path)), 0);
    }
}

int main(void)
{
    if (pal_init() < 0)
        return 2;
    start_urt();
    buf = mem(65536);
    RUN(test_core);
    RUN(test_transfer);
    RUN(test_open_flags);
    RUN(test_pipe);
    RUN(test_stat);
    RUN(test_tree);
    RUN(test_symlink);
    RUN(test_long_path);
    stop_urt();
    return TEST_RESULT();
}
