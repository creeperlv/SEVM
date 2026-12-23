/* Passes syscalls to their functions, in sevm-urt and in SEVM.Bcl. */
#include "urt.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void trace_call(const urt_call* c, const urt_syscall* s, int64_t result)
{
    char line[512];
    int n = snprintf(line, sizeof line, "[%d] %s(", c->self ? (int)c->self->object.handle : (int)SEVM_GetThreadId(c->cpu), s->name), i;
    for (i = 0; i < c->argc; i++)
        n += snprintf(line + n, sizeof line - (size_t)n, c->a[i] < 4096 ? "%s%llu" : "%s0x%llX",
                      i ? ", " : "", (unsigned long long)c->a[i]);
    fprintf(stderr, "%s) = %lld\n", line, (long long)result);
}

static int64_t thread_clock(void* user)
{
    int64_t ns = 0;
    (void)user;
    pal_clock(1, &ns);
    return ns;
}

static void thread_sleep(void* user, int64_t ns)
{
    (void)user;
    pal_sleep(ns);
}

SEVM_Status urt_emulate_threads(SEVM* vm)
{
    SEVM_ThreadConfig c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.clock = thread_clock;
    c.sleep = thread_sleep;
    return SEVM_EnableEmulatedThreads(vm, &c);
}

static SEVM_Status dispatch(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args,
                            uint8_t arg_count, uint64_t* ret, void* user)
{
    const urt_binding* b = (const urt_binding*)user;
    const urt_syscall* s = b->call;
    urt_call c;
    int64_t result;
    (void)ns_id;
    (void)fn_id;
    c.cpu = cpu;
    c.u = b->u;
    c.self = c.u->embedded ? NULL : (urt_thread*)SEVM_GetUserData(cpu); /* else it is the host's */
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

SEVM_Status urt_bind(urt* u, const urt_syscall* const* tables, size_t count,
                     int (*wanted)(const urt* u, const urt_syscall* s))
{
    size_t i, n = 0;
    const urt_syscall* s;
    urt_binding* b;
    SEVM_Status status = SEVM_OK;
    for (i = 0; i < count; i++)
        for (s = tables[i]; s->name; s++)
            n++;
    b = u->bindings = (urt_binding*)calloc(n + 1, sizeof *b);
    if (!b)
        return SEVM_ERR_OUT_OF_MEMORY;
    for (i = 0; i < count; i++) {
        for (s = tables[i]; s->name && status == SEVM_OK; s++) {
            if (wanted && !wanted(u, s))
                continue;
            b->call = s;
            b->u = u;
            status = SEVM_SetSyscall(u->vm, s->ns, s->fn, dispatch, b++);
        }
    }
    return status;
}
