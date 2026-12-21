/* Sets up the VM, finds modules, dispatches syscalls and reports traps. */
#include "urt.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define TEXT_(x) #x
#define TEXT(x) TEXT_(x)
const char urt_version[] = "sevm-urt " TEXT(SEVM_VERSION_MAJOR) "." TEXT(SEVM_VERSION_MINOR) "." TEXT(
    SEVM_VERSION_PATCH);

/* ---- Files of the host ------------------------------------------------------------ */

static int read_file(const char* path, uint8_t** bytes, size_t* length)
{
    size_t n = 0, capacity = 65536;
    uint8_t* p = (uint8_t*)malloc(capacity);
    pal_file* f;
    int64_t r = pal_open(path, 0, 0, &f);
    if (r < 0) {
        free(p);
        return (int)r;
    }
    for (;;) {
        uint8_t* bigger;
        if (!p) {
            r = -U_ENOMEM;
            break;
        }
        r = pal_read(f, p + n, capacity - n);
        if (r <= 0)
            break;
        n += (size_t)r;
        if (n < capacity)
            continue;
        capacity *= 2;
        bigger = (uint8_t*)realloc(p, capacity);
        if (!bigger)
            free(p);
        p = bigger;
    }
    pal_close(f);
    if (r < 0) {
        free(p);
        return (int)r;
    }
    *bytes = p;
    *length = n;
    return 0;
}

static void release_bytes(void* user, const void* bytes, size_t length)
{
    (void)user;
    (void)length;
    free((void*)(uintptr_t)bytes);
}

/* Tries <dir>/<name>.sevm. Returns 1 if the file was read, 0 if there is none. */
static int try_directory(const char* dir, size_t dir_length, const char* name, const void** bytes,
                         size_t* length)
{
    size_t n = dir_length + strlen(name) + 7;
    char* path = (char*)malloc(n);
    uint8_t* p;
    int r;
    if (!path)
        return -U_ENOMEM;
    snprintf(path, n, "%.*s/%s.sevm", (int)dir_length, dir, name);
    r = read_file(path, &p, length);
    free(path);
    if (r == 0)
        *bytes = p;
    return r == 0 ? 1 : r == -U_ENOENT || r == -U_ENOTDIR ? 0 : r;
}

static SEVM_Status resolve(void* user, const char* name, const void** bytes, size_t* length,
                           SEVM_ReleaseModuleFunc* release)
{
    const urt* u = (const urt*)user;
    const char separator = pal_os() == 1 ? ';' : ':';
    pal_text env = { NULL, 0 };
    size_t i;
    int r;
    if (!*name || strpbrk(name, "/\\:") || strstr(name, ".."))
        return SEVM_ERR_UNRESOLVED_SYMBOL;
    *release = release_bytes;
    r = try_directory(u->program_dir, strlen(u->program_dir), name, bytes, length);
    for (i = 0; r == 0 && i < u->options.lib_path_count; i++)
        r = try_directory(u->options.lib_paths[i], strlen(u->options.lib_paths[i]), name, bytes, length);
    if (r == 0 && pal_getenv("SEVM_PATH", &env) == 0) {
        const char* at = env.p;
        while (r == 0 && *at) {
            const char* end = strchr(at, separator);
            size_t n = end ? (size_t)(end - at) : strlen(at);
            if (n)
                r = try_directory(at, n, name, bytes, length);
            at += n + (end != NULL);
        }
    }
    free(env.p);
    return r > 0 ? SEVM_OK : SEVM_ERR_UNRESOLVED_SYMBOL;
}

static char* directory_of(const char* path)
{
    pal_text t = { NULL, 0 };
    size_t i, end = 0;
    if (pal_realpath(path, &t) < 0)
        return NULL;
    for (i = 0; i < t.n; i++)
        if (t.p[i] == '/' || (pal_os() == 1 && t.p[i] == '\\'))
            end = i;
    t.p[end] = 0;
    return t.p;
}

/* ---- Mutex hooks ------------------------------------------------------------------------ */

typedef struct vm_mutex {
    pal_mutex* lock;
    pal_cond* changed;
} vm_mutex;

static void hook_destroy(void* user, void* mutex)
{
    vm_mutex* m = (vm_mutex*)mutex;
    (void)user;
    if (m->changed)
        pal_cond_free(m->changed);
    if (m->lock)
        pal_mutex_free(m->lock);
    free(m);
}

static void* hook_create(void* user)
{
    vm_mutex* m = (vm_mutex*)calloc(1, sizeof *m);
    if (m && (!(m->lock = pal_mutex_new()) || !(m->changed = pal_cond_new()))) {
        hook_destroy(user, m);
        m = NULL;
    }
    return m;
}

static void hook_lock(void* user, void* m) { (void)user; pal_mutex_lock(((vm_mutex*)m)->lock); }
static void hook_unlock(void* user, void* m) { (void)user; pal_mutex_unlock(((vm_mutex*)m)->lock); }
static void hook_wait(void* user, void* m) { (void)user; pal_cond_wait(((vm_mutex*)m)->changed, ((vm_mutex*)m)->lock); }
static void hook_wake(void* user, void* m) { (void)user; pal_cond_broadcast(((vm_mutex*)m)->changed); }

/* ---- Syscalls ----------------------------------------------------------------------------- */

static void trace_call(const urt_call* c, const urt_syscall* s, int64_t result)
{
    char line[512];
    int n = snprintf(line, sizeof line, "[%d] %s(", (int)c->self->object.handle, s->name), i;
    for (i = 0; i < c->argc; i++)
        n += snprintf(line + n, sizeof line - (size_t)n, c->a[i] < 4096 ? "%s%llu" : "%s0x%llX",
                      i ? ", " : "", (unsigned long long)c->a[i]);
    fprintf(stderr, "%s) = %lld\n", line, (long long)result);
}

static SEVM_Status dispatch(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args,
                            uint8_t arg_count, uint64_t* ret, void* user)
{
    const urt_syscall* s = (const urt_syscall*)user;
    urt_call c;
    int64_t result;
    (void)ns_id;
    (void)fn_id;
    c.cpu = cpu;
    c.self = (urt_thread*)SEVM_GetUserData(cpu);
    c.u = c.self->u;
    c.a = args;
    c.argc = arg_count;
    c.blocking = c.halt = 0;
    c.status = SEVM_OK;
    c.err = 0;
    c.pin_count = c.mem_count = c.file_count = 0;
    if (s->argc != URT_ANY_ARGC && arg_count != s->argc)
        result = urt_trap(&c, "%s takes %u arguments, not %u", s->name, (unsigned)s->argc,
                          (unsigned)arg_count);
    else
        result = s->func(&c);
    urt_release(&c);
    if (c.u->options.trace)
        trace_call(&c, s, result);
    *ret = (uint64_t)result;
    return c.status != SEVM_OK ? c.status : c.halt ? SEVM_HALTED : SEVM_OK;
}

static SEVM_Status add_calls(urt* u, const urt_syscall* s)
{
    SEVM_Status status = SEVM_OK;
    for (; s->name && status == SEVM_OK; s++)
        status = SEVM_SetSyscall(u->vm, s->ns, s->fn, dispatch, (void*)(uintptr_t)s);
    return status;
}

/* ---- Traps ------------------------------------------------------------------------------------ */

void urt_die(SEVMCpu* cpu, SEVM_Status status, const char* message)
{
    const urt_thread* t = (const urt_thread*)SEVM_GetUserData(cpu);
    char trace[8192];
    if (t) {
        pal_mutex_lock(t->u->die_lock); /* never released */
        fprintf(stderr, "%s: %s\n", SEVM_StatusName(status), message);
        if (t != t->u->main_thread)
            fprintf(stderr, "in thread %d\n", (int)t->object.handle);
    } else {
        fprintf(stderr, "%s: %s\n", SEVM_StatusName(status), message);
    }
    SEVM_GetStackTrace(cpu, trace, sizeof trace);
    fputs(trace, stderr);
    fflush(stderr);
    pal_restore();
    pal_exit(URT_EXIT_TRAP);
}

static void on_panic(SEVMCpu* cpu, SEVM_Status status, const char* message, void* user)
{
    (void)user;
    urt_die(cpu, status, message);
}

/* ---- Running a program ---------------------------------------------------------------------------- */

int urt_init(urt* u)
{
    SEVM_Config config;
    static const urt_syscall* const tables[] = { urt_core_calls,   urt_io_calls,     urt_fs_calls,
                                                 urt_process_calls, urt_time_calls,  urt_thread_calls,
                                                 urt_atomic_calls, urt_net_calls,    urt_info_calls,
                                                 urt_ffi_calls };
    size_t i;
    SEVM_Status s;
    if (!(u->objects_lock = pal_mutex_new()) || !(u->threads_lock = pal_mutex_new()) ||
        !(u->threads_changed = pal_cond_new()) || !(u->die_lock = pal_mutex_new()) ||
        !(u->env_lock = pal_mutex_new()) || !(u->children_lock = pal_mutex_new()) ||
        urt_files_init(u) < 0)
        return 0;
    memset(&config, 0, sizeof config);
    config.struct_size = sizeof config;
    config.stack_size = u->options.stack_size;
    config.max_call_depth = u->options.max_depth;
    config.mutex_create = hook_create;
    config.mutex_destroy = hook_destroy;
    config.mutex_lock = hook_lock;
    config.mutex_unlock = hook_unlock;
    config.mutex_wait = hook_wait;
    config.mutex_wake = hook_wake;
    s = SEVM_CreateVMEx(&config, &u->vm);
    for (i = 0; i < sizeof tables / sizeof tables[0] && s == SEVM_OK; i++)
        s = add_calls(u, tables[i]);
    if (s == SEVM_OK && !u->options.no_native_gc && SEVM_EnableGC(u->vm) == SEVM_ERR_OUT_OF_MEMORY)
        return 0; /* a VM without the collector is fine: sevmgc.sevm does its work */
    if (s != SEVM_OK)
        return 0;
    SEVM_SetPanicHandler(u->vm, on_panic, u);
    SEVM_SetModuleResolverFunc(u->vm, resolve, u);
    SEVM_SetSignatureVerifier(u->vm, NULL, NULL, u->options.allow_unverified);
    return 1;
}

void urt_free(urt* u)
{
    if (u->vm)
        SEVM_DestroyVM(u->vm);
    urt_objects_free(u);
    urt_children_free(u);
    urt_files_free(u);
    if (u->objects_lock)
        pal_mutex_free(u->objects_lock);
    if (u->threads_lock)
        pal_mutex_free(u->threads_lock);
    if (u->threads_changed)
        pal_cond_free(u->threads_changed);
    if (u->die_lock)
        pal_mutex_free(u->die_lock);
    if (u->env_lock)
        pal_mutex_free(u->env_lock);
    if (u->children_lock)
        pal_mutex_free(u->children_lock);
    free(u->program_dir);
}

/* Returns 0 after printing the reason if the program cannot be started. */
int urt_run(const urt_options* options, const char* program, const char* const* args, int arg_count,
            int64_t* exit_code)
{
    urt u;
    uint8_t* bytes = NULL;
    size_t length;
    SEVMModule* module;
    SEVMCpu* cpu;
    uint64_t entry;
    int e, started = 0, others;
    memset(&u, 0, sizeof u);
    u.options = *options;
    u.args = args;
    u.arg_count = arg_count;
    e = read_file(program, &bytes, &length);
    if (e == 0 && !(u.program_dir = directory_of(program)))
        e = -U_EIO;
    if (e < 0) {
        fprintf(stderr, "sevm-urt: cannot read %s (error %d)\n", program, -e);
    } else if (!urt_init(&u)) {
        fprintf(stderr, "sevm-urt: cannot start: out of memory\n");
    } else if (SEVM_LoadModule(u.vm, bytes, length, &module) != SEVM_OK) {
        fprintf(stderr, "sevm-urt: cannot load %s: %s\n", program, SEVM_GetLastError(u.vm));
    } else if (SEVM_GetEntryPoint(module, &entry) != SEVM_OK) {
        fprintf(stderr, "sevm-urt: %s has no entry point\n", program);
    } else if (SEVM_PrepareCall(u.vm, &cpu) != SEVM_OK || !(u.main_thread = urt_thread_new(&u, cpu, &e))) {
        fprintf(stderr, "sevm-urt: cannot start: out of memory\n");
    } else {
        free(bytes);
        bytes = NULL;
        u.options.stack_size = SEVM_GetMemSize(cpu, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0));
        SEVM_CallPtr(cpu, entry); /* a trap does not return */
        *exit_code = SEVM_GetExitCode(cpu);
        started = 1;
        pal_mutex_lock(u.threads_lock);
        others = u.running_threads != 0;
        pal_mutex_unlock(u.threads_lock);
        pal_mutex_lock(u.objects_lock);
        others |= u.closures != NULL; /* native threads may still call them */
        pal_mutex_unlock(u.objects_lock);
        if (others) { /* they may be blocked anywhere: end without cleaning up */
            pal_restore();
            pal_exit(*exit_code);
        }
    }
    free(bytes);
    urt_free(&u);
    return started;
}
