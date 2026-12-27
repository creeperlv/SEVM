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
    sevm_free(vm, cpu->thrown.text);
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

typedef struct {
    const char* file; /* without a NUL */
    size_t length;    /* of the name; 0: not known */
    uint32_t line;
} source_line;

#define LINES_HEADER 12u
#define LINES_ROW 12u

/* Looks into the global `$lines`, see "Source lines" in docs/DESIGN.md. It is memory of the guest and can
 * have any content, so every number is read once and checked. */
static source_line line_at(const SEVMModule* m, uint32_t pc)
{
    source_line found = { NULL, 0, 0 };
    const uint8_t *table, *rows, *end;
    uint32_t i, size, files, count, low = 0, high, file, name;
    for (i = 0; i < m->symbol_count; i++)
        if (m->symbols[i].type == SEVM_SYM_GLOBAL && !(m->symbols[i].flags & SEVM_SYM_FLAG_IMPORT) &&
            !strcmp(m->symbols[i].name, "$lines"))
            break;
    if (i == m->symbol_count || m->symbols[i].offset > m->data_length ||
        m->symbols[i].size > m->data_length - m->symbols[i].offset || m->symbols[i].size < LINES_HEADER)
        return found;
    table = m->data + m->symbols[i].offset;
    size = (uint32_t)m->symbols[i].size;
    files = sevm_rd32(table + 4);
    count = sevm_rd32(table + 8);
    if (sevm_rd32(table) != 1 || files > (size - LINES_HEADER) / 4 ||
        count > (size - LINES_HEADER - files * 4) / LINES_ROW)
        return found;
    rows = table + LINES_HEADER + (size_t)files * 4;
    for (high = count; low < high;) { /* the last row that begins at or before pc */
        uint32_t middle = low + (high - low) / 2;
        if (sevm_rd32(rows + (size_t)middle * LINES_ROW) <= pc)
            low = middle + 1;
        else
            high = middle;
    }
    if (!low)
        return found;
    rows += (size_t)(low - 1) * LINES_ROW;
    file = sevm_rd32(rows + 4);
    found.line = sevm_rd32(rows + 8);
    if (!found.line || file >= files)
        return found;
    name = sevm_rd32(table + LINES_HEADER + (size_t)file * 4);
    if (name >= size)
        return found;
    end = (const uint8_t*)memchr(table + name, 0, size - name);
    if (!end)
        return found;
    found.file = (const char*)table + name;
    found.length = (size_t)(end - (table + name));
    return found;
}

/* "module!function+0x10 in File.cs:12". The caller releases it. NULL without memory. */
static char* describe(const SEVMModule* m, uint32_t pc, size_t* length)
{
    const sevm_symbol* s = function_at(m, pc);
    source_line line = line_at(m, pc);
    size_t size = strlen(m->name) + (s ? strlen(s->name) : 0) + 16, used;
    char* text = (char*)sevm_alloc(m->vm, size + line.length + 16);
    int n;
    if (!text)
        return NULL;
    n = s ? snprintf(text, size, "%s!%s+0x%X", m->name, s->name, (unsigned)(pc - (uint32_t)s->offset))
          : snprintf(text, size, "%s!0x%X", m->name, (unsigned)pc);
    used = n > 0 ? (size_t)n : 0;
    if (line.length) {
        memcpy(text + used, " in ", 4);
        memcpy(text + used + 4, line.file, line.length);
        used += 4 + line.length;
        n = snprintf(text + used, 12, ":%u", (unsigned)line.line);
        used += n > 0 ? (size_t)n : 0;
    }
    *length = used;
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

/* thrown(part, buf, len): the type (0) or the message (1) of the last exception from the host. Returns its length. */
static SEVM_Status guest_thrown(SEVMCpu* cpu, const uint64_t* args, uint64_t* ret)
{
    const sevm_thrown* t = &cpu->thrown;
    size_t length;
    if (args[0] > 1)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "an exception has no part %llu", (unsigned long long)args[0]);
    if (!t->text)
        return SEVM_OK;
    length = args[0] ? t->message_length : t->type_length;
    if (length > INT32_MAX)
        length = INT32_MAX;
    *ret = length;
    if (args[2] < length)
        length = (size_t)args[2];
    return length ? SEVM_WriteMemValuePtr(cpu, args[1], args[0] ? t->text + t->type_length + 1 : t->text, (uint32_t)length)
                  : SEVM_OK;
}

#define MAX_REPORTED 65536u

/* Cuts at the start of a character. */
static size_t shorten(const uint8_t* text, uint64_t length)
{
    size_t n = MAX_REPORTED;
    if (length <= MAX_REPORTED)
        return (size_t)length;
    while (n && (text[n] & 0xC0) == 0x80)
        n--;
    return n;
}

/* uncaught(type, type_len, message, message_len): for the host. The guest then ends the call. */
static SEVM_Status guest_uncaught(SEVMCpu* cpu, const uint64_t* args)
{
    static const uint8_t none = 0;
    SEVM_Status s = SEVM_OK;
    const uint8_t* type = args[1] ? sevm_access(cpu, args[0], args[1], 0, &s) : &none;
    const uint8_t* message = args[3] ? sevm_access(cpu, args[2], args[3], 0, &s) : &none;
    if (!type || !message)
        return s;
    /* Without memory, the host gets only the text of the trap. */
    sevm_set_thrown(cpu, (const char*)type, shorten(type, args[1]), (const char*)message, shorten(message, args[3]), 1);
    return SEVM_OK;
}

static SEVM_Status trace_call(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t count,
                              uint64_t* ret, void* user)
{
    (void)ns;
    (void)user;
    if (count != (fn == SEVM_TRACE_FRAMES ? 2 : fn == SEVM_TRACE_UNCAUGHT ? 4 : 3))
        return sevm_trap(cpu, SEVM_ERR_TRAP, "wrong number of arguments");
    switch (fn) {
    case SEVM_TRACE_FRAMES: return guest_trace(cpu, args, ret);
    case SEVM_TRACE_SYMBOL: return guest_symbol(cpu, args, ret);
    case SEVM_TRACE_THROWN: return guest_thrown(cpu, args, ret);
    default: return guest_uncaught(cpu, args);
    }
}

SEVM_Status sevm_add_trace(SEVM* vm)
{
    SEVM_Status s = SEVM_OK;
    uint16_t fn;
    for (fn = SEVM_TRACE_FRAMES; s == SEVM_OK && fn <= SEVM_TRACE_UNCAUGHT; fn++)
        s = SEVM_SetSyscall(vm, SEVM_TRACE_NAMESPACE, fn, trace_call, NULL);
    return s;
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
