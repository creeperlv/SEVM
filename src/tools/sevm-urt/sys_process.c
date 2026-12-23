/* 0x0004 process */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

typedef struct urt_child {
    int64_t pid;
    pal_child* pal;
    int waiting; /* a thread is in pal_wait */
    struct urt_child* next;
} urt_child;

static int64_t sys_getpid(urt_call* c)
{
    (void)c;
    return pal_getpid();
}

static int64_t sys_getppid(urt_call* c)
{
    (void)c;
    return pal_getppid();
}

/* ---- Variables --------------------------------------------------------------------- */

char** urt_copy_list(const char* const* from)
{
    size_t n = 0, i;
    char** list;
    while (from && from[n])
        n++;
    list = (char**)calloc(n + 1, sizeof *list);
    for (i = 0; list && i < n; i++) {
        size_t size = strlen(from[i]) + 1;
        list[i] = (char*)malloc(size);
        if (!list[i]) {
            pal_free_list(list);
            return NULL;
        }
        memcpy(list[i], from[i], size);
    }
    return list;
}

/* Those of an embedded program. env_lock is held. */
static char** env_find(urt* u, const char* name)
{
    size_t n = strlen(name);
    char** at = u->env;
    while (*at && (strncmp(*at, name, n) || (*at)[n] != '='))
        at++;
    return at;
}

static int env_get(urt* u, const char* name, pal_text* out)
{
    const char* v = *env_find(u, name);
    if (!v)
        return -U_ENOENT;
    v += strlen(name) + 1;
    out->n = strlen(v);
    out->p = (char*)malloc(out->n + 1);
    if (!out->p)
        return -U_ENOMEM;
    memcpy(out->p, v, out->n + 1);
    return 0;
}

static int env_set(urt* u, const char* name, const char* value)
{
    char **at = env_find(u, name), *text;
    size_t i = (size_t)(at - u->env), n = strlen(name), size;
    if (!value) {
        if (*at) {
            free(*at);
            do
                at[0] = at[1];
            while (*at++);
        }
        return 0;
    }
    size = n + strlen(value) + 2;
    text = (char*)malloc(size);
    if (!text)
        return -U_ENOMEM;
    memcpy(text, name, n);
    text[n] = '=';
    memcpy(text + n + 1, value, size - n - 1);
    if (*at)
        free(*at);
    else {
        char** bigger = (char**)realloc(u->env, (i + 2) * sizeof *bigger);
        if (!bigger) {
            free(text);
            return -U_ENOMEM;
        }
        u->env = bigger;
        u->env[i + 1] = NULL;
    }
    u->env[i] = text;
    return 0;
}

/* NULL if the name cannot be a variable name. */
static const char* variable_name(urt_call* c)
{
    const char* name = urt_string(c, 0);
    if (name && (!*name || strchr(name, '='))) {
        c->err = -U_EINVAL;
        return NULL;
    }
    return name;
}

static int64_t sys_getenv(urt_call* c)
{
    pal_text t = { NULL, 0 };
    const char* name = variable_name(c);
    int r;
    if (!name)
        return c->err;
    pal_mutex_lock(c->u->env_lock);
    r = c->u->env ? env_get(c->u, name, &t) : pal_getenv(name, &t);
    pal_mutex_unlock(c->u->env_lock);
    return urt_out_text(c, 2, r, &t);
}

static int64_t set_variable(urt_call* c, int remove)
{
    const char *name = variable_name(c), *value;
    int r;
    if (!name)
        return c->err;
    value = remove ? NULL : urt_string(c, 2);
    if (!remove && !value)
        return c->err;
    pal_mutex_lock(c->u->env_lock);
    r = c->u->env ? env_set(c->u, name, value) : pal_setenv(name, value);
    pal_mutex_unlock(c->u->env_lock);
    return r;
}

static int64_t sys_setenv(urt_call* c) { return set_variable(c, 0); }
static int64_t sys_unsetenv(urt_call* c) { return set_variable(c, 1); }

static int64_t environment(urt_call* c, int get)
{
    char** list;
    uint64_t n = 0;
    int64_t r;
    pal_mutex_lock(c->u->env_lock);
    list = c->u->env ? urt_copy_list((const char* const*)c->u->env) : pal_environ();
    pal_mutex_unlock(c->u->env_lock);
    if (!list)
        return -U_ENOMEM;
    while (list[n])
        n++;
    if (!get)
        r = (int64_t)n;
    else if (c->a[0] >= n)
        r = -U_EINVAL;
    else
        r = urt_out_string(c, 1, list[c->a[0]], strlen(list[c->a[0]]));
    pal_free_list(list);
    return r;
}

static int64_t sys_env_count(urt_call* c) { return environment(c, 0); }
static int64_t sys_env_get(urt_call* c) { return environment(c, 1); }

static int64_t sys_getcwd(urt_call* c)
{
    pal_text t = { NULL, 0 };
    return urt_out_text(c, 0, urt_getcwd(c, &t), &t);
}

static int64_t sys_chdir(urt_call* c)
{
    const char* path = urt_string(c, 0);
    return path ? urt_chdir(c, path) : c->err;
}

/* Splits NUL-terminated strings into a list. */
static const char* const* string_list(urt_call* c, uint64_t ptr, uint32_t length)
{
    const char* in = (const char*)urt_in(c, ptr, length);
    char* copy;
    const char** list;
    size_t i, n = 0;
    if (!in)
        return NULL;
    copy = (char*)urt_keep(c, malloc((size_t)length + 1));
    if (!copy)
        return NULL;
    memcpy(copy, in, length);
    if (length && copy[length - 1]) {
        c->err = -U_EINVAL;
        return NULL;
    }
    for (i = 0; i < length; i++)
        n += !copy[i];
    list = (const char**)urt_keep(c, calloc(n + 1, sizeof *list));
    if (!list)
        return NULL;
    for (i = 0, n = 0; i < length; i += strlen(copy + i) + 1)
        list[n++] = copy + i;
    return list;
}

static int64_t sys_spawn(urt_call* c)
{
    const uint8_t* d = (const uint8_t*)urt_in(c, c->a[0], 72);
    uint8_t desc[72];
    pal_spawn_args a;
    pal_file* null_file = NULL;
    urt_child* child;
    int64_t pid;
    uint32_t flags;
    int i;
    if (!d)
        return c->err;
    if (c->u->options.no_processes)
        return -U_EPERM;
    memcpy(desc, d, sizeof desc);
    memset(&a, 0, sizeof a);
    flags = urt_rd32(desc + 12);
    if ((flags & ~3u) || urt_rd32(desc + 28) || urt_rd32(desc + 68))
        return -U_EINVAL;
    a.search_path = flags & 1;
    if (!(a.path = urt_string_at(c, urt_rd64(desc), urt_rd32(desc + 8))) ||
        !(a.args = string_list(c, urt_rd64(desc + 16), urt_rd32(desc + 24))) ||
        ((flags & 2) && !(a.env = string_list(c, urt_rd64(desc + 32), urt_rd32(desc + 40)))) ||
        (urt_rd64(desc + 48) &&
         !(a.cwd = urt_string_at(c, urt_rd64(desc + 48), urt_rd32(desc + 44)))))
        return c->err;
    for (i = 0; i < 3; i++) {
        int32_t fd = (int32_t)urt_rd32(desc + 56 + i * 4);
        pal_kind kind;
        if (fd < -1)
            return -U_EBADF;
        a.std[i] = urt_file_of(c, fd == -1 ? (uint64_t)i : (uint64_t)fd);
        if (!a.std[i] && (fd != -1 || c->err == -U_ENOTSOCK))
            return c->err == -U_ENOTSOCK ? -U_EINVAL : c->err; /* not a file of the system */
        if (!a.std[i])
            continue;
        kind = pal_file_kind(a.std[i]);
        if (kind == PAL_DIR || kind == PAL_SIGNAL)
            return -U_EINVAL;
    }
    child = (urt_child*)calloc(1, sizeof *child);
    if (!child)
        return -U_ENOMEM;
    pid = 0;
    for (i = 0; i < 3; i++) { /* inherited, but closed in this program */
        if (!a.std[i] && !null_file)
            pid = pal_null(&null_file);
        if (!a.std[i])
            a.std[i] = null_file;
    }
    if (pid == 0) {
        urt_block(c);
        pal_mutex_lock(c->u->env_lock);
        pid = pal_spawn(&a, &child->pal);
        pal_mutex_unlock(c->u->env_lock);
        urt_unblock(c);
    }
    if (null_file)
        pal_close(null_file);
    if (pid < 0) {
        free(child);
        return pid;
    }
    child->pid = pid;
    pal_mutex_lock(c->u->children_lock);
    child->next = c->u->children;
    c->u->children = child;
    pal_mutex_unlock(c->u->children_lock);
    return pid;
}

static int64_t sys_waitpid(urt_call* c)
{
    uint8_t* out = NULL;
    urt_child **link, *child;
    int32_t status = 0;
    int r;
    if (c->a[2] > 1)
        return -U_EINVAL;
    if (c->a[1] && !(out = (uint8_t*)urt_out(c, c->a[1], 4)))
        return c->err;
    pal_mutex_lock(c->u->children_lock);
    for (child = c->u->children; child && child->pid != (int64_t)c->a[0];)
        child = child->next;
    if (child && child->waiting)
        child = NULL;
    if (child)
        child->waiting = 1;
    pal_mutex_unlock(c->u->children_lock);
    if (!child)
        return -U_ECHILD;
    urt_block(c);
    r = pal_wait(child->pal, c->a[2] == 0, &status);
    urt_unblock(c);
    pal_mutex_lock(c->u->children_lock);
    child->waiting = 0;
    if (r != 0) {
        for (link = &c->u->children; *link != child;)
            link = &(*link)->next;
        *link = child->next;
    }
    pal_mutex_unlock(c->u->children_lock);
    if (r == 0)
        return 0;
    pal_child_free(child->pal);
    free(child);
    if (r < 0)
        return r;
    if (out)
        urt_wr32(out, (uint32_t)status);
    return (int64_t)c->a[0];
}

void urt_children_free(urt* u)
{
    while (u->children) {
        urt_child* child = u->children;
        u->children = child->next;
        pal_child_free(child->pal);
        free(child);
    }
}

static int64_t sys_kill(urt_call* c)
{
    int64_t pid = (int64_t)c->a[0];
    if (c->u->options.no_processes)
        return -U_EPERM;
    return pid <= 0 || pid > INT32_MAX * INT64_C(2) || c->a[1] > 31 ? -U_EINVAL
                                                                    : pal_kill(pid, (int)c->a[1]);
}

static int64_t sys_sig_open(urt_call* c)
{
    pal_file* f;
    int r;
    if (!c->a[0] || c->a[0] > UINT32_MAX)
        return -U_EINVAL;
    r = pal_sig_open((uint32_t)c->a[0], &f);
    return r < 0 ? r : urt_file_add(c->u, f);
}

static int64_t sys_getuid(urt_call* c)
{
    (void)c;
    return pal_getuid();
}

static int64_t sys_getgid(urt_call* c)
{
    (void)c;
    return pal_getgid();
}

const urt_syscall urt_process_calls[] = {
    { 4, 0x01, 0, "process.getpid", sys_getpid },
    { 4, 0x02, 0, "process.getppid", sys_getppid },
    { 4, 0x03, 4, "process.getenv", sys_getenv },
    { 4, 0x04, 4, "process.setenv", sys_setenv },
    { 4, 0x05, 2, "process.unsetenv", sys_unsetenv },
    { 4, 0x06, 0, "process.env_count", sys_env_count },
    { 4, 0x07, 3, "process.env_get", sys_env_get },
    { 4, 0x08, 2, "process.getcwd", sys_getcwd },
    { 4, 0x09, 2, "process.chdir", sys_chdir },
    { 4, 0x0A, 1, "process.spawn", sys_spawn },
    { 4, 0x0B, 3, "process.waitpid", sys_waitpid },
    { 4, 0x0C, 2, "process.kill", sys_kill },
    { 4, 0x0D, 1, "process.sig_open", sys_sig_open },
    { 4, 0x0E, 0, "process.getuid", sys_getuid },
    { 4, 0x0F, 0, "process.getgid", sys_getgid },
    { 0, 0, 0, NULL, NULL }
};
