/* The files below one directory of the host.
 *
 * Links are followed here, part by part, and never by the system, so a link cannot lead out of the
 * directory. All functions with paths take one lock: otherwise another thread of the program could
 * put a link in the place of a directory after it was checked. */
#include "fs_builtin.h"

#include <stdlib.h>
#include <string.h>

#define MAX_LINKS 40

typedef struct directory_fs {
    builtin_fs base;
    char* root;         /* as the system writes it */
    size_t root_length; /* without a separator at the end */
    uint32_t flags;
} directory_fs;

/* ---- Paths ------------------------------------------------------------------------- */

#ifdef _WIN32
/* Names that Windows takes for something else than a file with that name. */
static int allowed_name(const char* s, size_t n)
{
    static const char* const devices[] = { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
    char base[8];
    size_t i, k;
    for (i = 0; i < n; i++)
        if ((unsigned char)s[i] < 32 || strchr("\\:*?\"<>|", s[i]))
            return 0;
    if (s[n - 1] == '.' || s[n - 1] == ' ')
        return 0;
    for (i = 0; i < n && s[i] != '.'; i++) {}
    while (i && s[i - 1] == ' ')
        i--;
    if (i >= sizeof base)
        return 1;
    for (k = 0; k < i; k++)
        base[k] = (char)(s[k] >= 'a' && s[k] <= 'z' ? s[k] - 32 : s[k]);
    base[i] = 0;
    for (k = 0; k < sizeof devices / sizeof devices[0]; k++)
        if (!strcmp(base, devices[k]))
            return 0;
    /* COM1, LPT1 and so on, also with the digits ¹, ² and ³ */
    if (!strncmp(base, "COM", 3) || !strncmp(base, "LPT", 3))
        return !((i == 4 && base[3] >= '0' && base[3] <= '9') || (i == 5 && base[3] == '\xC2'));
    return 1;
}
#else
static int allowed_name(const char* s, size_t n)
{
    (void)s;
    (void)n;
    return 1;
}
#endif

typedef struct found {
    char* path; /* of the host; free it */
    int exists;
    pal_stat stat; /* of the file itself, not of what it links to */
} found;

/* Puts `n` bytes and a separator in front of the rest of a path, which stays allocated. */
static char* before_rest(const char* p, size_t n, const char* rest)
{
    size_t length = strlen(rest);
    char* s = (char*)malloc(n + length + 2);
    if (s) {
        memcpy(s, p, n);
        s[n] = '/';
        memcpy(s + n + 1, rest, length + 1);
    }
    return s;
}

/* Finds the file of a path. Only the last part may be missing. Free out->path in any case. */
static int64_t resolve(directory_fs* fs, const char* path, int follow, found* out)
{
    size_t n = fs->root_length, capacity = n + strlen(path) + 2;
    char *text = NULL, *at = (char*)(uintptr_t)path;
    int links = 0, known = 0;
    int64_t r = 0;
    memset(out, 0, sizeof *out);
    out->path = (char*)malloc(capacity);
    if (!out->path)
        return -U_ENOMEM;
    memcpy(out->path, fs->root, n);
    for (;;) {
        size_t length, old = n;
        int more;
        while (*at == '/')
            at++;
        if (!*at)
            break;
        length = strcspn(at, "/");
        if (length == 1 && *at == '.') {
            at++;
            continue;
        }
        if (length == 2 && at[0] == '.' && at[1] == '.') { /* only in the target of a link */
            while (n > fs->root_length && out->path[--n] != '/') {}
            known = 0;
            at += 2;
            continue;
        }
        if (!allowed_name(at, length)) {
            r = -U_EINVAL;
            break;
        }
        if (n + length + 2 > capacity) {
            char* bigger = (char*)realloc(out->path, capacity = (n + length + 2) * 2);
            if (!bigger) {
                r = -U_ENOMEM;
                break;
            }
            out->path = bigger;
        }
        out->path[n++] = '/';
        memcpy(out->path + n, at, length);
        n += length;
        out->path[n] = 0;
        at += length;
        more = at[strspn(at, "/")] != 0;
        r = pal_stat_path(out->path, 0, &out->stat);
        known = 1;
        if (r == -U_ENOENT && !more) {
            free(text);
            return 0;
        }
        if (r < 0)
            break;
        if ((out->stat.mode & 0xF000) == U_LNK && (more || follow)) {
            pal_text target = { NULL, 0 };
            char* joined;
            size_t i;
            r = ++links > MAX_LINKS ? -U_ELOOP : pal_readlink(out->path, &target);
            if (r < 0)
                break;
            for (i = 0; pal_os() == 1 && i < target.n; i++)
                if (target.p[i] == '\\')
                    target.p[i] = '/';
            n = target.p[0] == '/' ? fs->root_length : old;
            known = 0;
            joined = before_rest(target.p, target.n, at);
            free(target.p);
            free(text);
            text = at = joined;
            if (!joined) {
                r = -U_ENOMEM;
                break;
            }
            continue;
        }
        if (more && (out->stat.mode & 0xF000) != U_DIR) {
            r = -U_ENOTDIR;
            break;
        }
    }
    free(text);
    if (r < 0)
        return r;
    out->exists = 1;
    if (n > fs->root_length) {
        out->path[n] = 0;
    } else { /* the root, for which Windows wants "C:\" and not "C:" */
        free(out->path);
        out->path = (char*)malloc(strlen(fs->root) + 1);
        if (!out->path)
            return -U_ENOMEM;
        strcpy(out->path, fs->root);
        known = 0;
    }
    return known ? 0 : pal_stat_path(out->path, 0, &out->stat);
}

/* A file that has to exist. */
static int64_t resolve_file(directory_fs* fs, const char* path, int follow, found* out)
{
    int64_t r = resolve(fs, path, follow, out);
    return r == 0 && !out->exists ? -U_ENOENT : r;
}

#define WRITABLE(user)                                          \
    if (((directory_fs*)(user))->flags & SEVMBCL_READ_ONLY)     \
    return -U_EROFS

/* Starts and ends a function with one path. */
#define FIND(user, how, path, follow)                           \
    directory_fs* fs = (directory_fs*)user;                     \
    found f;                                                    \
    int64_t r;                                                  \
    pal_mutex_lock(fs->base.lock);                              \
    r = how(fs, path, follow, &f)
#define DONE()                                                  \
    pal_mutex_unlock(fs->base.lock);                            \
    free(f.path);                                               \
    return r

/* ---- Open files -------------------------------------------------------------------------- */

static int64_t file_read(void* f, void* p, size_t n) { return pal_read((pal_file*)f, p, n); }
static int64_t file_write(void* f, const void* p, size_t n) { return pal_write((pal_file*)f, p, n); }
static int64_t file_seek(void* f, int64_t offset, int32_t whence) { return pal_seek((pal_file*)f, offset, whence); }
static int64_t file_pread(void* f, void* p, size_t n, int64_t offset) { return pal_pread((pal_file*)f, p, n, offset); }
static int64_t file_pwrite(void* f, const void* p, size_t n, int64_t offset)
{
    return pal_pwrite((pal_file*)f, p, n, offset);
}
static int64_t file_truncate(void* f, int64_t n) { return pal_truncate((pal_file*)f, n); }
static int64_t file_sync(void* f) { return pal_sync((pal_file*)f); }

void urt_to_host_stat(SEVMBcl_Stat* out, const pal_stat* s)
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

static int64_t file_stat(void* f, SEVMBcl_Stat* out)
{
    pal_stat s;
    int r = pal_stat_file((pal_file*)f, &s);
    if (r == 0)
        urt_to_host_stat(out, &s);
    return r;
}

static int64_t file_close(void* f)
{
    pal_close((pal_file*)f);
    return 0;
}

static const SEVMBcl_FileOps file_ops = { sizeof(SEVMBcl_FileOps), 0, file_read, file_write, file_seek, file_pread,
                                          file_pwrite, file_truncate, file_sync, file_stat, NULL, file_close };

/* ---- Functions of the file system ---------------------------------------------------------- */

static int64_t fs_open(void* user, const char* path, uint32_t flags, uint32_t mode, SEVMBcl_File* out)
{
    int is_new = (flags & (U_CREAT | U_EXCL)) == (U_CREAT | U_EXCL);
    if (flags & (3 | U_CREAT | U_TRUNC))
        WRITABLE(user);
    {
        pal_file* file = NULL;
        FIND(user, resolve, path, !is_new);
        if (r == 0 && f.exists) {
            uint32_t kind = f.stat.mode & 0xF000;
            if (is_new)
                r = -U_EEXIST;
            else if (kind != U_REG)
                r = kind == U_DIR ? -U_EISDIR : -U_EACCES;
        } else if (r == 0 && !(flags & U_CREAT)) {
            r = -U_ENOENT;
        }
        if (r == 0)
            r = pal_open(f.path, flags & ~(uint32_t)U_NONBLOCK, mode & 0777, &file);
        if (r == 0) {
            out->ops = &file_ops;
            out->data = file;
        }
        DONE();
    }
}

static int64_t fs_stat(void* user, const char* path, int32_t follow, SEVMBcl_Stat* out)
{
    FIND(user, resolve_file, path, follow);
    if (r == 0)
        urt_to_host_stat(out, &f.stat);
    DONE();
}

static int64_t fs_access(void* user, const char* path, uint32_t mode)
{
    FIND(user, resolve_file, path, 1);
    if (r == 0)
        r = (mode & 2) && (fs->flags & SEVMBCL_READ_ONLY) ? -U_EROFS : pal_access(f.path, mode);
    DONE();
}

typedef struct names {
    pal_file* dir;
    pal_text pending; /* a name that did not fit */
} names;

static int64_t fs_opendir(void* user, const char* path, void** out)
{
    pal_file* d = NULL;
    FIND(user, resolve_file, path, 1);
    if (r == 0)
        r = (f.stat.mode & 0xF000) != U_DIR ? -U_ENOTDIR : pal_opendir(f.path, &d);
    if (r == 0) {
        names* list = (names*)calloc(1, sizeof *list);
        if (list)
            list->dir = d;
        else {
            pal_close(d);
            r = -U_ENOMEM;
        }
        *out = list;
    }
    DONE();
}

static int64_t fs_readdir(void* user, void* dir, char* name, size_t capacity)
{
    names* list = (names*)dir;
    size_t length;
    (void)user;
    if (!list->pending.p) {
        int r = pal_readdir(list->dir, &list->pending);
        if (r <= 0)
            return r;
    }
    length = list->pending.n;
    if (length <= capacity) {
        memcpy(name, list->pending.p, length);
        free(list->pending.p);
        list->pending.p = NULL;
    }
    return (int64_t)length;
}

static void fs_closedir(void* user, void* dir)
{
    names* list = (names*)dir;
    (void)user;
    pal_close(list->dir);
    free(list->pending.p);
    free(list);
}

static int64_t fs_mkdir(void* user, const char* path, uint32_t mode)
{
    WRITABLE(user);
    {
        FIND(user, resolve, path, 0);
        if (r == 0)
            r = f.exists ? -U_EEXIST : pal_mkdir(f.path, mode & 0777);
        DONE();
    }
}

static int64_t fs_rmdir(void* user, const char* path)
{
    WRITABLE(user);
    {
        FIND(user, resolve_file, path, 0);
        if (r == 0)
            r = path[1] ? pal_rmdir(f.path) : -U_EBUSY;
        DONE();
    }
}

static int64_t fs_unlink(void* user, const char* path)
{
    WRITABLE(user);
    {
        FIND(user, resolve_file, path, 0);
        if (r == 0)
            r = pal_unlink(f.path);
        DONE();
    }
}

static int64_t two_paths(void* user, const char* from, const char* to, int rename)
{
    WRITABLE(user);
    {
        found target;
        FIND(user, resolve_file, from, 0);
        memset(&target, 0, sizeof target);
        if (r == 0)
            r = resolve(fs, to, 0, &target);
        if (r == 0 && (!from[1] || !to[1]))
            r = -U_EBUSY;
        if (r == 0 && !rename && (f.stat.mode & 0xF000) != U_REG)
            r = -U_EPERM;
        if (r == 0)
            r = rename ? pal_rename(f.path, target.path) : pal_link(f.path, target.path);
        free(target.path);
        DONE();
    }
}

static int64_t fs_rename(void* user, const char* from, const char* to) { return two_paths(user, from, to, 1); }
static int64_t fs_link(void* user, const char* from, const char* to) { return two_paths(user, from, to, 0); }

/* Programs of the host would follow such a link out of the directory. */
static int64_t fs_symlink(void* user, const char* target, const char* path)
{
    (void)target;
    (void)path;
    WRITABLE(user);
    return -U_EPERM;
}

static int64_t fs_readlink(void* user, const char* path, char* buffer, size_t capacity)
{
    pal_text t = { NULL, 0 };
    FIND(user, resolve_file, path, 0);
    if (r == 0)
        r = pal_readlink(f.path, &t);
    if (r == 0) {
        r = (int64_t)t.n;
        if (t.n <= capacity)
            memcpy(buffer, t.p, t.n);
        free(t.p);
    }
    DONE();
}

static int64_t fs_chmod(void* user, const char* path, uint32_t mode)
{
    WRITABLE(user);
    {
        FIND(user, resolve_file, path, 1);
        if (r == 0)
            r = pal_chmod(f.path, mode & 0777);
        DONE();
    }
}

static int64_t fs_utimens(void* user, const char* path, int64_t atime_ns, int64_t mtime_ns)
{
    WRITABLE(user);
    {
        FIND(user, resolve_file, path, 1);
        if (r == 0)
            r = pal_utimens(f.path, atime_ns, mtime_ns);
        DONE();
    }
}

static void destroy(builtin_fs* base)
{
    directory_fs* fs = (directory_fs*)base;
    if (base->lock)
        pal_mutex_free(base->lock);
    free(fs->root);
    free(fs);
}

int64_t SEVMBcl_NewDirectoryFileSystem(const char* directory, uint32_t flags, SEVMBcl_FileSystem** out)
{
    directory_fs* fs;
    SEVMBcl_FileSystem* t;
    pal_text root = { NULL, 0 };
    pal_stat s;
    int r;
    if (!out)
        return -U_EINVAL;
    *out = NULL;
    if (!directory || (flags & ~(uint32_t)SEVMBCL_READ_ONLY))
        return -U_EINVAL;
    r = pal_realpath(directory, &root);
    if (r < 0)
        return r;
    r = pal_stat_path(root.p, 1, &s);
    if (r == 0 && (s.mode & 0xF000) != U_DIR)
        r = -U_ENOTDIR;
    fs = r == 0 ? (directory_fs*)calloc(1, sizeof *fs) : NULL;
    if (!fs) {
        free(root.p);
        return r < 0 ? r : -U_ENOMEM;
    }
    fs->root = root.p;
    fs->root_length = root.n;
    while (fs->root_length && (root.p[fs->root_length - 1] == '/' || (pal_os() == 1 && root.p[fs->root_length - 1] == '\\')))
        fs->root_length--;
    fs->flags = flags;
    fs->base.destroy = destroy;
    fs->base.lock = pal_mutex_new();
    if (!fs->base.lock) {
        destroy(&fs->base);
        return -U_ENOMEM;
    }
    t = &fs->base.table;
    t->struct_size = sizeof *t;
    t->user = fs;
    t->open = fs_open;
    t->stat = fs_stat;
    t->access = fs_access;
    t->opendir = fs_opendir;
    t->readdir = fs_readdir;
    t->closedir = fs_closedir;
    t->mkdir = fs_mkdir;
    t->rmdir = fs_rmdir;
    t->unlink = fs_unlink;
    t->rename = fs_rename;
    t->link = fs_link;
    t->symlink = fs_symlink;
    t->readlink = fs_readlink;
    t->chmod = fs_chmod;
    t->utimens = fs_utimens;
    *out = t;
    return 0;
}
