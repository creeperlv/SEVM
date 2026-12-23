/* Files in memory. One lock for all; every function takes it. */
#include "fs_builtin.h"

#include <stdlib.h>
#include <string.h>

typedef struct node {
    struct node *parent, *child, *next;
    char* name;
    uint8_t* data;
    size_t size, capacity; /* data[size..capacity] is not initialised */
    uint32_t mode, open;   /* open: files that use it, also after it was removed */
    uint64_t number;
    int64_t atime, mtime, ctime;
} node;

typedef struct memory_fs {
    builtin_fs base;
    uint64_t limit, used, last_number;
    node* root;
} memory_fs;

typedef struct memory_file {
    memory_fs* fs;
    node* n;
    int64_t position;
    uint32_t flags;
} memory_file;

typedef struct memory_dir {
    char** names;
    size_t next;
} memory_dir;

static int64_t now(void)
{
    int64_t t = 0;
    pal_clock(0, &t);
    return t;
}

static int is_dir(const node* n)
{
    return (n->mode & U_DIR) != 0;
}

/* Counts `n` more bytes, or says that they do not fit. */
static int charge(memory_fs* fs, uint64_t n)
{
    if (fs->limit && (n > fs->limit || fs->used > fs->limit - n))
        return -U_ENOSPC;
    fs->used += n;
    return 0;
}

static void node_free(memory_fs* fs, node* n)
{
    fs->used -= sizeof *n + strlen(n->name) + 1 + n->capacity;
    free(n->name);
    free(n->data);
    free(n);
}

static int node_new(memory_fs* fs, const char* name, size_t length, uint32_t mode, node** out)
{
    node* n;
    int e = charge(fs, sizeof *n + length + 1);
    if (e < 0)
        return e;
    n = (node*)calloc(1, sizeof *n);
    if (!n || !(n->name = (char*)malloc(length + 1))) {
        free(n);
        fs->used -= sizeof *n + length + 1;
        return -U_ENOMEM;
    }
    memcpy(n->name, name, length);
    n->name[length] = 0;
    n->mode = mode;
    n->number = ++fs->last_number;
    n->atime = n->mtime = n->ctime = now();
    *out = n;
    return 0;
}

static void attach(node* parent, node* n)
{
    n->parent = parent;
    n->next = parent->child;
    parent->child = n;
    parent->mtime = parent->ctime = now();
}

static void detach(node* n)
{
    node** at = &n->parent->child;
    while (*at != n)
        at = &(*at)->next;
    *at = n->next;
    n->parent->mtime = n->parent->ctime = now();
    n->parent = n->next = NULL;
}

/* After detach. */
static void drop(memory_fs* fs, node* n)
{
    if (!n->open)
        node_free(fs, n);
}

/* Finds the node of a path. If only the last part is missing, *out is NULL and `parent` and `name` are set. */
static int find(memory_fs* fs, const char* path, node** out, node** parent, const char** name)
{
    node* n = fs->root;
    *out = NULL;
    if (parent)
        *parent = NULL;
    while (*path == '/' && path[1]) {
        size_t length = strcspn(++path, "/");
        node* c;
        if (!is_dir(n))
            return -U_ENOTDIR;
        for (c = n->child; c && (strncmp(c->name, path, length) || c->name[length]);)
            c = c->next;
        if (!c) {
            if (path[length] || !parent)
                return -U_ENOENT;
            *parent = n;
            *name = path;
            return 0;
        }
        n = c;
        path += length;
    }
    *out = n;
    return 0;
}

#define FS(fs, user)                      \
    memory_fs* fs = (memory_fs*)user;     \
    int64_t r;                            \
    pal_mutex_lock(fs->base.lock)
#define DONE(fs)                          \
    pal_mutex_unlock(fs->base.lock);      \
    return r

/* ---- Open files -------------------------------------------------------------------- */

/* Makes the file `size` bytes long. New bytes are 0. */
static int resize(memory_fs* fs, node* n, uint64_t size)
{
    if (!size) {
        fs->used -= n->capacity;
        free(n->data);
        n->data = NULL;
        n->size = n->capacity = 0;
        return 0;
    }
    if (size > n->capacity) {
        uint64_t capacity = (uint64_t)n->capacity * 2, room;
        uint8_t* p;
        if (capacity < size)
            capacity = size;
        if (capacity < 64)
            capacity = 64;
        if (fs->limit) { /* what is left, if that is less than twice the size */
            room = fs->limit > fs->used ? fs->limit - fs->used : 0;
            if (capacity - n->capacity > room)
                capacity = room > size - n->capacity ? n->capacity + room : size;
        }
        if (size > SIZE_MAX / 4 || capacity > SIZE_MAX / 2)
            return -U_EFBIG;
        if (charge(fs, capacity - n->capacity) < 0)
            return -U_ENOSPC;
        p = (uint8_t*)realloc(n->data, (size_t)capacity);
        if (!p) {
            fs->used -= capacity - n->capacity;
            return -U_ENOMEM;
        }
        n->data = p;
        n->capacity = (size_t)capacity;
    }
    if (size > n->size)
        memset(n->data + n->size, 0, (size_t)size - n->size);
    n->size = (size_t)size;
    return 0;
}

static int64_t read_at(memory_file* f, void* p, size_t length, int64_t offset)
{
    node* n = f->n;
    if ((f->flags & 3) == U_WRONLY)
        return -U_EBADF;
    if (offset < 0)
        return -U_EINVAL;
    if ((uint64_t)offset >= n->size)
        return 0;
    if (length > n->size - (size_t)offset)
        length = n->size - (size_t)offset;
    if (length)
        memcpy(p, n->data + offset, length);
    n->atime = now();
    return (int64_t)length;
}

static int64_t write_at(memory_file* f, const void* p, size_t length, int64_t offset)
{
    node* n = f->n;
    int e;
    if (!(f->flags & 3))
        return -U_EBADF;
    if (offset < 0)
        return -U_EINVAL;
    if (!length)
        return 0;
    if (length > (uint64_t)INT64_MAX - (uint64_t)offset)
        return -U_EFBIG;
    if ((uint64_t)offset + length > n->size && (e = resize(f->fs, n, (uint64_t)offset + length)) < 0)
        return e;
    memcpy(n->data + offset, p, length);
    n->mtime = n->ctime = now();
    return (int64_t)length;
}

#define FILE_(f, user)                      \
    memory_file* f = (memory_file*)user;    \
    int64_t r;                              \
    pal_mutex_lock(f->fs->base.lock)

static int64_t file_read(void* user, void* p, size_t length)
{
    FILE_(f, user);
    r = read_at(f, p, length, f->position);
    if (r > 0)
        f->position += r;
    DONE(f->fs);
}

static int64_t file_write(void* user, const void* p, size_t length)
{
    FILE_(f, user);
    if (f->flags & U_APPEND)
        f->position = (int64_t)f->n->size;
    r = write_at(f, p, length, f->position);
    if (r > 0)
        f->position += r;
    DONE(f->fs);
}

static int64_t file_pread(void* user, void* p, size_t length, int64_t offset)
{
    FILE_(f, user);
    r = read_at(f, p, length, offset);
    DONE(f->fs);
}

static int64_t file_pwrite(void* user, const void* p, size_t length, int64_t offset)
{
    FILE_(f, user);
    r = write_at(f, p, length, offset);
    DONE(f->fs);
}

static int64_t file_seek(void* user, int64_t offset, int32_t whence)
{
    int64_t base;
    FILE_(f, user);
    base = whence == 0 ? 0 : whence == 1 ? f->position : (int64_t)f->n->size;
    if (whence < 0 || whence > 2 || (offset < 0 && base + offset < 0) || (offset > 0 && base > INT64_MAX - offset))
        r = -U_EINVAL;
    else
        r = f->position = base + offset;
    DONE(f->fs);
}

static int64_t file_truncate(void* user, int64_t length)
{
    FILE_(f, user);
    r = !(f->flags & 3) || length < 0 ? -U_EINVAL : resize(f->fs, f->n, (uint64_t)length);
    if (r == 0)
        f->n->mtime = f->n->ctime = now();
    DONE(f->fs);
}

static void put_stat(const node* n, SEVMBcl_Stat* out)
{
    memset(out, 0, sizeof *out);
    out->ino = n->number;
    out->mode = n->mode;
    out->nlink = n->parent || !n->name[0] ? 1 : 0;
    out->size = (int64_t)n->size;
    out->atime_ns = n->atime;
    out->mtime_ns = n->mtime;
    out->ctime_ns = n->ctime;
}

static int64_t file_stat(void* user, SEVMBcl_Stat* out)
{
    FILE_(f, user);
    put_stat(f->n, out);
    r = 0;
    DONE(f->fs);
}

static int64_t file_close(void* user)
{
    memory_file* f = (memory_file*)user;
    memory_fs* fs = f->fs;
    pal_mutex_lock(fs->base.lock);
    if (--f->n->open == 0 && !f->n->parent)
        node_free(fs, f->n);
    pal_mutex_unlock(fs->base.lock);
    free(f);
    return 0;
}

static const SEVMBcl_FileOps file_ops = { sizeof(SEVMBcl_FileOps), 0, file_read, file_write, file_seek, file_pread,
                                          file_pwrite, file_truncate, NULL, file_stat, NULL, file_close };

/* ---- Paths ----------------------------------------------------------------------------- */

static int64_t open_node(memory_fs* fs, const char* path, uint32_t flags, uint32_t mode, node** out)
{
    node *n, *parent;
    const char* name;
    int e = find(fs, path, &n, flags & U_CREAT ? &parent : NULL, &name);
    if (e < 0)
        return e;
    if (!n) {
        e = node_new(fs, name, strlen(name), U_REG | (mode & 0777), &n);
        if (e < 0)
            return e;
        attach(parent, n);
    } else if ((flags & (U_CREAT | U_EXCL)) == (U_CREAT | U_EXCL)) {
        return -U_EEXIST;
    } else if (is_dir(n)) {
        return -U_EISDIR;
    } else if ((flags & 3) && !(n->mode & 0200)) {
        return -U_EACCES;
    } else if ((flags & U_TRUNC) && (flags & 3)) {
        resize(fs, n, 0);
        n->mtime = n->ctime = now();
    }
    *out = n;
    return 0;
}

static int64_t fs_open(void* user, const char* path, uint32_t flags, uint32_t mode, SEVMBcl_File* out)
{
    memory_file* f = (memory_file*)calloc(1, sizeof *f);
    FS(fs, user);
    r = f ? open_node(fs, path, flags, mode, &f->n) : -U_ENOMEM;
    if (r == 0) {
        f->n->open++;
        f->fs = fs;
        f->flags = flags;
        out->ops = &file_ops;
        out->data = f;
    } else {
        free(f);
    }
    DONE(fs);
}

static int64_t fs_stat(void* user, const char* path, int32_t follow, SEVMBcl_Stat* out)
{
    node* n;
    FS(fs, user);
    (void)follow;
    r = find(fs, path, &n, NULL, NULL);
    if (r == 0)
        put_stat(n, out);
    DONE(fs);
}

static int64_t fs_mkdir(void* user, const char* path, uint32_t mode)
{
    node *n, *parent;
    const char* name;
    FS(fs, user);
    r = find(fs, path, &n, &parent, &name);
    if (r == 0 && n)
        r = -U_EEXIST;
    if (r == 0)
        r = node_new(fs, name, strlen(name), U_DIR | (mode & 0777), &n);
    if (r == 0)
        attach(parent, n);
    DONE(fs);
}

static int64_t fs_rmdir(void* user, const char* path)
{
    node* n;
    FS(fs, user);
    r = find(fs, path, &n, NULL, NULL);
    if (r == 0)
        r = !is_dir(n) ? -U_ENOTDIR : n->child ? -U_ENOTEMPTY : n == fs->root ? -U_EBUSY : 0;
    if (r == 0) {
        detach(n);
        drop(fs, n);
    }
    DONE(fs);
}

static int64_t fs_unlink(void* user, const char* path)
{
    node* n;
    FS(fs, user);
    r = find(fs, path, &n, NULL, NULL);
    if (r == 0 && is_dir(n))
        r = -U_EISDIR;
    if (r == 0) {
        detach(n);
        drop(fs, n);
    }
    DONE(fs);
}

static int64_t rename_node(memory_fs* fs, const char* from, const char* to)
{
    node *n, *target = NULL, *parent = NULL, *at;
    const char* name = NULL;
    char* copy;
    size_t length;
    int e = find(fs, from, &n, NULL, NULL);
    if (e == 0)
        e = find(fs, to, &target, &parent, &name);
    if (e < 0)
        return e;
    if (n == target)
        return 0;
    if (n == fs->root || target == fs->root)
        return -U_EBUSY;
    if (target) {
        if (is_dir(target) != is_dir(n))
            return is_dir(target) ? -U_EISDIR : -U_ENOTDIR;
        if (target->child)
            return -U_ENOTEMPTY;
        parent = target->parent;
        name = target->name;
    }
    for (at = parent; at; at = at->parent)
        if (at == n)
            return -U_EINVAL; /* into itself */
    length = strlen(name);
    e = charge(fs, length + 1);
    if (e < 0)
        return e;
    copy = (char*)malloc(length + 1);
    if (!copy) {
        fs->used -= length + 1;
        return -U_ENOMEM;
    }
    memcpy(copy, name, length + 1);
    if (target) {
        detach(target);
        drop(fs, target);
    }
    detach(n);
    fs->used -= strlen(n->name) + 1;
    free(n->name);
    n->name = copy;
    attach(parent, n);
    n->ctime = now();
    return 0;
}

static int64_t fs_rename(void* user, const char* from, const char* to)
{
    FS(fs, user);
    r = rename_node(fs, from, to);
    DONE(fs);
}

static int64_t fs_chmod(void* user, const char* path, uint32_t mode)
{
    node* n;
    FS(fs, user);
    r = find(fs, path, &n, NULL, NULL);
    if (r == 0) {
        n->mode = (n->mode & 0xF000) | (mode & 0777);
        n->ctime = now();
    }
    DONE(fs);
}

static int64_t fs_utimens(void* user, const char* path, int64_t atime_ns, int64_t mtime_ns)
{
    node* n;
    FS(fs, user);
    r = find(fs, path, &n, NULL, NULL);
    if (r == 0) {
        n->atime = atime_ns;
        n->mtime = mtime_ns;
        n->ctime = now();
    }
    DONE(fs);
}

/* The names are copied, so changes during the listing do no harm. */
static int64_t fs_opendir(void* user, const char* path, void** out)
{
    memory_dir* d = (memory_dir*)calloc(1, sizeof *d);
    node *n = NULL, *c;
    size_t count = 1;
    FS(fs, user);
    r = d ? find(fs, path, &n, NULL, NULL) : -U_ENOMEM;
    if (r == 0 && !is_dir(n))
        r = -U_ENOTDIR;
    if (r == 0) {
        for (c = n->child; c; c = c->next)
            count++;
        d->names = (char**)calloc(count, sizeof *d->names);
        if (!d->names)
            r = -U_ENOMEM;
        for (c = n->child, count = 0; r == 0 && c; c = c->next) {
            size_t length = strlen(c->name) + 1;
            char* name = (char*)malloc(length);
            if (!name)
                r = -U_ENOMEM;
            else
                d->names[count++] = (char*)memcpy(name, c->name, length);
        }
    }
    if (r == 0) {
        *out = d;
    } else if (d) {
        pal_free_list(d->names);
        free(d);
    }
    DONE(fs);
}

static int64_t fs_readdir(void* user, void* dir, char* name, size_t capacity)
{
    memory_dir* d = (memory_dir*)dir;
    size_t length;
    int64_t r = 0;
    memory_fs* fs = (memory_fs*)user;
    pal_mutex_lock(fs->base.lock);
    if (d->names[d->next]) {
        length = strlen(d->names[d->next]);
        r = (int64_t)length;
        if (length <= capacity)
            memcpy(name, d->names[d->next++], length);
    }
    DONE(fs);
}

static void fs_closedir(void* user, void* dir)
{
    memory_dir* d = (memory_dir*)dir;
    (void)user;
    pal_free_list(d->names);
    free(d);
}

static void destroy(builtin_fs* base)
{
    memory_fs* fs = (memory_fs*)base;
    node* n = fs->root;
    while (n) { /* the deepest first */
        node* parent = n->parent;
        if (n->child) {
            n = n->child;
            continue;
        }
        if (parent)
            parent->child = n->next;
        node_free(fs, n);
        n = parent;
    }
    pal_mutex_free(base->lock);
    free(fs);
}

int64_t SEVMBcl_NewMemoryFileSystem(uint64_t limit, SEVMBcl_FileSystem** out)
{
    memory_fs* fs = (memory_fs*)calloc(1, sizeof *fs);
    SEVMBcl_FileSystem* t;
    if (!out) {
        free(fs);
        return -U_EINVAL;
    }
    *out = NULL;
    if (!fs)
        return -U_ENOMEM;
    if (!(fs->base.lock = pal_mutex_new()) || node_new(fs, "", 0, U_DIR | 0755, &fs->root) < 0) {
        if (fs->base.lock)
            pal_mutex_free(fs->base.lock);
        free(fs);
        return -U_ENOMEM;
    }
    if (limit) /* besides the root */
        fs->limit = limit > UINT64_MAX - fs->used ? UINT64_MAX : limit + fs->used;
    fs->base.destroy = destroy;
    t = &fs->base.table;
    t->struct_size = sizeof *t;
    t->user = fs;
    t->open = fs_open;
    t->stat = fs_stat;
    t->opendir = fs_opendir;
    t->readdir = fs_readdir;
    t->closedir = fs_closedir;
    t->mkdir = fs_mkdir;
    t->rmdir = fs_rmdir;
    t->unlink = fs_unlink;
    t->rename = fs_rename;
    t->chmod = fs_chmod;
    t->utimens = fs_utimens;
    *out = t;
    return 0;
}

void SEVMBcl_FreeFileSystem(SEVMBcl_FileSystem* fs)
{
    if (fs)
        ((builtin_fs*)fs->user)->destroy((builtin_fs*)fs->user);
}
