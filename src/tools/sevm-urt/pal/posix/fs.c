#include "posix.h"

#include <dirent.h>
#include <limits.h>
#include <stdio.h>
#include <sys/stat.h>

int pal_open(const char* path, uint32_t flags, uint32_t mode, pal_file** out)
{
    struct stat s;
    int fd, f = O_CLOEXEC | O_NOCTTY | (flags & U_RDWR ? O_RDWR : flags & U_WRONLY ? O_WRONLY : O_RDONLY);
    f |= (flags & U_CREAT ? O_CREAT : 0) | (flags & U_EXCL ? O_EXCL : 0) |
         (flags & U_TRUNC ? O_TRUNC : 0) | (flags & U_APPEND ? O_APPEND : 0) |
         (flags & U_NONBLOCK ? O_NONBLOCK : 0);
    RETRY(fd, open(path, f, (mode_t)mode));
    if (fd < 0)
        return OS_ERROR();
    if (fstat(fd, &s) == 0 && S_ISDIR(s.st_mode)) {
        close(fd);
        return -U_EISDIR;
    }
    return pal_file_new(S_ISFIFO(s.st_mode) ? PAL_PIPE : S_ISCHR(s.st_mode) ? PAL_CHAR : PAL_FILE, fd, out);
}

#ifdef __APPLE__
#define NS(s, which) ((int64_t)(s)->st_##which##timespec.tv_sec * 1000000000 + (s)->st_##which##timespec.tv_nsec)
#else
#define NS(s, which) ((int64_t)(s)->st_##which##tim.tv_sec * 1000000000 + (s)->st_##which##tim.tv_nsec)
#endif

static int convert(int result, const struct stat* s, pal_stat* out)
{
    if (result < 0)
        return OS_ERROR();
    out->dev = (uint64_t)s->st_dev;
    out->ino = (uint64_t)s->st_ino;
    /* The type bits have the portable values on all supported systems. */
    out->mode = (uint32_t)s->st_mode & 0xFFFFu;
    out->nlink = (uint32_t)s->st_nlink;
    out->uid = (uint32_t)s->st_uid;
    out->gid = (uint32_t)s->st_gid;
    out->size = s->st_size;
    out->atime_ns = NS(s, a);
    out->mtime_ns = NS(s, m);
    out->ctime_ns = NS(s, c);
    return 0;
}

int pal_stat_path(const char* path, int follow, pal_stat* out)
{
    struct stat s;
    return convert(follow ? stat(path, &s) : lstat(path, &s), &s, out);
}

int pal_stat_file(pal_file* f, pal_stat* out)
{
    struct stat s;
    return convert(fstat(f->dir ? dirfd((DIR*)f->dir) : f->fd, &s), &s, out);
}

static int check(int result)
{
    return result < 0 ? OS_ERROR() : 0;
}

int pal_mkdir(const char* path, uint32_t mode) { return check(mkdir(path, (mode_t)mode)); }
int pal_rmdir(const char* path) { return check(rmdir(path)); }

int pal_unlink(const char* path)
{
    struct stat s;
    int r = check(unlink(path));
    return r == -U_EPERM && lstat(path, &s) == 0 && S_ISDIR(s.st_mode) ? -U_EISDIR : r; /* POSIX and macOS have EPERM. */
}

int pal_rename(const char* from, const char* to) { return check(rename(from, to)); }
int pal_link(const char* from, const char* to) { return check(link(from, to)); }
int pal_symlink(const char* target, const char* path) { return check(symlink(target, path)); }
int pal_chmod(const char* path, uint32_t mode) { return check(chmod(path, (mode_t)mode)); }
int pal_chown(const char* path, uint32_t uid, uint32_t gid) { return check(chown(path, uid, gid)); }
int pal_umask(uint32_t mode) { return (int)umask((mode_t)mode); }

int pal_access(const char* path, uint32_t mode)
{
    return check(access(path, (mode & 4 ? R_OK : 0) | (mode & 2 ? W_OK : 0) | (mode & 1 ? X_OK : 0)));
}

int pal_readlink(const char* path, pal_text* out)
{
    size_t capacity = 256;
    for (;;) {
        char* p = (char*)malloc(capacity);
        ssize_t n;
        if (!p)
            return -U_ENOMEM;
        n = readlink(path, p, capacity);
        if (n >= 0 && (size_t)n < capacity) {
            p[n] = 0;
            out->p = p;
            out->n = (size_t)n;
            return 0;
        }
        free(p);
        if (n < 0)
            return OS_ERROR();
        capacity *= 2;
    }
}

int pal_opendir(const char* path, pal_file** out)
{
    DIR* d = opendir(path);
    pal_file* f;
    if (!d)
        return OS_ERROR();
    f = (pal_file*)calloc(1, sizeof *f);
    if (!f) {
        closedir(d);
        return -U_ENOMEM;
    }
    f->kind = PAL_DIR;
    f->fd = -1;
    f->dir = d;
    *out = f;
    return 0;
}

int pal_readdir(pal_file* dir, pal_text* out)
{
    for (;;) {
        const struct dirent* e;
        int r;
        errno = 0;
        e = readdir((DIR*)dir->dir);
        if (!e)
            return errno ? OS_ERROR() : 0;
        if (!strcmp(e->d_name, ".") || !strcmp(e->d_name, ".."))
            continue;
        r = pal_text_set(out, e->d_name, strlen(e->d_name));
        return r < 0 ? r : 1;
    }
}

static struct timespec to_timespec(int64_t ns)
{
    struct timespec t;
    int64_t rest = ns % 1000000000;
    t.tv_sec = (time_t)(ns / 1000000000 - (rest < 0));
    t.tv_nsec = (long)(rest < 0 ? rest + 1000000000 : rest);
    return t;
}

int pal_utimens(const char* path, int64_t atime_ns, int64_t mtime_ns)
{
    struct timespec t[2];
    t[0] = to_timespec(atime_ns);
    t[1] = to_timespec(mtime_ns);
    return check(utimensat(AT_FDCWD, path, t, 0));
}

int pal_realpath(const char* path, pal_text* out)
{
    char* p = realpath(path, NULL);
    if (!p)
        return OS_ERROR();
    out->p = p;
    out->n = strlen(p);
    return 0;
}
