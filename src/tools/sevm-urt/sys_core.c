/* 0x0001 core */
#include "urt.h"

#include <string.h>

static int64_t sys_abi_version(urt_call* c)
{
    (void)c;
    return 1;
}

static int64_t sys_panic(urt_call* c)
{
    char message[320];
    const void* text = urt_in(c, c->a[0], c->a[1]);
    size_t n = c->a[1] < sizeof message ? (size_t)c->a[1] : sizeof message - 1;
    if (!text)
        return c->err;
    memcpy(message, text, n);
    if (n < c->a[1]) /* do not cut a character in half */
        while (n && ((unsigned char)message[n] & 0xC0) == 0x80)
            n--;
    message[n] = 0;
    return urt_trap(c, "%s", message);
}

static int64_t sys_exit(urt_call* c)
{
    int64_t code = (int64_t)c->a[0];
    int alone;
    if (c->u->embedded) {
        SEVM_EndThreads(c->cpu, code);
        c->halt = 1;
        return code;
    }
    pal_mutex_lock(c->u->threads_lock);
    alone = c->u->running_threads == 0;
    pal_mutex_unlock(c->u->threads_lock);
    if (c->self != c->u->main_thread || !alone || c->self->native_calls) {
        pal_restore();
        pal_exit(code);
    }
    c->halt = 1;
    return code;
}

static int64_t sys_args_count(urt_call* c)
{
    return c->u->arg_count;
}

static int64_t sys_arg_get(urt_call* c)
{
    const char* s;
    if (c->a[0] >= (uint64_t)c->u->arg_count)
        return -U_EINVAL;
    s = c->u->args[c->a[0]];
    return urt_out_string(c, 1, s, strlen(s));
}

const urt_syscall urt_core_calls[] = {
    { 1, 0x01, 0, "core.abi_version", sys_abi_version },
    { 1, 0x02, 2, "core.panic", sys_panic },
    { 1, 0x03, 1, "core.exit", sys_exit },
    { 1, 0x04, 0, "core.args_count", sys_args_count },
    { 1, 0x05, 3, "core.arg_get", sys_arg_get },
    { 0, 0, 0, NULL, NULL }
};
