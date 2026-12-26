/* SEVM.Bcl: the syscalls of sevm-urt in the VM of another program. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

#define TEXT_(x) #x
#define TEXT(x) TEXT_(x)
static const char version[] = "sevm-bcl " TEXT(SEVM_VERSION_MAJOR) "." TEXT(SEVM_VERSION_MINOR) "." TEXT(
    SEVM_VERSION_PATCH);

/* The numbers in the public header are those of the PAL. */
#define SAME(name) typedef char same_##name[SEVMBCL_##name == (int)U_##name ? 1 : -1]
SAME(EPERM); SAME(ENOENT); SAME(EIO); SAME(EBADF); SAME(ENOMEM); SAME(EACCES); SAME(EBUSY); SAME(EEXIST);
SAME(EXDEV); SAME(ENOTDIR); SAME(EISDIR); SAME(EINVAL); SAME(EMFILE); SAME(EFBIG); SAME(ENOSPC); SAME(ESPIPE);
SAME(EROFS); SAME(EPIPE); SAME(ENAMETOOLONG); SAME(ENOSYS); SAME(ENOTEMPTY); SAME(ELOOP); SAME(EOVERFLOW);
SAME(EOPNOTSUPP); SAME(WRONLY); SAME(RDWR); SAME(CREAT); SAME(EXCL); SAME(TRUNC); SAME(APPEND);

struct SEVMBcl {
    urt u;
};

uint32_t SEVMBcl_GetAbiVersion(void)
{
    return SEVMBCL_ABI_VERSION;
}

/* Programs without the feature PROCESS get their own data from namespace 4, and nothing of this process. */
static int wanted(const urt* u, const urt_syscall* s)
{
    if (s->ns == 4)
        return s->fn == 0x01 || (s->fn >= 0x03 && s->fn <= 0x09) || (u->features & SEVMBCL_PROCESS);
    if (s->ns == 5 && s->fn == 0x03) /* nanosleep of the scheduler lets other threads run */
        return !(u->features & SEVMBCL_EMULATED_THREADS);
    return (s->ns != 8 && s->ns != 10) || (u->features & SEVMBCL_NET);
}

static SEVM_Status start(urt* u, const SEVMBcl_Config* config)
{
    static const urt_syscall* const tables[] = { urt_core_calls, urt_io_calls,     urt_fs_calls,  urt_process_calls,
                                                 urt_time_calls, urt_atomic_calls, urt_net_calls, urt_info_calls,
                                                 urt_tls_calls };
    int i, r;
    char** args;
    if (config->flags & ~(uint32_t)(SEVMBCL_INHERIT_STDIO | SEVMBCL_NET | SEVMBCL_PROCESS | SEVMBCL_EMULATED_THREADS))
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!(u->env_lock = pal_mutex_new()) || !(u->children_lock = pal_mutex_new()) || !(u->objects_lock = pal_mutex_new()))
        return SEVM_ERR_OUT_OF_MEMORY;
    args = urt_copy_list(config->args);
    u->args = (const char* const*)args;
    u->env = urt_copy_list(config->env);
    if (!args || !u->env)
        return SEVM_ERR_OUT_OF_MEMORY;
    while (args[u->arg_count])
        u->arg_count++;
    for (i = 0; u->env[i]; i++)
        if (!strchr(u->env[i], '=') || u->env[i][0] == '=')
            return SEVM_ERR_INVALID_ARGUMENT;
    r = urt_vfs_init(u, config->mounts, config->mount_count, config->directory);
    if (r < 0)
        return r == -U_EINVAL ? SEVM_ERR_INVALID_ARGUMENT : SEVM_ERR_OUT_OF_MEMORY;
    if ((config->flags & (SEVMBCL_INHERIT_STDIO | SEVMBCL_NET | SEVMBCL_PROCESS)) && pal_init_shared((config->flags & SEVMBCL_NET) != 0) < 0)
        return SEVM_ERR_TRAP;
    if (config->flags & SEVMBCL_EMULATED_THREADS) {
        SEVM_Status s = urt_emulate_threads(u->vm);
        if (s != SEVM_OK)
            return s;
    }
    return urt_bind(u, tables, sizeof tables / sizeof tables[0], wanted);
}

/* Descriptors 0 to 2. Takes the files of `config` in any case. */
static SEVM_Status add_stdio(urt* u, const SEVMBcl_Config* config, SEVM_Status s)
{
    int i;
    if (s == SEVM_OK && urt_files_init(u, (config->flags & SEVMBCL_INHERIT_STDIO) != 0) < 0)
        s = SEVM_ERR_OUT_OF_MEMORY;
    for (i = 0; i < 3; i++) {
        urt_file f;
        memset(&f, 0, sizeof f);
        f.custom = config->stdio[i];
        if (!f.custom.ops)
            continue;
        if (f.custom.ops->struct_size < sizeof *f.custom.ops) {
            s = SEVM_ERR_INVALID_ARGUMENT;
            continue;
        }
        if (s != SEVM_OK) {
            urt_custom_close(f.custom);
            continue;
        }
        if (u->files[i])
            urt_file_close(u, (uint64_t)i);
        if (!(u->files[i] = urt_file_new(u, &f)))
            s = SEVM_ERR_OUT_OF_MEMORY;
    }
    return s;
}

SEVM_Status SEVMBcl_Attach(SEVM* vm, const SEVMBcl_Config* config, SEVMBcl** out)
{
    SEVMBcl_Config defaults;
    SEVMBcl* b;
    SEVM_Status s;
    if (out)
        *out = NULL;
    memset(&defaults, 0, sizeof defaults);
    defaults.struct_size = sizeof defaults;
    if (!config)
        config = &defaults;
    if (config->struct_size < sizeof *config)
        return SEVM_ERR_INVALID_ARGUMENT;
    b = (SEVMBcl*)calloc(1, sizeof *b);
    if (!b) {
        urt none;
        memset(&none, 0, sizeof none);
        return add_stdio(&none, config, SEVM_ERR_OUT_OF_MEMORY);
    }
    b->u.vm = vm;
    b->u.embedded = 1;
    b->u.features = config->flags;
    b->u.version = version;
    s = vm && out ? start(&b->u, config) : SEVM_ERR_INVALID_ARGUMENT;
    s = add_stdio(&b->u, config, s);
    if (s != SEVM_OK) {
        const urt_binding* at = b->u.bindings;
        for (; at && at->call; at++) /* nothing may refer to `b` any more */
            SEVM_SetSyscall(vm, at->call->ns, at->call->fn, NULL, NULL);
        SEVMBcl_Free(b);
        return s;
    }
    *out = b;
    return SEVM_OK;
}

void SEVMBcl_Free(SEVMBcl* b)
{
    urt* u;
    if (!b)
        return;
    u = &b->u;
    if (u->objects_lock) {
        urt_object* o;
        while ((o = urt_object_any(u)) != NULL) { /* only sessions of TLS */
            urt_object_remove(u, (uint64_t)o->handle, OBJ_ANY, &o);
            urt_secure_free(o);
        }
        free(u->slots);
        pal_mutex_free(u->objects_lock);
    }
    urt_children_free(u);
    urt_files_free(u);
    urt_vfs_free(u);
    pal_free_list(u->env);
    pal_free_list((char**)(uintptr_t)u->args);
    if (u->env_lock)
        pal_mutex_free(u->env_lock);
    if (u->children_lock)
        pal_mutex_free(u->children_lock);
    free(u->bindings);
    free(b);
}

/* ---- Files for hosts --------------------------------------------------------------------- */

static int usable(const SEVMBcl_FileSystem* fs, const char* path)
{
    return fs && path && fs->struct_size >= sizeof *fs && fs->open;
}

int64_t SEVMBcl_WriteFile(const SEVMBcl_FileSystem* fs, const char* path, const void* bytes, size_t length)
{
    SEVMBcl_File f = { NULL, NULL };
    int64_t r, closed;
    size_t done = 0;
    if (!usable(fs, path) || (!bytes && length))
        return -U_EINVAL;
    r = fs->open(fs->user, path, U_WRONLY | U_CREAT | U_TRUNC, 0666 & ~022, &f);
    if (r < 0)
        return r;
    if (!f.ops || !f.ops->write)
        r = -U_EIO;
    while (r >= 0 && done < length) {
        r = f.ops->write(f.data, (const uint8_t*)bytes + done, length - done);
        if (r == 0 || r > (int64_t)(length - done))
            r = -U_EIO;
        if (r > 0)
            done += (size_t)r;
    }
    closed = f.ops ? urt_custom_close(f) : 0;
    return r < 0 ? r : closed < 0 ? closed : (int64_t)length;
}

int64_t SEVMBcl_ReadFile(const SEVMBcl_FileSystem* fs, const char* path, void** out)
{
    SEVMBcl_File f = { NULL, NULL };
    size_t n = 0, capacity = 4096;
    uint8_t* p = NULL;
    int64_t r;
    if (!out || !usable(fs, path))
        return -U_EINVAL;
    *out = NULL;
    r = fs->open(fs->user, path, 0, 0, &f);
    if (r < 0)
        return r;
    if (!f.ops || !f.ops->read)
        r = -U_EIO;
    while (r >= 0) {
        uint8_t* bigger = (uint8_t*)realloc(p, capacity + 1);
        if (!bigger) {
            r = -U_ENOMEM;
            break;
        }
        p = bigger;
        r = f.ops->read(f.data, p + n, capacity - n);
        if (r > (int64_t)(capacity - n))
            r = -U_EIO;
        if (r <= 0)
            break;
        n += (size_t)r;
        if (n == capacity)
            capacity *= 2;
    }
    if (f.ops)
        urt_custom_close(f);
    if (r < 0) {
        free(p);
        return r;
    }
    p[n] = 0;
    *out = p;
    return (int64_t)n;
}

void SEVMBcl_FreeBytes(void* bytes)
{
    free(bytes);
}
