/* Guest descriptors: small numbers for reference-counted files. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

#define MAX_FILES 65536u

static urt_file* file_new(pal_file* pal)
{
    urt_file* f = (urt_file*)calloc(1, sizeof *f);
    if (f && pal_file_kind(pal) == PAL_DIR && !(f->dir_lock = pal_mutex_new())) {
        free(f);
        f = NULL;
    }
    if (!f) {
        pal_close(pal);
        return NULL;
    }
    f->refs = 1;
    f->pal = pal;
    return f;
}

static void file_free(urt_file* f)
{
    pal_close(f->pal);
    if (f->dir_lock)
        pal_mutex_free(f->dir_lock);
    free(f->pending.p);
    free(f);
}

void urt_file_unref(urt* u, urt_file* f)
{
    int last;
    pal_mutex_lock(u->files_lock);
    last = --f->refs == 0;
    pal_mutex_unlock(u->files_lock);
    if (last)
        file_free(f);
}

/* Lock held. */
static int grow(urt* u, uint32_t needed)
{
    uint32_t n = u->file_count ? u->file_count : 16;
    urt_file** p;
    if (needed <= u->file_count)
        return 0;
    if (needed > MAX_FILES)
        return -U_EMFILE;
    while (n < needed)
        n *= 2;
    p = (urt_file**)realloc(u->files, n * sizeof *p);
    if (!p)
        return -U_ENOMEM;
    memset(p + u->file_count, 0, (n - u->file_count) * sizeof *p);
    u->files = p;
    u->file_count = n;
    return 0;
}

/* Lock held. Stores a reference that the caller owns. */
static int64_t insert(urt* u, urt_file* f)
{
    uint32_t i = 0;
    int e;
    while (i < u->file_count && u->files[i])
        i++;
    e = grow(u, i + 1);
    if (e < 0)
        return e;
    u->files[i] = f;
    return i;
}

int urt_files_init(urt* u)
{
    int i;
    u->files_lock = pal_mutex_new();
    if (!u->files_lock || grow(u, 3) < 0)
        return -U_ENOMEM;
    for (i = 0; i < 3; i++) {
        pal_file* f;
        if (pal_std(i, &f) == 0 && !(u->files[i] = file_new(f)))
            return -U_ENOMEM;
    }
    return 0;
}

void urt_files_free(urt* u)
{
    uint32_t i;
    for (i = 0; i < u->file_count; i++)
        if (u->files[i])
            urt_file_unref(u, u->files[i]);
    free(u->files);
    if (u->files_lock)
        pal_mutex_free(u->files_lock);
}

/* Lock held. */
static urt_file* at(urt* u, uint64_t fd)
{
    return fd < u->file_count ? u->files[fd] : NULL;
}

urt_file* urt_file_ref(urt* u, uint64_t fd)
{
    urt_file* f;
    pal_mutex_lock(u->files_lock);
    f = at(u, fd);
    if (f)
        f->refs++;
    pal_mutex_unlock(u->files_lock);
    return f;
}

urt_file* urt_file_get(urt_call* c, uint64_t fd)
{
    urt_file* f;
    if (c->file_count == URT_MAX_HOLDS)
        abort();
    f = urt_file_ref(c->u, fd);
    if (f)
        c->files[c->file_count++] = f;
    else
        c->err = -U_EBADF;
    return f;
}

pal_file* urt_file_of(urt_call* c, uint64_t fd)
{
    urt_file* f = urt_file_get(c, fd);
    return f ? f->pal : NULL;
}

int64_t urt_file_add(urt* u, pal_file* pal)
{
    urt_file* f = file_new(pal);
    int64_t fd;
    if (!f)
        return -U_ENOMEM;
    pal_mutex_lock(u->files_lock);
    fd = insert(u, f);
    pal_mutex_unlock(u->files_lock);
    if (fd < 0)
        file_free(f);
    return fd;
}

int64_t urt_file_close(urt* u, uint64_t fd)
{
    urt_file* f;
    pal_mutex_lock(u->files_lock);
    f = at(u, fd);
    if (f)
        u->files[fd] = NULL;
    pal_mutex_unlock(u->files_lock);
    if (!f)
        return -U_EBADF;
    urt_file_unref(u, f);
    return 0;
}

int64_t urt_file_dup(urt* u, uint64_t fd)
{
    int64_t result = -U_EBADF;
    urt_file* f;
    pal_mutex_lock(u->files_lock);
    f = at(u, fd);
    if (f) {
        result = insert(u, f);
        if (result >= 0)
            f->refs++;
    }
    pal_mutex_unlock(u->files_lock);
    return result;
}

int64_t urt_file_dup2(urt* u, uint64_t from, uint64_t to)
{
    urt_file *f, *old = NULL;
    int64_t result;
    pal_mutex_lock(u->files_lock);
    f = at(u, from);
    result = !f || to >= MAX_FILES ? -U_EBADF : grow(u, (uint32_t)to + 1);
    if (result >= 0) {
        result = (int64_t)to;
        if (from != to) {
            old = u->files[to];
            u->files[to] = f;
            f->refs++;
        }
    }
    pal_mutex_unlock(u->files_lock);
    if (old)
        urt_file_unref(u, old);
    return result;
}
