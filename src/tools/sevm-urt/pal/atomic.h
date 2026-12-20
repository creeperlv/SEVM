/* Sequentially consistent operations on guest memory. */
#ifndef SEVM_PAL_ATOMIC_H
#define SEVM_PAL_ATOMIC_H
#include <stdint.h>

#if defined(_MSC_VER) && !defined(__clang__)
#include <windows.h>
#define PAL_ATOMICS(bits, carrier, suffix)                                                              \
    static __inline uint##bits##_t pal_xchg##bits(void* p, uint##bits##_t v) { return (uint##bits##_t)InterlockedExchange##suffix((volatile carrier*)p, (carrier)v); } \
    static __inline uint##bits##_t pal_cas##bits(void* p, uint##bits##_t e, uint##bits##_t v) { return (uint##bits##_t)InterlockedCompareExchange##suffix((volatile carrier*)p, (carrier)v, (carrier)e); } \
    static __inline uint##bits##_t pal_add##bits(void* p, uint##bits##_t v) { return (uint##bits##_t)InterlockedExchangeAdd##suffix((volatile carrier*)p, (carrier)v); } \
    static __inline uint##bits##_t pal_and##bits(void* p, uint##bits##_t v) { return (uint##bits##_t)InterlockedAnd##suffix((volatile carrier*)p, (carrier)v); } \
    static __inline uint##bits##_t pal_or##bits(void* p, uint##bits##_t v) { return (uint##bits##_t)InterlockedOr##suffix((volatile carrier*)p, (carrier)v); } \
    static __inline uint##bits##_t pal_xor##bits(void* p, uint##bits##_t v) { return (uint##bits##_t)InterlockedXor##suffix((volatile carrier*)p, (carrier)v); } \
    static __inline uint##bits##_t pal_get##bits(void* p) { return pal_cas##bits(p, 0, 0); }
PAL_ATOMICS(32, LONG, )
PAL_ATOMICS(64, LONG64, 64)
static __inline void pal_fence(void) { MemoryBarrier(); }
#else
#define PAL_ATOMICS(bits)                                                                              \
    static inline uint##bits##_t pal_xchg##bits(void* p, uint##bits##_t v) { return __atomic_exchange_n((uint##bits##_t*)p, v, __ATOMIC_SEQ_CST); } \
    static inline uint##bits##_t pal_cas##bits(void* p, uint##bits##_t e, uint##bits##_t v) { __atomic_compare_exchange_n((uint##bits##_t*)p, &e, v, 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST); return e; } \
    static inline uint##bits##_t pal_add##bits(void* p, uint##bits##_t v) { return __atomic_fetch_add((uint##bits##_t*)p, v, __ATOMIC_SEQ_CST); } \
    static inline uint##bits##_t pal_and##bits(void* p, uint##bits##_t v) { return __atomic_fetch_and((uint##bits##_t*)p, v, __ATOMIC_SEQ_CST); } \
    static inline uint##bits##_t pal_or##bits(void* p, uint##bits##_t v) { return __atomic_fetch_or((uint##bits##_t*)p, v, __ATOMIC_SEQ_CST); } \
    static inline uint##bits##_t pal_xor##bits(void* p, uint##bits##_t v) { return __atomic_fetch_xor((uint##bits##_t*)p, v, __ATOMIC_SEQ_CST); } \
    static inline uint##bits##_t pal_get##bits(void* p) { return __atomic_load_n((uint##bits##_t*)p, __ATOMIC_SEQ_CST); }
PAL_ATOMICS(32)
PAL_ATOMICS(64)
/* A read-modify-write instead of a fence, which ThreadSanitizer does not support. */
static inline void pal_fence(void)
{
    static uint32_t dummy;
    pal_add32(&dummy, 0);
}
#endif
#endif
