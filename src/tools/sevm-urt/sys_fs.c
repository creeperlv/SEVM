/* 0x0003 fs. Paths are read here, all work is done in the PAL. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

#define OPEN_FLAGS (3 | U_CREAT | U_EXCL | U_TRUNC | U_APPEND | U_NONBLOCK)

#define PATH(name, i)                  \
    const char* name = urt_string(c, i); \
    if (!name)                         \
    return c->err

static int64_t sys_open(urt_call* c)
{
    uint64_t flags = c->a[2];
    PATH(path, 0);
    if ((flags & ~(uint64_t)OPEN_FLAGS) || (flags & 3) == 3 || ((flags & U_TRUNC) && !(flags & 3)))
        return -U_EINVAL;
    return urt_open(c, path, (uint32_t)flags, (uint32_t)c->a[3] & 07777);
}

static void put_stat(uint8_t* p, const pal_stat* s)
{
    urt_wr64(p, s->dev);
    urt_wr64(p + 8, s->ino);
    urt_wr32(p + 16, s->mode);
    urt_wr32(p + 20, s->nlink);
    urt_wr32(p + 24, s->uid);
    urt_wr32(p + 28, s->gid);
    urt_wr64(p + 32, (uint64_t)s->size);
    urt_wr64(p + 40, (uint64_t)s->atime_ns);
    urt_wr64(p + 48, (uint64_t)s->mtime_ns);
    urt_wr64(p + 56, (uint64_t)s->ctime_ns);
}

static int64_t stat_path(urt_call* c, int follow)
{
    pal_stat s;
    uint8_t* out;
    int64_t r;
    PATH(path, 0);
    out = (uint8_t*)urt_out(c, c->a[2], 64);
    if (!out)
        return c->err;
    r = urt_stat(c, path, follow, &s);
    if (r == 0)
        put_stat(out, &s);
    return r;
}

static int64_t sys_stat(urt_call* c) { return stat_path(c, 1); }
static int64_t sys_lstat(urt_call* c) { return stat_path(c, 0); }

static int64_t sys_fstat(urt_call* c)
{
    pal_stat s;
    int64_t r;
    urt_file* f = urt_file_get(c, c->a[0]);
    uint8_t* out = f ? (uint8_t*)urt_out(c, c->a[1], 64) : NULL;
    if (!out)
        return c->err;
    r = urt_stat_file(c, f, &s);
    if (r == 0)
        put_stat(out, &s);
    return r;
}

static int64_t sys_mkdir(urt_call* c)
{
    PATH(path, 0);
    return urt_mkdir(c, path, (uint32_t)c->a[2] & 07777);
}

static int64_t sys_rmdir(urt_call* c)
{
    PATH(path, 0);
    return urt_rmdir(c, path);
}

static int64_t sys_unlink(urt_call* c)
{
    PATH(path, 0);
    return urt_unlink(c, path);
}

static int64_t two_paths(urt_call* c, int64_t (*func)(urt_call*, const char*, const char*))
{
    PATH(a, 0);
    PATH(b, 2);
    return func(c, a, b);
}

static int64_t sys_rename(urt_call* c) { return two_paths(c, urt_rename); }
static int64_t sys_link(urt_call* c) { return two_paths(c, urt_link); }
static int64_t sys_symlink(urt_call* c) { return two_paths(c, urt_symlink); }

static int64_t sys_readlink(urt_call* c)
{
    pal_text t = { NULL, 0 };
    int64_t r;
    PATH(path, 0);
    r = urt_readlink(c, path, &t);
    return urt_out_text(c, 2, r, &t);
}

static int64_t sys_chmod(urt_call* c)
{
    PATH(path, 0);
    return urt_chmod(c, path, (uint32_t)c->a[2] & 07777);
}

static int64_t sys_access(urt_call* c)
{
    PATH(path, 0);
    return c->a[2] > 7 ? -U_EINVAL : urt_access(c, path, (uint32_t)c->a[2]);
}

static int64_t sys_opendir(urt_call* c)
{
    PATH(path, 0);
    return urt_opendir(c, path);
}

static int64_t sys_readdir(urt_call* c)
{
    urt_file* f = urt_file_get(c, c->a[0]);
    void* out;
    int64_t r;
    if (!f)
        return c->err;
    if (!f->dir_lock)
        return -U_ENOTDIR;
    out = urt_out(c, c->a[1], c->a[2]);
    if (!out)
        return c->err;
    pal_mutex_lock(f->dir_lock);
    r = f->pending.p ? 1 : urt_readdir(c, f, &f->pending);
    if (r > 0) {
        r = (int64_t)f->pending.n;
        if (f->pending.n <= c->a[2]) {
            memcpy(out, f->pending.p, f->pending.n);
            free(f->pending.p);
            f->pending.p = NULL;
        }
    }
    pal_mutex_unlock(f->dir_lock);
    return r;
}

static int64_t sys_closedir(urt_call* c)
{
    urt_file* f = urt_file_get(c, c->a[0]);
    if (!f)
        return c->err;
    return f->dir_lock ? urt_file_close(c->u, c->a[0]) : -U_ENOTDIR;
}

static int64_t sys_utimens(urt_call* c)
{
    const uint8_t* times;
    PATH(path, 0);
    times = (const uint8_t*)urt_in(c, c->a[2], 16);
    if (!times)
        return c->err;
    return urt_utimens(c, path, (int64_t)urt_rd64(times), (int64_t)urt_rd64(times + 8));
}

static int64_t sys_realpath(urt_call* c)
{
    pal_text t = { NULL, 0 };
    int64_t r;
    PATH(path, 0);
    r = urt_realpath(c, path, &t);
    return urt_out_text(c, 2, r, &t);
}

static int64_t sys_chown(urt_call* c)
{
    PATH(path, 0);
    if (c->u->virtual_fs)
        return -U_ENOSYS;
    return pal_chown(path, (uint32_t)c->a[2], (uint32_t)c->a[3]);
}

static int64_t sys_umask(urt_call* c)
{
    uint32_t old;
    if (!c->u->virtual_fs)
        return pal_umask((uint32_t)c->a[0] & 0777);
    pal_mutex_lock(c->u->cwd_lock);
    old = c->u->umask;
    c->u->umask = (uint32_t)c->a[0] & 0777;
    pal_mutex_unlock(c->u->cwd_lock);
    return old;
}

const urt_syscall urt_fs_calls[] = {
    { 3, 0x01, 4, "fs.open", sys_open },
    { 3, 0x02, 3, "fs.stat", sys_stat },
    { 3, 0x03, 3, "fs.lstat", sys_lstat },
    { 3, 0x04, 2, "fs.fstat", sys_fstat },
    { 3, 0x05, 3, "fs.mkdir", sys_mkdir },
    { 3, 0x06, 2, "fs.rmdir", sys_rmdir },
    { 3, 0x07, 2, "fs.unlink", sys_unlink },
    { 3, 0x08, 4, "fs.rename", sys_rename },
    { 3, 0x09, 4, "fs.link", sys_link },
    { 3, 0x0A, 4, "fs.symlink", sys_symlink },
    { 3, 0x0B, 4, "fs.readlink", sys_readlink },
    { 3, 0x0C, 3, "fs.chmod", sys_chmod },
    { 3, 0x0D, 3, "fs.access", sys_access },
    { 3, 0x0E, 2, "fs.opendir", sys_opendir },
    { 3, 0x0F, 3, "fs.readdir", sys_readdir },
    { 3, 0x10, 1, "fs.closedir", sys_closedir },
    { 3, 0x11, 3, "fs.utimens", sys_utimens },
    { 3, 0x12, 4, "fs.realpath", sys_realpath },
    { 3, 0x13, 4, "fs.chown", sys_chown },
    { 3, 0x14, 1, "fs.umask", sys_umask },
    { 0, 0, 0, NULL, NULL }
};
