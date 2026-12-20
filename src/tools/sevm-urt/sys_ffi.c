/* 0x0010 FFI, on top of libffi. Everything here traps unless FFI is allowed. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

#ifdef SEVM_URT_FFI
#include <ffi.h>

#define MAX_PARAMS 1024
#define DIRECT_PARAMS 14 /* r1 to r14, the rest is in the overflow buffer in r15 */

typedef struct ffi_function ffi_function;

typedef struct ffi_library {
    urt_object object;
    void* native;
    ffi_function* functions;
    uint32_t refs; /* running calls, plus one until it is freed; under urt.objects_lock */
    int closed;
} ffi_library;

typedef struct signature {
    ffi_cif cif;
    ffi_type** types;
    uint8_t *dtypes, result;
    uint32_t count;
} signature;

struct ffi_function {
    urt_object object;
    ffi_library* library;
    ffi_function* next;
    void (*native)(void);
    signature s;
};

struct urt_closure {
    struct urt_closure* next; /* under urt.objects_lock, like the next two */
    uint32_t running;
    int freed;
    urt* u;
    uint64_t guest;
    ffi_closure* writable;
    void* address;
    signature s;
};

typedef union value {
    int8_t i8;
    int16_t i16;
    int32_t i32;
    int64_t i64;
    uint8_t u8;
    uint16_t u16;
    uint32_t u32;
    uint64_t u64;
    float f;
    double d;
    void* p;
    ffi_arg result;
    ffi_sarg signed_result;
} value;

static int allowed(urt_call* c)
{
    if (!c->u->options.allow_ffi)
        urt_trap(c, "FFI is off. Start sevm-urt with --allow-ffi to let programs call native code");
    return c->status == SEVM_OK;
}

/* ---- Guest data --------------------------------------------------------------------------- */

/* Memory from ptr to the end of its block, or NULL after a trap. */
static const uint8_t* to_the_end(urt_call* c, uint64_t ptr, uint32_t* length)
{
    uint32_t size = SEVM_GetMemSize(c->cpu, ptr), offset = SEVM_PTR_OFFSET(ptr);
    *length = offset < size ? size - offset : 1; /* 1: gives the usual trap */
    return (const uint8_t*)urt_in(c, ptr, *length);
}

/* A NUL-terminated string, or NULL after a trap. */
static const char* c_string(urt_call* c, uint64_t ptr)
{
    uint32_t n;
    const uint8_t* s = to_the_end(c, ptr, &n);
    if (s && !memchr(s, 0, n)) {
        urt_trap(c, "FFI: a string without a NUL at the end");
        return NULL;
    }
    return (const char*)s;
}

static ffi_type* type_of(uint8_t dtype)
{
    switch (dtype) {
    case SEVM_T_VOID: return &ffi_type_void;
    case SEVM_T_INT8: return &ffi_type_sint8;
    case SEVM_T_INT16: return &ffi_type_sint16;
    case SEVM_T_INT32: return &ffi_type_sint32;
    case SEVM_T_INT64: return &ffi_type_sint64;
    case SEVM_T_UINT8: return &ffi_type_uint8;
    case SEVM_T_UINT16: return &ffi_type_uint16;
    case SEVM_T_UINT32: return &ffi_type_uint32;
    case SEVM_T_UINT64: return &ffi_type_uint64;
    case SEVM_T_SINGLE: return &ffi_type_float;
    case SEVM_T_DOUBLE: return &ffi_type_double;
    case SEVM_T_MEMPTR: return &ffi_type_pointer;
    default: return NULL;
    }
}

static void free_signature(signature* s)
{
    free(s->types);
    free(s->dtypes);
}

/* 0: the types are not supported, or memory is short, or there was a trap. */
static int read_signature(urt_call* c, signature* s, uint64_t result, uint64_t params, int pointers)
{
    uint32_t n, i;
    const uint8_t *p = to_the_end(c, params, &n), *end;
    if (!p)
        return 0;
    end = (const uint8_t*)memchr(p, 0, n);
    if (!end) {
        urt_trap(c, "FFI: parameter types without a 0 at the end");
        return 0;
    }
    n = (uint32_t)(end - p);
    if (n > MAX_PARAMS || result >= SEVM_T_MEMPTR)
        return 0;
    for (i = 0; i < n; i++)
        if (!type_of(p[i]) || (p[i] == SEVM_T_MEMPTR && !pointers))
            return 0;
    s->count = n;
    s->result = (uint8_t)result;
    s->types = (ffi_type**)malloc((n + 1) * sizeof *s->types);
    s->dtypes = (uint8_t*)malloc(n + 1);
    if (s->types && s->dtypes) {
        for (i = 0; i < n; i++) {
            s->dtypes[i] = p[i];
            s->types[i] = type_of(p[i]);
        }
        if (ffi_prep_cif(&s->cif, FFI_DEFAULT_ABI, n, type_of(s->result), s->types) == FFI_OK)
            return 1;
    }
    free_signature(s);
    return 0;
}

/* ---- Libraries and functions ------------------------------------------------------------------ */

/* Drops one reference. The last one closes the library. */
static void release_library(urt* u, ffi_library* l)
{
    uint32_t left;
    urt_object* o;
    pal_mutex_lock(u->objects_lock);
    left = --l->refs;
    pal_mutex_unlock(u->objects_lock);
    if (left)
        return;
    while (l->functions) {
        ffi_function* f = l->functions;
        l->functions = f->next;
        while (urt_object_remove(u, (uint64_t)f->object.handle, OBJ_FUNCTION, &o) == -U_EBUSY)
            pal_yield(); /* another thread looks at it right now, and will see `closed` */
        free_signature(&f->s);
        free(f);
    }
    pal_dlclose(l->native);
    free(l);
}

static int keep_library(urt* u, ffi_library* l)
{
    int open;
    pal_mutex_lock(u->objects_lock);
    open = !l->closed;
    if (open)
        l->refs++;
    pal_mutex_unlock(u->objects_lock);
    return open;
}

static int64_t sys_load_lib(urt_call* c)
{
    const char* name;
    ffi_library* l;
    int32_t handle = 0;
    if (!allowed(c) || !(name = c_string(c, c->a[0])))
        return 0;
    l = (ffi_library*)calloc(1, sizeof *l);
    if (!l)
        return 0;
    l->refs = 1;
    urt_block(c); /* libraries may run code at the start */
    l->native = pal_dlopen(name);
    urt_unblock(c);
    if (l->native && (handle = urt_object_add(c->u, &l->object, OBJ_LIBRARY)) > 0)
        return handle;
    if (l->native)
        pal_dlclose(l->native);
    free(l);
    return 0;
}

static int64_t sys_free_lib(urt_call* c)
{
    urt_object* o;
    ffi_library* l;
    int r;
    if (!allowed(c))
        return 0;
    while ((r = urt_object_remove(c->u, c->a[0], OBJ_LIBRARY, &o)) == -U_EBUSY)
        pal_yield();
    if (r < 0)
        return urt_trap(c, "ffi.free_lib: %llu is not a library", (unsigned long long)c->a[0]);
    l = (ffi_library*)o;
    pal_mutex_lock(c->u->objects_lock);
    l->closed = 1;
    pal_mutex_unlock(c->u->objects_lock);
    urt_block(c);
    release_library(c->u, l);
    urt_unblock(c);
    return 0;
}

static int64_t sys_bind_fn(urt_call* c)
{
    const char* name;
    ffi_library* l;
    ffi_function* f;
    void* address;
    int64_t handle = 0;
    if (!allowed(c) || !(name = c_string(c, c->a[1])))
        return 0;
    l = (ffi_library*)urt_object_use(c->u, c->a[0], OBJ_LIBRARY);
    if (!l)
        return urt_trap(c, "ffi.bind_fn: %llu is not a library", (unsigned long long)c->a[0]);
    f = (ffi_function*)calloc(1, sizeof *f);
    address = pal_dlsym(l->native, name);
    if (f && address && read_signature(c, &f->s, c->a[2], c->a[3], 1)) {
        memcpy(&f->native, &address, sizeof address);
        f->library = l;
        handle = urt_object_add(c->u, &f->object, OBJ_FUNCTION);
        if (handle > 0) {
            pal_mutex_lock(c->u->objects_lock);
            f->next = l->functions;
            l->functions = f;
            pal_mutex_unlock(c->u->objects_lock);
            f = NULL;
        } else {
            free_signature(&f->s);
            handle = 0;
        }
    }
    free(f);
    urt_object_done(c->u, &l->object);
    return handle;
}

/* ---- Calls -------------------------------------------------------------------------------------- */

static void to_native(value* v, uint8_t dtype, uint64_t r)
{
    switch (dtype) {
    case SEVM_T_INT8: case SEVM_T_UINT8: v->u8 = (uint8_t)r; break;
    case SEVM_T_INT16: case SEVM_T_UINT16: v->u16 = (uint16_t)r; break;
    case SEVM_T_INT32: case SEVM_T_UINT32: case SEVM_T_SINGLE: v->u32 = (uint32_t)r; break;
    default: v->u64 = r; break;
    }
}

static uint64_t from_native(const value* v, uint8_t dtype)
{
    switch (dtype) {
    case SEVM_T_INT8: return (uint64_t)(int64_t)v->i8;
    case SEVM_T_INT16: return (uint64_t)(int64_t)v->i16;
    case SEVM_T_INT32: return (uint64_t)(int64_t)v->i32;
    case SEVM_T_UINT8: return v->u8;
    case SEVM_T_UINT16: return v->u16;
    case SEVM_T_UINT32: case SEVM_T_SINGLE: return v->u32;
    case SEVM_T_VOID: return 0;
    default: return v->u64;
    }
}

/* Results smaller than ffi_arg are widened by libffi, on both ways. */
static uint64_t from_result(const value* v, uint8_t dtype)
{
    switch (dtype) {
    case SEVM_T_INT8: return (uint64_t)(int64_t)(int8_t)v->result;
    case SEVM_T_INT16: return (uint64_t)(int64_t)(int16_t)v->result;
    case SEVM_T_INT32: return (uint64_t)(int64_t)(int32_t)v->result;
    case SEVM_T_UINT8: return (uint8_t)v->result;
    case SEVM_T_UINT16: return (uint16_t)v->result;
    case SEVM_T_UINT32: return (uint32_t)v->result;
    default: return from_native(v, dtype);
    }
}

static void to_result(value* v, uint8_t dtype, uint64_t r)
{
    switch (dtype) {
    case SEVM_T_VOID: break;
    case SEVM_T_INT8: v->signed_result = (int8_t)r; break;
    case SEVM_T_INT16: v->signed_result = (int16_t)r; break;
    case SEVM_T_INT32: v->signed_result = (int32_t)r; break;
    case SEVM_T_UINT8: v->result = (uint8_t)r; break;
    case SEVM_T_UINT16: v->result = (uint16_t)r; break;
    case SEVM_T_UINT32: v->result = (uint32_t)r; break;
    default: to_native(v, dtype, r); break;
    }
}

/* Host address of guest memory. The whole rest of the block stays pinned. */
static int pin_pointer(urt_call* c, uint64_t ptr, uint32_t param, void** out, SEVMPin** pin)
{
    uint32_t size = SEVM_GetMemSize(c->cpu, ptr), offset = SEVM_PTR_OFFSET(ptr), n = 1;
    uint32_t at_end = size && offset == size; /* an empty buffer is valid as well */
    SEVM_Status s = SEVM_ERR_OUT_OF_BOUNDS;
    if (at_end)
        ptr--;
    else if (offset < size)
        n = size - offset;
    if (at_end || offset < size) {
        s = SEVM_PinMem(c->cpu, ptr, n, 1, out, pin);
        if (s == SEVM_ERR_READONLY_WRITE) /* for const parameters */
            s = SEVM_PinMem(c->cpu, ptr, n, 0, out, pin);
    }
    if (s != SEVM_OK) {
        urt_trap(c, "ffi.invoke: argument %u is not valid memory: 0x%08X:0x%08X", (unsigned)param,
                 (unsigned)SEVM_PTR_SLOT(ptr), (unsigned)offset);
        return 0;
    }
    *out = (uint8_t*)*out + at_end;
    return 1;
}

static void call_native(urt_call* c, ffi_function* f, const uint8_t* overflow, uint64_t* result)
{
    const uint32_t n = f->s.count;
    value* values = (value*)calloc(n + 1, sizeof *values);
    void** pointers = (void**)calloc(n + 1, sizeof *pointers);
    SEVMPin** pins = (SEVMPin**)calloc(n + 1, sizeof *pins);
    uint32_t i;
    int ok = values && pointers && pins;
    value r;
    r.u64 = 0;
    if (!ok)
        urt_trap(c, "ffi.invoke: out of memory");
    for (i = 0; ok && i < n; i++) {
        uint64_t a = i < DIRECT_PARAMS ? c->a[i + 1] : urt_rd64(overflow + (i - DIRECT_PARAMS) * 8);
        pointers[i] = &values[i];
        if (f->s.dtypes[i] != SEVM_T_MEMPTR)
            to_native(&values[i], f->s.dtypes[i], a);
        else if (a)
            ok = pin_pointer(c, a, i, &values[i].p, &pins[i]);
        else
            values[i].p = NULL;
    }
    if (ok) {
        void* before = pal_current();
        pal_set_current(c->self); /* for closures called on this thread */
        urt_block(c);
        ffi_call(&f->s.cif, f->native, &r, pointers);
        urt_unblock(c);
        pal_set_current(before);
        *result = from_result(&r, f->s.result);
    }
    for (i = 0; pins && i < n; i++)
        if (pins[i])
            SEVM_UnpinMem(c->cpu, pins[i]);
    free(values);
    free(pointers);
    free(pins);
}

static int64_t sys_invoke(urt_call* c)
{
    ffi_function* f;
    ffi_library* l;
    const uint8_t* overflow = NULL;
    uint64_t result = 0;
    uint32_t expected;
    int open;
    if (!allowed(c))
        return 0;
    f = c->argc ? (ffi_function*)urt_object_use(c->u, c->a[0], OBJ_FUNCTION) : NULL;
    if (!f)
        return urt_trap(c, "ffi.invoke: no valid function");
    l = f->library;
    open = keep_library(c->u, l);
    urt_object_done(c->u, &f->object);
    if (!open)
        return urt_trap(c, "ffi.invoke: the library of this function was freed");
    expected = f->s.count > DIRECT_PARAMS ? 16 : f->s.count + 1;
    if (c->argc != expected)
        urt_trap(c, "ffi.invoke: a function with %u parameters takes %u arguments, not %u",
                 (unsigned)f->s.count, (unsigned)expected, (unsigned)c->argc);
    else if (f->s.count <= DIRECT_PARAMS ||
             (overflow = (const uint8_t*)urt_in(c, c->a[15], (f->s.count - DIRECT_PARAMS) * 8)) != NULL)
        call_native(c, f, overflow, &result);
    release_library(c->u, l);
    return (int64_t)result;
}

/* ---- Closures -------------------------------------------------------------------------------------- */

static void release_closure(urt* u, struct urt_closure* k)
{
    struct urt_closure** p;
    int last;
    pal_mutex_lock(u->objects_lock);
    last = k->freed && !k->running;
    for (p = &u->closures; last && *p; p = &(*p)->next)
        if (*p == k) {
            *p = k->next;
            break;
        }
    pal_mutex_unlock(u->objects_lock);
    if (!last)
        return;
    ffi_closure_free(k->writable);
    free_signature(&k->s);
    free(k);
}

/* Runs the guest function on a CPU. Native frames cannot be unwound, so a
 * trap or a HALT in there ends the process. */
static uint64_t run_guest(struct urt_closure* k, SEVMCpu* cpu, int nested, void** args)
{
    uint64_t registers[16], overflow = 0, result = 0;
    const uint32_t n = k->s.count;
    uint32_t i;
    SEVM_Status s;
    if (n > 16 && !(overflow = SEVM_AllocMem(cpu, (n - 15) * 8)))
        urt_die(cpu, SEVM_ERR_OUT_OF_MEMORY, "no memory for the arguments of a callback");
    for (i = 0; i < n; i++) {
        uint64_t v = from_native((const value*)args[i], k->s.dtypes[i]);
        if (n <= 16 || i < 15)
            registers[i] = v;
        else
            SEVM_SetMemValue_uint64(cpu, overflow + (i - 15) * 8, v);
    }
    if (overflow)
        registers[15] = overflow;
    if (nested) {
        s = SEVM_CallNested(cpu, k->guest, registers, (uint8_t)(n > 16 ? 16 : n), &result);
    } else {
        for (i = 0; i < n && i < 16; i++)
            SEVM_SetRegValue_uint64(cpu, (uint8_t)i, registers[i]);
        s = SEVM_CallPtr(cpu, k->guest);
        result = SEVM_GetRegValue_uint64(cpu, 0);
    }
    if (s != SEVM_OK) {
        if (s == SEVM_HALTED)
            urt_die(cpu, SEVM_ERR_TRAP, "HALT inside of a callback from native code");
        urt_die(cpu, s, SEVM_GetLastErrorCPU(cpu));
    }
    if (overflow)
        SEVM_FreeMem(cpu, overflow);
    return result;
}

/* A callback on a thread that the runtime does not know. */
static uint64_t run_on_new_cpu(struct urt_closure* k, void** args)
{
    urt* u = k->u;
    urt_thread* t = NULL;
    urt_object* o;
    SEVMCpu* cpu;
    uint64_t result;
    int e;
    if (SEVM_PrepareCallEx(u->vm, u->options.stack_size, &cpu) != SEVM_OK)
        pal_exit(URT_EXIT_TRAP);
    t = urt_thread_new(u, cpu, &e);
    if (!t)
        urt_die(cpu, SEVM_ERR_OUT_OF_MEMORY, "no memory for a callback on a native thread");
    pal_mutex_lock(u->threads_lock);
    t->detached = 1;
    u->running_threads++;
    pal_mutex_unlock(u->threads_lock);
    t->native_calls = 1;
    result = run_guest(k, cpu, 0, args);
    SEVM_DestroyVM_CPU(cpu);
    while (urt_object_remove(u, (uint64_t)t->object.handle, OBJ_THREAD, &o) == -U_EBUSY)
        pal_yield();
    urt_thread_free(t);
    pal_mutex_lock(u->threads_lock);
    u->running_threads--;
    pal_mutex_unlock(u->threads_lock);
    return result;
}

static void on_native_call(ffi_cif* cif, void* out, void** args, void* user)
{
    struct urt_closure* k = (struct urt_closure*)user;
    urt_thread* t = (urt_thread*)pal_current();
    uint64_t result;
    (void)cif;
    pal_mutex_lock(k->u->objects_lock);
    k->running++;
    pal_mutex_unlock(k->u->objects_lock);
    if (t) {
        SEVM_ExitBlocking(t->cpu);
        t->native_calls++;
        result = run_guest(k, t->cpu, 1, args);
        t->native_calls--;
        SEVM_EnterBlocking(t->cpu);
    } else {
        result = run_on_new_cpu(k, args);
    }
    to_result((value*)out, k->s.result, result);
    pal_mutex_lock(k->u->objects_lock);
    k->running--;
    pal_mutex_unlock(k->u->objects_lock);
    release_closure(k->u, k);
}

static int64_t sys_create_closure(urt_call* c)
{
    struct urt_closure* k;
    if (!allowed(c))
        return 0;
    k = (struct urt_closure*)calloc(1, sizeof *k);
    if (!k)
        return 0;
    if (!read_signature(c, &k->s, c->a[1], c->a[2], 0)) {
        free(k);
        return 0;
    }
    k->u = c->u;
    k->guest = c->a[0];
    k->writable = (ffi_closure*)ffi_closure_alloc(sizeof *k->writable, &k->address);
    if (!k->writable ||
        ffi_prep_closure_loc(k->writable, &k->s.cif, on_native_call, k, k->address) != FFI_OK) {
        if (k->writable)
            ffi_closure_free(k->writable);
        free_signature(&k->s);
        free(k);
        return 0;
    }
    pal_mutex_lock(c->u->objects_lock);
    k->next = c->u->closures;
    c->u->closures = k;
    pal_mutex_unlock(c->u->objects_lock);
    return (int64_t)(uintptr_t)k->address;
}

static int64_t sys_free_closure(urt_call* c)
{
    struct urt_closure* k;
    if (!allowed(c))
        return 0;
    pal_mutex_lock(c->u->objects_lock);
    for (k = c->u->closures; k; k = k->next)
        if ((uint64_t)(uintptr_t)k->address == c->a[0] && !k->freed) {
            k->freed = 1;
            break;
        }
    pal_mutex_unlock(c->u->objects_lock);
    if (!k)
        return urt_trap(c, "ffi.free_closure: 0x%llX is not a closure", (unsigned long long)c->a[0]);
    release_closure(c->u, k);
    return 0;
}

/* ---- Native memory ------------------------------------------------------------------------------------ */

static int64_t sys_map(urt_call* c)
{
    uint32_t slot;
    if (!allowed(c) || !c->a[0] || c->a[0] > UINTPTR_MAX || !c->a[1] || c->a[1] > UINT32_MAX)
        return 0;
    slot = SEVM_MemMap(c->u->vm, (void*)(uintptr_t)c->a[0], (uint32_t)c->a[1], NULL);
    return slot ? (int64_t)SEVM_MAKE_PTR(slot, 0) : 0;
}

static int64_t sys_unmap(urt_call* c)
{
    if (allowed(c) && SEVM_FreeMem(c->cpu, c->a[0]) != SEVM_OK)
        urt_trap(c, "ffi.unmap: 0x%08X:0x%08X was not mapped", (unsigned)SEVM_PTR_SLOT(c->a[0]),
                 (unsigned)SEVM_PTR_OFFSET(c->a[0]));
    return 0;
}

/* Only after all threads have ended and with no closure left. Libraries stay
 * open: they may have threads of their own. */
void urt_library_free(urt_object* o)
{
    if (o->kind == OBJ_FUNCTION)
        free_signature(&((ffi_function*)o)->s);
    free(o);
}

#else /* without libffi */

static int64_t missing(urt_call* c)
{
    return urt_trap(c, "this sevm-urt was built without FFI (SEVM_URT_FFI=OFF)");
}
#define sys_load_lib missing
#define sys_bind_fn missing
#define sys_invoke missing
#define sys_create_closure missing
#define sys_free_lib missing
#define sys_map missing
#define sys_unmap missing
#define sys_free_closure missing

void urt_library_free(urt_object* o)
{
    free(o);
}
#endif

const urt_syscall urt_ffi_calls[] = {
    { 16, 0x01, 1, "ffi.load_lib", sys_load_lib },
    { 16, 0x02, 4, "ffi.bind_fn", sys_bind_fn },
    { 16, 0x03, URT_ANY_ARGC, "ffi.invoke", sys_invoke },
    { 16, 0x04, 3, "ffi.create_closure", sys_create_closure },
    { 16, 0x05, 1, "ffi.free_lib", sys_free_lib },
    { 16, 0x06, 2, "ffi.map", sys_map },
    { 16, 0x07, 1, "ffi.unmap", sys_unmap },
    { 16, 0x08, 1, "ffi.free_closure", sys_free_closure },
    { 0, 0, 0, NULL, NULL }
};
