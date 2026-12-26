#include "internal.h"

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define STR_(x) #x
#define STR(x) STR_(x)

const char* SEVM_GetVersion(void)
{
    return STR(SEVM_VERSION_MAJOR) "." STR(SEVM_VERSION_MINOR) "." STR(SEVM_VERSION_PATCH);
}

uint32_t SEVM_GetAbiVersion(void)
{
    return SEVM_ABI_VERSION;
}

const char* SEVM_StatusName(SEVM_Status status)
{
    static const char* const names[] = {
        "SEVM_OK", "SEVM_HALTED", "SEVM_ERR_INVALID_BINARY", "SEVM_ERR_INVALID_SIGNATURE",
        "SEVM_ERR_UNRESOLVED_SYMBOL", "SEVM_ERR_OUT_OF_BOUNDS", "SEVM_ERR_READONLY_WRITE",
        "SEVM_ERR_TRAP", "SEVM_YIELDED", "SEVM_ERR_OUT_OF_MEMORY", "SEVM_ERR_INVALID_ARGUMENT"
    };
    if (status < 0 || (size_t)status >= sizeof names / sizeof names[0])
        return "unknown status";
    return names[status];
}

/* ---- Hooks ------------------------------------------------------------------- */

static void* default_alloc(void* user, size_t size)
{
    (void)user;
    return malloc(size);
}

static void default_free(void* user, void* ptr)
{
    (void)user;
    free(ptr);
}

void* sevm_alloc(SEVM* vm, size_t size)
{
    return vm->config.alloc(vm->config.user, size ? size : 1);
}

void* sevm_calloc(SEVM* vm, size_t size)
{
    void* p = sevm_alloc(vm, size);
    if (p)
        memset(p, 0, size);
    return p;
}

void sevm_free(SEVM* vm, void* ptr)
{
    if (ptr)
        vm->config.free(vm->config.user, ptr);
}

void sevm_lock(SEVM* vm)
{
    if (vm->mutex)
        vm->config.mutex_lock(vm->config.user, vm->mutex);
}

void sevm_unlock(SEVM* vm)
{
    if (vm->mutex)
        vm->config.mutex_unlock(vm->config.user, vm->mutex);
}

/* ---- Errors ------------------------------------------------------------------- */

SEVM_Status sevm_vm_error(SEVM* vm, SEVM_Status status, const char* format, ...)
{
    va_list args;
    va_start(args, format);
    vsnprintf(vm->error, sizeof vm->error, format, args);
    va_end(args);
    return status;
}

SEVM_Status sevm_cpu_error(SEVMCpu* cpu, SEVM_Status status, const char* format, ...)
{
    va_list args;
    va_start(args, format);
    vsnprintf(cpu->error, sizeof cpu->error, format, args);
    va_end(args);
    return status;
}

const char* SEVM_GetLastError(const SEVM* vm)
{
    return vm ? vm->error : "";
}

const char* SEVM_GetLastErrorCPU(const SEVMCpu* cpu)
{
    return cpu ? cpu->error : "";
}

/* ---- VM ------------------------------------------------------------------------- */

SEVM_Status SEVM_CreateVM(SEVM** out)
{
    return SEVM_CreateVMEx(NULL, out);
}

SEVM_Status SEVM_CreateVMEx(const SEVM_Config* config, SEVM** out)
{
    SEVM_Config c;
    SEVM* vm;
    int hooks;
    if (!out)
        return SEVM_ERR_INVALID_ARGUMENT;
    *out = NULL;
    memset(&c, 0, sizeof c);
    if (config) {
        if (config->struct_size < offsetof(SEVM_Config, user))
            return SEVM_ERR_INVALID_ARGUMENT;
        memcpy(&c, config, config->struct_size < sizeof c ? config->struct_size : sizeof c);
    }
    if (!c.alloc != !c.free)
        return SEVM_ERR_INVALID_ARGUMENT;
    hooks = !!c.mutex_create + !!c.mutex_destroy + !!c.mutex_lock + !!c.mutex_unlock;
    if (hooks != 0 && hooks != 4)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!c.mutex_wait != !c.mutex_wake || (c.mutex_wait && !hooks))
        return SEVM_ERR_INVALID_ARGUMENT;
#ifdef SEVM_NO_THREADS
    if (hooks)
        return SEVM_ERR_INVALID_ARGUMENT;
#endif
    if (!c.alloc) {
        c.alloc = default_alloc;
        c.free = default_free;
    }
    if (!c.stack_size)
        c.stack_size = SEVM_DEFAULT_STACK_SIZE;
    if (!c.max_call_depth)
        c.max_call_depth = SEVM_DEFAULT_MAX_DEPTH;

    vm = (SEVM*)c.alloc(c.user, sizeof *vm);
    if (!vm)
        return SEVM_ERR_OUT_OF_MEMORY;
    memset(vm, 0, sizeof *vm);
    vm->config = c;
    vm->next_slot = SEVM_SLOT_FIRST_HEAP;
    vm->module_slot_floor = UINT32_MAX;
    if (hooks) {
        vm->mutex = c.mutex_create(c.user);
        if (!vm->mutex) {
            c.free(c.user, vm);
            return SEVM_ERR_OUT_OF_MEMORY;
        }
    }
    if (sevm_add_trace(vm) != SEVM_OK) {
        SEVM_DestroyVM(vm);
        return SEVM_ERR_OUT_OF_MEMORY;
    }
    *out = vm;
    return SEVM_OK;
}

void SEVM_DestroyVM(SEVM* vm)
{
    SEVM_Config c;
    void* mutex;
    if (!vm)
        return;
    while (vm->cpus)
        SEVM_DestroyVM_CPU(vm->cpus);
    sevm_memory_destroy(vm);
    while (vm->modules) {
        SEVMModule* next = vm->modules->next;
        sevm_module_destroy(vm->modules);
        vm->modules = next;
    }
    while (vm->natives) {
        sevm_native* next = vm->natives->next;
        sevm_free(vm, vm->natives->library);
        sevm_free(vm, vm->natives->name);
        sevm_free(vm, vm->natives);
        vm->natives = next;
    }
    sevm_free(vm, vm->syscalls);
#ifndef SEVM_NO_GC
    sevm_free(vm, vm->gc.roots);
    sevm_free(vm, vm->gc.handles);
#endif
#ifndef SEVM_NO_SCHEDULER
    sevm_threads_destroy(vm);
#endif
    c = vm->config;
    mutex = vm->mutex;
    if (mutex)
        c.mutex_destroy(c.user, mutex);
    c.free(c.user, vm);
}

void SEVM_SetPanicHandler(SEVM* vm, SEVM_PanicHandler handler, void* user)
{
    vm->panic = handler;
    vm->panic_user = user;
}

void SEVM_SetModuleResolverFunc(SEVM* vm, SEVM_ModuleResolver resolver, void* user)
{
    vm->resolver = resolver;
    vm->resolver_user = user;
}

void SEVM_SetSignatureVerifier(SEVM* vm, SEVM_SignatureVerifier verifier, void* user,
                               int32_t allow_unverified)
{
    vm->verifier = verifier;
    vm->verifier_user = user;
    vm->allow_unverified = allow_unverified != 0;
}

void SEVM_RequestStop(SEVM* vm, int64_t exit_code)
{
    sevm_lock(vm);
    if (!sevm_load_u32(&vm->stop)) {
        vm->stop_code = exit_code;
        sevm_store_u32(&vm->stop, 1);
    }
    sevm_unlock(vm);
}

/* ---- Host functions ---------------------------------------------------------------- */

static uint32_t hash_key(uint32_t key)
{
    key ^= key >> 15;
    key *= 0x2C1B3C6Du;
    return key ^ (key >> 12);
}

static sevm_syscall* probe(sevm_syscall* table, uint32_t capacity, uint32_t key)
{
    uint32_t i = hash_key(key) & (capacity - 1);
    while (table[i].key && table[i].key != key)
        i = (i + 1) & (capacity - 1);
    return &table[i];
}

const sevm_syscall* sevm_find_syscall(const SEVM* vm, uint32_t key)
{
    const sevm_syscall* s;
    if (!vm->syscall_capacity || !key)
        return NULL;
    s = probe(vm->syscalls, vm->syscall_capacity, key);
    return s->key && s->handler ? s : NULL;
}

SEVM_Status SEVM_SetSyscall(SEVM* vm, uint16_t ns_id, uint16_t fn_id, SEVM_HostFunc handler,
                            void* user)
{
    uint32_t key = ((uint32_t)ns_id << 16) | fn_id;
    sevm_syscall* s;
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (ns_id == 0)
        return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT, "syscall namespace 0 is reserved");
    if ((vm->syscall_used + 1) * 2 > vm->syscall_capacity) {
        uint32_t capacity = vm->syscall_capacity ? vm->syscall_capacity * 2 : 64, i;
        sevm_syscall* table = (sevm_syscall*)sevm_calloc(vm, capacity * sizeof *table);
        if (!table)
            return sevm_vm_error(vm, SEVM_ERR_OUT_OF_MEMORY, "out of memory");
        for (i = 0; i < vm->syscall_capacity; i++)
            if (vm->syscalls[i].key)
                *probe(table, capacity, vm->syscalls[i].key) = vm->syscalls[i];
        sevm_free(vm, vm->syscalls);
        vm->syscalls = table;
        vm->syscall_capacity = capacity;
    }
    s = probe(vm->syscalls, vm->syscall_capacity, key);
    if (!s->key)
        vm->syscall_used++;
    s->key = key;
    s->handler = handler;
    s->user = user;
    return SEVM_OK;
}

static char* copy_string(SEVM* vm, const char* s)
{
    size_t n = strlen(s) + 1;
    char* p = (char*)sevm_alloc(vm, n);
    if (p)
        memcpy(p, s, n);
    return p;
}

SEVM_Status SEVM_RegisterNative(SEVM* vm, const char* library, const char* name,
                                SEVM_HostFunc handler, void* user)
{
    sevm_native* n;
    if (!vm || !name || !handler)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!library)
        library = "";
    for (n = vm->natives; n; n = n->next)
        if (!strcmp(n->library, library) && !strcmp(n->name, name))
            return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT,
                                 "native '%.100s' of '%.100s' already exists", name, library);
    n = (sevm_native*)sevm_calloc(vm, sizeof *n);
    if (n) {
        n->library = copy_string(vm, library);
        n->name = copy_string(vm, name);
    }
    if (!n || !n->library || !n->name) {
        if (n) {
            sevm_free(vm, n->library);
            sevm_free(vm, n->name);
            sevm_free(vm, n);
        }
        return sevm_vm_error(vm, SEVM_ERR_OUT_OF_MEMORY, "out of memory");
    }
    n->handler = handler;
    n->user = user;
    n->next = vm->natives;
    vm->natives = n;
    return SEVM_OK;
}
