/* 0x0007 atomic */
#include "urt.h"
#include "pal/atomic.h"

enum { LOAD = 1, STORE, EXCHANGE, COMPARE_EXCHANGE, FETCH_ADD, FETCH_AND, FETCH_OR, FETCH_XOR };

static uint32_t apply32(void* p, int op, uint32_t v, uint32_t v2)
{
    switch (op) {
    case LOAD: return pal_get32(p);
    case COMPARE_EXCHANGE: return pal_cas32(p, v, v2);
    case FETCH_ADD: return pal_add32(p, v);
    case FETCH_AND: return pal_and32(p, v);
    case FETCH_OR: return pal_or32(p, v);
    case FETCH_XOR: return pal_xor32(p, v);
    default: return pal_xchg32(p, v);
    }
}

static uint64_t apply64(void* p, int op, uint64_t v, uint64_t v2)
{
    switch (op) {
    case LOAD: return pal_get64(p);
    case COMPARE_EXCHANGE: return pal_cas64(p, v, v2);
    case FETCH_ADD: return pal_add64(p, v);
    case FETCH_AND: return pal_and64(p, v);
    case FETCH_OR: return pal_or64(p, v);
    case FETCH_XOR: return pal_xor64(p, v);
    default: return pal_xchg64(p, v);
    }
}

static int64_t atomic(urt_call* c, int op)
{
    uint64_t dtype = c->a[1], v = op == LOAD ? 0 : c->a[2], old;
    uint32_t size = dtype == SEVM_T_INT32 || dtype == SEVM_T_UINT32                              ? 4
                    : dtype == SEVM_T_INT64 || dtype == SEVM_T_UINT64 || dtype == SEVM_T_MEMPTR ? 8
                                                                                                : 0;
    void* p;
    if (!size)
        return urt_trap(c, "atomic operation with data type 0x%02llX", (unsigned long long)dtype);
    p = urt_out(c, c->a[0], size); /* always writable: x86 loads with a locked instruction */
    if (!p)
        return c->err;
    if ((uintptr_t)p % size)
        return urt_trap(c, "atomic operation on a misaligned address");
    if (size == 4) {
        uint32_t o = apply32(p, op, (uint32_t)v, op == COMPARE_EXCHANGE ? (uint32_t)c->a[3] : 0);
        old = dtype == SEVM_T_INT32 && (o & 0x80000000u) ? o | 0xFFFFFFFF00000000u : o;
    } else {
        old = apply64(p, op, v, op == COMPARE_EXCHANGE ? c->a[3] : 0);
    }
    return op == STORE ? 0 : (int64_t)old;
}

static int64_t sys_load(urt_call* c) { return atomic(c, LOAD); }
static int64_t sys_store(urt_call* c) { return atomic(c, STORE); }
static int64_t sys_exchange(urt_call* c) { return atomic(c, EXCHANGE); }
static int64_t sys_compare_exchange(urt_call* c) { return atomic(c, COMPARE_EXCHANGE); }
static int64_t sys_fetch_add(urt_call* c) { return atomic(c, FETCH_ADD); }
static int64_t sys_fetch_and(urt_call* c) { return atomic(c, FETCH_AND); }
static int64_t sys_fetch_or(urt_call* c) { return atomic(c, FETCH_OR); }
static int64_t sys_fetch_xor(urt_call* c) { return atomic(c, FETCH_XOR); }

static int64_t sys_fence(urt_call* c)
{
    (void)c;
    pal_fence();
    return 0;
}

const urt_syscall urt_atomic_calls[] = {
    { 7, 0x01, 2, "atomic.load", sys_load },
    { 7, 0x02, 3, "atomic.store", sys_store },
    { 7, 0x03, 3, "atomic.exchange", sys_exchange },
    { 7, 0x04, 4, "atomic.compare_exchange", sys_compare_exchange },
    { 7, 0x05, 3, "atomic.fetch_add", sys_fetch_add },
    { 7, 0x06, 3, "atomic.fetch_and", sys_fetch_and },
    { 7, 0x07, 3, "atomic.fetch_or", sys_fetch_or },
    { 7, 0x08, 3, "atomic.fetch_xor", sys_fetch_xor },
    { 7, 0x09, 0, "atomic.fence", sys_fence },
    { 0, 0, 0, NULL, NULL }
};
