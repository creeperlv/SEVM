#include "internal.h"

#include <stdio.h>
#include <string.h>

/* ---- CPU lifecycle ---------------------------------------------------------------- */

SEVM_Status SEVM_PrepareCallEx(SEVM* vm, uint32_t stack_size, SEVMCpu** out)
{
    SEVMCpu* cpu;
    if (!vm || !out)
        return SEVM_ERR_INVALID_ARGUMENT;
    *out = NULL;
    cpu = (SEVMCpu*)sevm_calloc(vm, sizeof *cpu);
    if (cpu) {
        cpu->host = (sevm_frame*)sevm_calloc(vm, sizeof *cpu->host);
        if (stack_size)
            cpu->stack = (uint8_t*)sevm_calloc(vm, stack_size);
    }
    if (!cpu || !cpu->host || (stack_size && !cpu->stack)) {
        if (cpu) {
            sevm_free(vm, cpu->host);
            sevm_free(vm, cpu->stack);
            sevm_free(vm, cpu);
        }
        return SEVM_ERR_OUT_OF_MEMORY;
    }
    cpu->vm = vm;
    cpu->frame = cpu->host;
    cpu->stack_size = stack_size;
    sevm_lock(vm);
    cpu->prev = vm->last_cpu;
    if (vm->last_cpu)
        vm->last_cpu->next = cpu;
    else
        vm->cpus = cpu;
    vm->last_cpu = cpu;
#ifndef SEVM_NO_SCHEDULER
    cpu->serial = ++vm->next_serial;
#endif
    sevm_unlock(vm);
    *out = cpu;
    return SEVM_OK;
}

SEVM_Status SEVM_PrepareCall(SEVM* vm, SEVMCpu** out)
{
    return SEVM_PrepareCallEx(vm, vm ? vm->config.stack_size : 0, out);
}

SEVM_Status SEVM_CreateVM_CPU(SEVM* vm, SEVMCpu** out)
{
    return SEVM_PrepareCallEx(vm, 0, out);
}

void SEVM_DestroyVM_CPU(SEVMCpu* cpu)
{
    SEVM* vm;
    sevm_frame* f;
    if (!cpu)
        return;
    vm = cpu->vm;
#ifndef SEVM_NO_SCHEDULER
    sevm_thread_gone(cpu);
#endif
    sevm_lock(vm);
    if (cpu->prev)
        cpu->prev->next = cpu->next;
    else
        vm->cpus = cpu->next;
    if (cpu->next)
        cpu->next->prev = cpu->prev;
    else
        vm->last_cpu = cpu->prev;
    sevm_unlock(vm);
#ifndef SEVM_NO_GC
    if (cpu->gc_stack)
        sevm_mem_free(vm, NULL, cpu->gc_stack); /* fails if the guest released it */
#endif
    for (f = cpu->host; f;) {
        sevm_frame* next = f->next;
        sevm_free(vm, f);
        f = next;
    }
    sevm_free(vm, cpu->stack);
    sevm_free(vm, cpu);
}

SEVM* SEVM_GetVM(const SEVMCpu* cpu)
{
    return cpu->vm;
}

void SEVM_SetUserData(SEVMCpu* cpu, void* data)
{
    cpu->user = data;
}

void* SEVM_GetUserData(const SEVMCpu* cpu)
{
    return cpu->user;
}

int64_t SEVM_GetExitCode(const SEVMCpu* cpu)
{
    return cpu->exit_code;
}

/* ---- Stack trace --------------------------------------------------------------------- */

static const sevm_symbol* function_at(const SEVMModule* m, uint32_t pc)
{
    const sevm_symbol* best = NULL;
    uint32_t i;
    for (i = 0; i < m->symbol_count; i++) {
        const sevm_symbol* s = &m->symbols[i];
        if (s->type == SEVM_SYM_FUNCTION && !(s->flags & SEVM_SYM_FLAG_IMPORT) &&
            s->offset <= pc && (!best || s->offset > best->offset))
            best = s;
    }
    return best;
}

/* "module!function+0x10". The caller releases it. NULL without memory. */
static char* describe(const SEVMModule* m, uint32_t pc, size_t* length)
{
    const sevm_symbol* s = function_at(m, pc);
    size_t size = strlen(m->name) + (s ? strlen(s->name) : 0) + 16;
    char* text = (char*)sevm_alloc(m->vm, size);
    int n;
    if (!text)
        return NULL;
    n = s ? snprintf(text, size, "%s!%s+0x%X", m->name, s->name, (unsigned)(pc - (uint32_t)s->offset))
          : snprintf(text, size, "%s!0x%X", m->name, (unsigned)pc);
    *length = n > 0 ? (size_t)n : 0;
    return text;
}

/* trace(buf, count): the code address of each frame, innermost first. Returns the depth. */
static SEVM_Status guest_trace(SEVMCpu* cpu, const uint64_t* args, uint64_t* ret)
{
    const sevm_frame* f;
    uint64_t depth = 0;
    for (f = cpu->frame; f && f->module; f = f->prev, depth++) {
        uint8_t address[8];
        SEVM_Status s;
        if (depth >= args[1])
            continue;
        sevm_wr64(address, SEVM_MAKE_PTR(f->module->code_slot, f == cpu->frame ? f->pc : f->pc - 8));
        if (SEVM_PTR_OFFSET(args[0]) > UINT32_MAX - depth * 8)
            return sevm_trap(cpu, SEVM_ERR_OUT_OF_BOUNDS, "the buffer of a stack trace is too short");
        s = SEVM_WriteMemValuePtr(cpu, args[0] + depth * 8, address, 8);
        if (s != SEVM_OK)
            return s;
    }
    *ret = depth;
    return SEVM_OK;
}

/* symbol(address, buf, len): the text for an address of `trace`. Returns its length, 0 if it is no code. */
static SEVM_Status guest_symbol(SEVMCpu* cpu, const uint64_t* args, uint64_t* ret)
{
    const SEVMModule* m;
    SEVM_Status s = SEVM_OK;
    size_t length = 0;
    char* text;
    sevm_lock(cpu->vm);
    for (m = cpu->vm->modules; m && m->code_slot != SEVM_PTR_SLOT(args[0]); m = m->next)
        ;
    sevm_unlock(cpu->vm);
    if (!m || SEVM_PTR_OFFSET(args[0]) >= m->code_length)
        return SEVM_OK;
    text = describe(m, SEVM_PTR_OFFSET(args[0]), &length);
    if (!text)
        return SEVM_ERR_OUT_OF_MEMORY;
    if (length > UINT32_MAX)
        length = UINT32_MAX;
    if (args[2])
        s = SEVM_WriteMemValuePtr(cpu, args[1], text, (uint32_t)(args[2] < length ? args[2] : length));
    sevm_free(cpu->vm, text);
    *ret = length;
    return s;
}

static SEVM_Status trace_call(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t count,
                              uint64_t* ret, void* user)
{
    (void)ns;
    (void)user;
    if (count != (fn == SEVM_TRACE_FRAMES ? 2 : 3))
        return sevm_trap(cpu, SEVM_ERR_TRAP, "wrong number of arguments");
    return fn == SEVM_TRACE_FRAMES ? guest_trace(cpu, args, ret) : guest_symbol(cpu, args, ret);
}

SEVM_Status sevm_add_trace(SEVM* vm)
{
    SEVM_Status s = SEVM_SetSyscall(vm, SEVM_TRACE_NAMESPACE, SEVM_TRACE_FRAMES, trace_call, NULL);
    return s == SEVM_OK ? SEVM_SetSyscall(vm, SEVM_TRACE_NAMESPACE, SEVM_TRACE_SYMBOL, trace_call, NULL) : s;
}

size_t SEVM_GetStackTrace(const SEVMCpu* cpu, char* buffer, size_t capacity)
{
    const sevm_frame* f;
    size_t total = 0;
    uint32_t shown = 0;
    if (capacity)
        buffer[0] = 0;
    for (f = cpu->frame; f && f->module; f = f->prev) {
        uint32_t pc = f == cpu->frame ? f->pc : f->pc - 8; /* callers hold the return address */
        char* at = total < capacity ? buffer + total : NULL;
        size_t room = total < capacity ? capacity - total : 0;
        int n = 0;
        if (++shown == 33 && f->depth > 32) { /* deep recursion: keep both ends */
            n = snprintf(at, room, "  ... %u more calls ...\n", (unsigned)(f->depth - 32));
            while (f->depth > 33)
                f = f->prev;
        } else {
            size_t length;
            char* text = describe(f->module, pc, &length);
            if (text)
                n = snprintf(at, room, "  at %s\n", text);
            sevm_free(cpu->vm, text);
        }
        if (n > 0)
            total += (size_t)n;
    }
    return total;
}

/* ---- Registers and typed access --------------------------------------------------------- */

void* SEVM_GetRegValuePtr(SEVMCpu* cpu, uint8_t id)
{
    return &cpu->frame->r[id];
}

static void set_register(SEVMCpu* cpu, uint8_t id, uint8_t dtype, uint64_t bits)
{
    if (cpu->state == SEVM_CPU_TRAPPED && !cpu->run_depth)
        sevm_unwind(cpu);
    cpu->frame->r[id] = sevm_canonical(dtype, bits);
}

static uint64_t read_memory(SEVMCpu* cpu, uint64_t ptr, uint32_t size)
{
    uint8_t b[8] = { 0 };
    SEVM_GetMemValuePtrWrite(cpu, ptr, size, b);
    return sevm_rd64(b);
}

static SEVM_Status write_memory(SEVMCpu* cpu, uint64_t ptr, uint32_t size, uint64_t bits)
{
    uint8_t b[8];
    sevm_wr64(b, bits);
    return SEVM_WriteMemValuePtr(cpu, ptr, b, size);
}

#define DEFINE_TYPED(name, type, carrier, dtype)                                          \
    type SEVM_GetRegValue_##name(SEVMCpu* cpu, uint8_t id)                                \
    {                                                                                     \
        carrier c = (carrier)cpu->frame->r[id];                                           \
        type v;                                                                           \
        memcpy(&v, &c, sizeof v);                                                         \
        return v;                                                                         \
    }                                                                                     \
    void SEVM_SetRegValue_##name(SEVMCpu* cpu, uint8_t id, type value)                    \
    {                                                                                     \
        carrier c;                                                                        \
        memcpy(&c, &value, sizeof c);                                                     \
        set_register(cpu, id, dtype, c);                                                  \
    }                                                                                     \
    type SEVM_GetMemValue_##name(SEVMCpu* cpu, uint64_t ptr)                              \
    {                                                                                     \
        carrier c = (carrier)read_memory(cpu, ptr, (uint32_t)sizeof(type));               \
        type v;                                                                           \
        memcpy(&v, &c, sizeof v);                                                         \
        return v;                                                                         \
    }                                                                                     \
    SEVM_Status SEVM_SetMemValue_##name(SEVMCpu* cpu, uint64_t ptr, type value)           \
    {                                                                                     \
        carrier c;                                                                        \
        memcpy(&c, &value, sizeof c);                                                     \
        return write_memory(cpu, ptr, (uint32_t)sizeof(type), c);                         \
    }

DEFINE_TYPED(int8, int8_t, uint8_t, SEVM_T_INT8)
DEFINE_TYPED(int16, int16_t, uint16_t, SEVM_T_INT16)
DEFINE_TYPED(int32, int32_t, uint32_t, SEVM_T_INT32)
DEFINE_TYPED(int64, int64_t, uint64_t, SEVM_T_INT64)
DEFINE_TYPED(uint8, uint8_t, uint8_t, SEVM_T_UINT8)
DEFINE_TYPED(uint16, uint16_t, uint16_t, SEVM_T_UINT16)
DEFINE_TYPED(uint32, uint32_t, uint32_t, SEVM_T_UINT32)
DEFINE_TYPED(uint64, uint64_t, uint64_t, SEVM_T_UINT64)
DEFINE_TYPED(float, float, uint32_t, SEVM_T_SINGLE)
DEFINE_TYPED(double, double, uint64_t, SEVM_T_DOUBLE)
