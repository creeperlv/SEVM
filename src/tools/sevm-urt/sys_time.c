/* 0x0005 time */
#include "urt.h"

static int64_t clock_value(urt_call* c, int (*get)(int, int64_t*))
{
    int64_t ns;
    int r;
    uint8_t* out = (uint8_t*)urt_out(c, c->a[1], 8);
    if (!out)
        return c->err;
    if (c->a[0] > 1)
        return -U_EINVAL;
    r = get((int)c->a[0], &ns);
    if (r == 0)
        urt_wr64(out, (uint64_t)ns);
    return r;
}

static int64_t sys_clock_gettime(urt_call* c) { return clock_value(c, pal_clock); }
static int64_t sys_clock_getres(urt_call* c) { return clock_value(c, pal_clock_resolution); }

static int64_t sys_nanosleep(urt_call* c)
{
    if ((int64_t)c->a[0] < 0)
        return -U_EINVAL;
    urt_block(c);
    pal_sleep((int64_t)c->a[0]);
    urt_unblock(c);
    return 0;
}

static int64_t sys_utc_offset(urt_call* c)
{
    int32_t seconds;
    int r;
    uint8_t* out = (uint8_t*)urt_out(c, c->a[1], 4);
    if (!out)
        return c->err;
    pal_mutex_lock(c->u->env_lock); /* TZ is a variable */
    r = pal_utc_offset((int64_t)c->a[0], &seconds);
    pal_mutex_unlock(c->u->env_lock);
    if (r == 0)
        urt_wr32(out, (uint32_t)seconds);
    return r;
}

const urt_syscall urt_time_calls[] = {
    { 5, 0x01, 2, "time.clock_gettime", sys_clock_gettime },
    { 5, 0x02, 2, "time.clock_getres", sys_clock_getres },
    { 5, 0x03, 1, "time.nanosleep", sys_nanosleep },
    { 5, 0x04, 2, "time.utc_offset", sys_utc_offset },
    { 0, 0, 0, NULL, NULL }
};
