/* Files and paths: those of the system, or the file systems that the host mounted. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

#define MAX_PATH_LENGTH 4096
#define MAX_NAME_LENGTH 4096

int64_t urt_host_result(urt_call* c, int64_t r)
{
    if (r == SEVMBCL_FATAL)
        return urt_trap(c, "a file function of the host failed");
    return r < -4095 ? -U_EIO : r;
}

/* Runs a function of the host. Other threads go on meanwhile. */
#define HOST(result, call)              \
    do {                                \
        urt_block(c);                   \
        result = (call);                \
        urt_unblock(c);                 \
        result = urt_host_result(c, result); \
    } while (0)

/* ---- Open files ---------------------------------------------------------------------- */

int64_t urt_custom_close(SEVMBcl_File f)
{
    return f.ops->close ? f.ops->close(f.data) : 0;
}

/* read and write of the host at a position, for files that have only a current one. Lock held. */
static int64_t at_offset(const SEVMBcl_File* f, int write, void* p, size_t n, int64_t offset)
{
    int64_t old, r, back;
    if (!f->ops->seek)
        return -U_ESPIPE;
    old = f->ops->seek(f->data, 0, SEVMBCL_SEEK_CUR);
    if (old < 0)
        return old;
    r = f->ops->seek(f->data, offset, SEVMBCL_SEEK_SET);
    if (r >= 0)
        r = write ? f->ops->write(f->data, p, n) : f->ops->read(f->data, p, n);
    back = f->ops->seek(f->data, old, SEVMBCL_SEEK_SET);
    return r >= 0 && back < 0 ? back : r;
}

static int64_t custom_transfer(urt_file* f, int write, int positioned, void* p, size_t n, int64_t offset)
{
    const SEVMBcl_File* file = &f->custom;
    const SEVMBcl_FileOps* ops = file->ops;
    int64_t r;
    if (write ? !ops->write : !ops->read)
        return -U_EBADF; /* like a file that is open for the other direction only */
    if (positioned && (write ? ops->pwrite != NULL : ops->pread != NULL))
        return write ? ops->pwrite(file->data, p, n, offset) : ops->pread(file->data, p, n, offset);
    if (f->lock)
        pal_mutex_lock(f->lock);
    if (positioned)
        r = at_offset(file, write, p, n, offset);
    else
        r = write ? ops->write(file->data, p, n) : ops->read(file->data, p, n);
    if (f->lock)
        pal_mutex_unlock(f->lock);
    return r;
}

int64_t urt_transfer(urt_call* c, urt_file* f, int write, int positioned, void* p, size_t n, int64_t offset)
{
    int64_t r;
    if (f->custom.ops) {
        HOST(r, custom_transfer(f, write, positioned, p, n, offset));
        return r > (int64_t)n ? -U_EIO : r;
    }
    urt_block(c);
    if (write)
        r = positioned ? pal_pwrite(f->pal, p, n, offset) : pal_write(f->pal, p, n);
    else
        r = positioned ? pal_pread(f->pal, p, n, offset) : pal_read(f->pal, p, n);
    urt_unblock(c);
    return r;
}

static int64_t custom_seek(urt_file* f, int64_t offset, int whence)
{
    int64_t r;
    if (!f->custom.ops->seek)
        return -U_ESPIPE;
    if (f->lock)
        pal_mutex_lock(f->lock);
    r = f->custom.ops->seek(f->custom.data, offset, whence);
    if (f->lock)
        pal_mutex_unlock(f->lock);
    return r;
}

int64_t urt_seek(urt_call* c, urt_file* f, int64_t offset, int whence)
{
    int64_t r;
    if (!f->custom.ops)
        return pal_seek(f->pal, offset, whence);
    HOST(r, custom_seek(f, offset, whence));
    return r;
}

int64_t urt_sync(urt_call* c, urt_file* f)
{
    int64_t r;
    if (f->custom.ops) {
        if (!f->custom.ops->sync)
            return 0; /* nothing is kept back */
        HOST(r, f->custom.ops->sync(f->custom.data));
        return r;
    }
    urt_block(c);
    r = pal_sync(f->pal);
    urt_unblock(c);
    return r;
}

int64_t urt_truncate(urt_call* c, urt_file* f, int64_t n)
{
    int64_t r;
    if (!f->custom.ops)
        return pal_truncate(f->pal, n);
    if (!f->custom.ops->truncate)
        return -U_EINVAL;
    HOST(r, f->custom.ops->truncate(f->custom.data, n));
    return r;
}

int64_t urt_isatty(urt_call* c, urt_file* f)
{
    int64_t r;
    if (f->pal)
        return pal_isatty(f->pal);
    if (!f->custom.ops || !f->custom.ops->isatty)
        return 0;
    HOST(r, f->custom.ops->isatty(f->custom.data));
    return r > 0 ? 1 : r;
}

static void from_host(pal_stat* out, const SEVMBcl_Stat* s)
{
    out->dev = s->dev;
    out->ino = s->ino;
    out->mode = s->mode;
    out->nlink = s->nlink;
    out->uid = s->uid;
    out->gid = s->gid;
    out->size = s->size;
    out->atime_ns = s->atime_ns;
    out->mtime_ns = s->mtime_ns;
    out->ctime_ns = s->ctime_ns;
}

int64_t urt_stat_file(urt_call* c, urt_file* f, pal_stat* out)
{
    SEVMBcl_Stat s;
    int64_t r;
    if (f->pal)
        return pal_stat_file(f->pal, out);
    if (!f->custom.ops || !f->custom.ops->stat)
        return -U_EOPNOTSUPP;
    memset(&s, 0, sizeof s);
    HOST(r, f->custom.ops->stat(f->custom.data, &s));
    from_host(out, &s);
    return r < 0 ? r : 0;
}

/* ---- Paths ----------------------------------------------------------------------------- */

/* Puts `path`, seen from `directory`, in its clean form into `out`, which has space for both and 2 more. */
static size_t clean_path(const char* directory, const char* path, char* out)
{
    size_t n = 0;
    const char* parts[2];
    int i;
    parts[0] = *path == '/' ? "" : directory;
    parts[1] = path;
    for (i = 0; i < 2; i++) {
        const char* at = parts[i];
        while (*at) {
            size_t length = strcspn(at, "/");
            if (length == 2 && at[0] == '.' && at[1] == '.') {
                while (n && out[--n] != '/') {}
            } else if (length && !(length == 1 && *at == '.')) {
                out[n++] = '/';
                memcpy(out + n, at, length);
                n += length;
            }
            at += length + (at[length] != 0);
        }
    }
    if (!n)
        out[n++] = '/';
    out[n] = 0;
    return n;
}

/* A path of the guest: the file system and the path in it. */
typedef struct place {
    const SEVMBcl_FileSystem* fs;
    const char* path; /* in `full` */
    char* full;
    int is_mount;
} place;

static int locate_clean(urt* u, char* full, place* out)
{
    uint32_t i;
    const urt_mount* best = NULL;
    for (i = 0; i < u->mount_count; i++) {
        const urt_mount* m = &u->mounts[i];
        if (!strncmp(full, m->path, m->length) && (!full[m->length] || full[m->length] == '/') &&
            (!best || m->length > best->length))
            best = m;
    }
    out->full = full;
    if (!best)
        return -U_ENOENT;
    out->fs = best->fs;
    out->path = full + best->length;
    out->is_mount = !*out->path && best->length;
    if (!*out->path)
        out->path = "/";
    return 0;
}

/* Free out->full in any case. */
static int locate(urt* u, const char* path, place* out)
{
    size_t n = strlen(path);
    char* full;
    memset(out, 0, sizeof *out);
    if (!n)
        return -U_ENOENT;
    if (n >= MAX_PATH_LENGTH)
        return -U_ENAMETOOLONG;
    pal_mutex_lock(u->cwd_lock);
    full = (char*)malloc(strlen(u->cwd) + n + 3);
    if (full)
        n = clean_path(u->cwd, path, full);
    pal_mutex_unlock(u->cwd_lock);
    out->full = full;
    return !full ? -U_ENOMEM : n >= MAX_PATH_LENGTH ? -U_ENAMETOOLONG : locate_clean(u, full, out);
}

int urt_vfs_init(urt* u, const SEVMBcl_Mount* mounts, uint32_t count, const char* directory)
{
    uint32_t i, k;
    size_t n;
    if (!directory)
        directory = "/";
    n = strlen(directory);
    u->virtual_fs = 1;
    u->umask = 022;
    u->cwd_lock = pal_mutex_new();
    u->cwd = (char*)malloc(n + 3);
    u->mounts = (urt_mount*)calloc((size_t)count + 1, sizeof *u->mounts);
    if (!u->cwd_lock || !u->cwd || !u->mounts)
        return -U_ENOMEM;
    if (n >= MAX_PATH_LENGTH || clean_path("", directory, u->cwd) != n || strcmp(u->cwd, directory))
        return -U_EINVAL;
    for (i = 0; i < count; i++) {
        urt_mount* m = &u->mounts[i];
        const SEVMBcl_FileSystem* fs = mounts[i].fs;
        if (!mounts[i].path || !fs || fs->struct_size < sizeof *fs)
            return -U_EINVAL;
        n = strlen(mounts[i].path);
        m->path = (char*)malloc(n + 3);
        if (!m->path)
            return -U_ENOMEM;
        u->mount_count++;
        if (n >= MAX_PATH_LENGTH || clean_path("", mounts[i].path, m->path) != n || strcmp(m->path, mounts[i].path))
            return -U_EINVAL;
        m->length = n == 1 ? 0 : n;
        m->path[m->length] = 0;
        m->fs = fs;
        for (k = 0; k < i; k++)
            if (!strcmp(u->mounts[k].path, m->path))
                return -U_EINVAL;
    }
    return 0;
}

void urt_vfs_free(urt* u)
{
    uint32_t i;
    for (i = 0; i < u->mount_count; i++)
        free(u->mounts[i].path);
    free(u->mounts);
    free(u->cwd);
    if (u->cwd_lock)
        pal_mutex_free(u->cwd_lock);
}

int urt_check_mounts(const SEVMBcl_Mount* mounts, uint32_t count)
{
    urt u;
    int r;
    memset(&u, 0, sizeof u);
    r = urt_vfs_init(&u, mounts, count, NULL);
    urt_vfs_free(&u);
    return r;
}

static uint32_t mode_of(urt* u, uint32_t mode)
{
    pal_mutex_lock(u->cwd_lock);
    mode &= ~u->umask;
    pal_mutex_unlock(u->cwd_lock);
    return mode;
}

/* ---- Functions with paths ------------------------------------------------------------------ */

/* Runs `call` with the place `p` of a path. */
#define WITH_PLACE(guest_path, function, call)   \
    place p;                                     \
    int64_t r = locate(c->u, guest_path, &p);    \
    if (r == 0) {                                \
        if (p.fs->function)                      \
            HOST(r, p.fs->call);                 \
        else                                     \
            r = -U_ENOSYS;                       \
    }                                            \
    free(p.full);                                \
    return r

/* The same for functions that remove or replace something. */
#define WITH_REMOVABLE(guest_path, function, call) \
    place p;                                     \
    int64_t r = locate(c->u, guest_path, &p);    \
    if (r == 0) {                                \
        if (p.is_mount || !p.path[1])            \
            r = -U_EBUSY;                        \
        else if (p.fs->function)                 \
            HOST(r, p.fs->call);                 \
        else                                     \
            r = -U_ENOSYS;                       \
    }                                            \
    free(p.full);                                \
    return r

int64_t urt_open(urt_call* c, const char* path, uint32_t flags, uint32_t mode)
{
    urt_file f;
    place p;
    int64_t r;
    memset(&f, 0, sizeof f);
    if (!c->u->virtual_fs) {
        urt_block(c); /* a FIFO waits for the other side */
        r = pal_open(path, flags, mode, &f.pal);
        urt_unblock(c);
        return r < 0 ? r : urt_file_insert(c->u, &f);
    }
    r = locate(c->u, path, &p);
    if (r == 0 && !p.fs->open)
        r = -U_ENOSYS;
    if (r == 0)
        HOST(r, p.fs->open(p.fs->user, p.path, flags & ~(uint32_t)U_NONBLOCK, mode_of(c->u, mode), &f.custom));
    free(p.full);
    if (c->status != SEVM_OK || r < 0)
        return r;
    if (!f.custom.ops || f.custom.ops->struct_size < sizeof *f.custom.ops)
        return urt_trap(c, "a file system of the host gave no valid file");
    return urt_file_insert(c->u, &f);
}

int64_t urt_opendir(urt_call* c, const char* path)
{
    urt_file f;
    place p;
    int64_t r;
    memset(&f, 0, sizeof f);
    if (!c->u->virtual_fs) {
        r = pal_opendir(path, &f.pal);
        return r < 0 ? r : urt_file_insert(c->u, &f);
    }
    r = locate(c->u, path, &p);
    if (r == 0 && (!p.fs->opendir || !p.fs->readdir))
        r = -U_ENOSYS;
    if (r == 0)
        HOST(r, p.fs->opendir(p.fs->user, p.path, &f.dir));
    if (c->status != SEVM_OK || r < 0) {
        free(p.full);
        return r;
    }
    f.dir_fs = p.fs;
    f.dir_path = p.full;
    return urt_file_insert(c->u, &f);
}

/* The name of mount `m` in this directory. NULL: it is somewhere else. */
static const char* mounted_here(const urt_file* f, const urt_mount* m)
{
    size_t n = f->dir_path[1] ? strlen(f->dir_path) : 0;
    const char* name = m->path + n;
    return m->length > n && !strncmp(m->path, f->dir_path, n) && *name == '/' && !strchr(name + 1, '/') ? name + 1
                                                                                                    : NULL;
}

int64_t urt_readdir(urt_call* c, urt_file* f, pal_text* out)
{
    const urt* u = c->u;
    const char* name;
    size_t capacity = 256;
    int64_t r;
    uint32_t i;
    if (f->pal)
        return pal_readdir(f->pal, out);
    out->p = (char*)malloc(capacity);
    if (!out->p)
        return -U_ENOMEM;
    for (;;) {
        HOST(r, f->dir_fs->readdir(f->dir_fs->user, f->dir, out->p, capacity - 1));
        if (r <= (int64_t)capacity - 1)
            break;
        free(out->p);
        out->p = NULL;
        if (r > MAX_NAME_LENGTH)
            return -U_ENAMETOOLONG;
        capacity = (size_t)r + 1;
        out->p = (char*)malloc(capacity);
        if (!out->p)
            return -U_ENOMEM;
    }
    if (r > 0) {
        out->n = (size_t)r;
        out->p[r] = 0;
        for (i = 0; i < u->mount_count; i++)
            if ((name = mounted_here(f, &u->mounts[i])) != NULL && !strcmp(name, out->p))
                f->seen[i] = 1;
        return 1;
    }
    /* After the names of the file system, those of the mounts it does not know. */
    for (i = 0; r == 0 && i < u->mount_count; i++) {
        if (f->seen[i] || (name = mounted_here(f, &u->mounts[i])) == NULL)
            continue;
        f->seen[i] = 1;
        free(out->p);
        out->n = strlen(name);
        out->p = (char*)malloc(out->n + 1);
        if (!out->p)
            return -U_ENOMEM;
        memcpy(out->p, name, out->n + 1);
        return 1;
    }
    free(out->p);
    out->p = NULL;
    return r;
}

int64_t urt_stat(urt_call* c, const char* path, int follow, pal_stat* out)
{
    SEVMBcl_Stat s;
    place p;
    int64_t r;
    if (!c->u->virtual_fs)
        return pal_stat_path(path, follow, out);
    memset(&s, 0, sizeof s);
    r = locate(c->u, path, &p);
    if (r == 0 && !p.fs->stat)
        r = -U_ENOSYS;
    if (r == 0)
        HOST(r, p.fs->stat(p.fs->user, p.path, follow, &s));
    free(p.full);
    from_host(out, &s);
    return r < 0 ? r : 0;
}

int64_t urt_access(urt_call* c, const char* path, uint32_t mode)
{
    pal_stat s;
    place p;
    int64_t r;
    int known = 0;
    if (!c->u->virtual_fs)
        return pal_access(path, mode);
    r = locate(c->u, path, &p);
    if (r == 0 && p.fs->access) {
        known = 1;
        HOST(r, p.fs->access(p.fs->user, p.path, mode));
    }
    free(p.full);
    if (r < 0 || known)
        return r;
    r = urt_stat(c, path, 1, &s);
    return r < 0 ? r : (mode & ~(s.mode | s.mode >> 3 | s.mode >> 6) & 7) ? -U_EACCES : 0;
}

int64_t urt_mkdir(urt_call* c, const char* path, uint32_t mode)
{
    if (!c->u->virtual_fs)
        return pal_mkdir(path, mode);
    {
        WITH_PLACE(path, mkdir, mkdir(p.fs->user, p.path, mode_of(c->u, mode)));
    }
}

int64_t urt_rmdir(urt_call* c, const char* path)
{
    if (!c->u->virtual_fs)
        return pal_rmdir(path);
    {
        WITH_REMOVABLE(path, rmdir, rmdir(p.fs->user, p.path));
    }
}

int64_t urt_unlink(urt_call* c, const char* path)
{
    if (!c->u->virtual_fs)
        return pal_unlink(path);
    {
        WITH_REMOVABLE(path, unlink, unlink(p.fs->user, p.path));
    }
}

static int64_t two_places(urt_call* c, const char* from, const char* to, int rename)
{
    place a, b;
    int64_t r = locate(c->u, from, &a);
    memset(&b, 0, sizeof b);
    if (r == 0)
        r = locate(c->u, to, &b);
    if (r == 0) {
        if (a.is_mount || b.is_mount || !a.path[1] || !b.path[1])
            r = -U_EBUSY;
        else if (a.fs != b.fs)
            r = -U_EXDEV;
        else if (rename ? !a.fs->rename : !a.fs->link)
            r = -U_ENOSYS;
        else
            HOST(r, rename ? a.fs->rename(a.fs->user, a.path, b.path) : a.fs->link(a.fs->user, a.path, b.path));
    }
    free(a.full);
    free(b.full);
    return r;
}

int64_t urt_rename(urt_call* c, const char* from, const char* to)
{
    return c->u->virtual_fs ? two_places(c, from, to, 1) : pal_rename(from, to);
}

int64_t urt_link(urt_call* c, const char* from, const char* to)
{
    return c->u->virtual_fs ? two_places(c, from, to, 0) : pal_link(from, to);
}

int64_t urt_symlink(urt_call* c, const char* target, const char* path)
{
    if (!c->u->virtual_fs)
        return pal_symlink(target, path);
    {
        WITH_PLACE(path, symlink, symlink(p.fs->user, target, p.path));
    }
}

int64_t urt_readlink(urt_call* c, const char* path, pal_text* out)
{
    place p;
    int64_t r;
    if (!c->u->virtual_fs)
        return pal_readlink(path, out);
    r = locate(c->u, path, &p);
    if (r == 0 && !p.fs->readlink)
        r = -U_EINVAL; /* there are no links */
    if (r == 0 && !(out->p = (char*)malloc(MAX_PATH_LENGTH + 1)))
        r = -U_ENOMEM;
    if (r == 0) {
        HOST(r, p.fs->readlink(p.fs->user, p.path, out->p, MAX_PATH_LENGTH));
        if (r > MAX_PATH_LENGTH)
            r = -U_ENAMETOOLONG;
        if (r >= 0) {
            out->n = (size_t)r;
            out->p[r] = 0;
        } else {
            free(out->p);
            out->p = NULL;
        }
    }
    free(p.full);
    return r;
}

int64_t urt_chmod(urt_call* c, const char* path, uint32_t mode)
{
    if (!c->u->virtual_fs)
        return pal_chmod(path, mode);
    {
        WITH_PLACE(path, chmod, chmod(p.fs->user, p.path, mode));
    }
}

int64_t urt_utimens(urt_call* c, const char* path, int64_t atime_ns, int64_t mtime_ns)
{
    if (!c->u->virtual_fs)
        return pal_utimens(path, atime_ns, mtime_ns);
    {
        WITH_PLACE(path, utimens, utimens(p.fs->user, p.path, atime_ns, mtime_ns));
    }
}

/* Mounts hide the links in their files, so the clean path is the best answer. */
int64_t urt_realpath(urt_call* c, const char* path, pal_text* out)
{
    pal_stat s;
    place p;
    int64_t r;
    if (!c->u->virtual_fs)
        return pal_realpath(path, out);
    r = urt_stat(c, path, 1, &s);
    if (r < 0 || c->status != SEVM_OK)
        return r < 0 ? r : -U_EIO;
    r = locate(c->u, path, &p);
    if (r < 0) {
        free(p.full);
        return r;
    }
    out->p = p.full;
    out->n = strlen(p.full);
    return 0;
}

int64_t urt_getcwd(urt_call* c, pal_text* out)
{
    urt* u = c->u;
    if (!u->virtual_fs)
        return pal_getcwd(out);
    pal_mutex_lock(u->cwd_lock);
    out->n = strlen(u->cwd);
    out->p = (char*)malloc(out->n + 1);
    if (out->p)
        memcpy(out->p, u->cwd, out->n + 1);
    pal_mutex_unlock(u->cwd_lock);
    return out->p ? 0 : -U_ENOMEM;
}

int64_t urt_chdir(urt_call* c, const char* path)
{
    urt* u = c->u;
    pal_text full = { NULL, 0 };
    pal_stat s;
    int64_t r;
    if (!u->virtual_fs)
        return pal_chdir(path);
    r = urt_stat(c, path, 1, &s);
    if (r < 0 || c->status != SEVM_OK)
        return r;
    if ((s.mode & 0xF000) != U_DIR)
        return -U_ENOTDIR;
    r = urt_realpath(c, path, &full);
    if (r < 0 || c->status != SEVM_OK)
        return r;
    pal_mutex_lock(u->cwd_lock);
    free(u->cwd);
    u->cwd = full.p;
    pal_mutex_unlock(u->cwd_lock);
    return 0;
}
