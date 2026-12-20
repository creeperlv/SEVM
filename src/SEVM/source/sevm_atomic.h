/* The only file that uses compiler builtins. Everything here is a compiler
 * feature, not an operating system one. Unknown compilers get SEVM_NO_THREADS,
 * which makes SEVM_CreateVMEx refuse mutex hooks. */
#ifndef SEVM_ATOMIC_H
#define SEVM_ATOMIC_H
#include <stdint.h>

#if defined(__GNUC__) || defined(__clang__)

#define sevm_load_ptr(p) __atomic_load_n((p), __ATOMIC_ACQUIRE)
#define sevm_store_ptr(p, v) __atomic_store_n((p), (v), __ATOMIC_RELEASE)
static inline uint32_t sevm_load_u32(const uint32_t* p) { return __atomic_load_n(p, __ATOMIC_ACQUIRE); }
static inline void sevm_store_u32(uint32_t* p, uint32_t v) { __atomic_store_n(p, v, __ATOMIC_RELEASE); }

#elif defined(_MSC_VER)

#include <intrin.h>
#if defined(_M_ARM64) || defined(_M_ARM)
#define SEVM_FENCE() __dmb(0xB)
#else
#define SEVM_FENCE() _ReadWriteBarrier()
#endif
static __inline void* sevm_load_ptr_(void* const volatile* p) { void* v = *p; SEVM_FENCE(); return v; }
static __inline void sevm_store_ptr_(void* volatile* p, void* v) { SEVM_FENCE(); *p = v; }
#define sevm_load_ptr(p) sevm_load_ptr_((void* const volatile*)(p))
#define sevm_store_ptr(p, v) sevm_store_ptr_((void* volatile*)(p), (v))
static __inline uint32_t sevm_load_u32(const uint32_t* p) { uint32_t v = *(const volatile uint32_t*)p; SEVM_FENCE(); return v; }
static __inline void sevm_store_u32(uint32_t* p, uint32_t v) { SEVM_FENCE(); *(volatile uint32_t*)p = v; }

#else

#define SEVM_NO_THREADS 1
#define sevm_load_ptr(p) (*(p))
#define sevm_store_ptr(p, v) (*(p) = (v))
static uint32_t sevm_load_u32(const uint32_t* p) { return *p; }
static void sevm_store_u32(uint32_t* p, uint32_t v) { *p = v; }

#endif
#endif
