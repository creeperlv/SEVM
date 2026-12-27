/* Exceptions, and the failures that can become one. The interpreter calls these functions with the pc of
 * the instruction in its frame. After SEVM_OK, it continues with the frame and pc that they left.
 * They are not in interp.c, because more code there makes its loop slower. */
#include "internal.h"

#include <string.h>

/* Continues in the innermost frame that has a handler, without the frames inside of it. 0 if there is
 * none before the next host function. */
static int throw_value(SEVMCpu* cpu, uint64_t value)
{
    sevm_frame* f = cpu->frame;
    while (!f->handler) {
        if (f->barrier || f->prev == cpu->host)
            return 0;
        f = f->prev;
    }
    f->pc = f->handler - 1;
    f->handler = 0;
    f->r[f->handler_reg] = value;
    cpu->frame = f;
    return 1;
}

static int throw_null(SEVMCpu* cpu, uint64_t ptr)
{
    return SEVM_PTR_SLOT(ptr) == SEVM_SLOT_NULL && throw_value(cpu, SEVM_EXC_NULL_POINTER);
}

SEVM_Status sevm_exception(SEVMCpu* cpu, const uint8_t* ip)
{
    sevm_frame* f = cpu->frame;
    if (ip[1] == SEVM_EXC_HANDLER) {
        uint32_t offset = sevm_rd32(ip + 4);
        if (offset & 7)
            return sevm_trap(cpu, SEVM_ERR_TRAP, "misaligned exception handler");
        /* The same check as for jumps. */
        if (offset && ((offset & 0x80000000u) ? f->pc < 0u - offset : offset >= f->module->code_length - f->pc))
            return sevm_trap(cpu, SEVM_ERR_TRAP, "exception handler outside of the code section");
        f->handler_reg = ip[2];
        f->handler = offset ? f->pc + offset + 1 : 0;
    } else if (ip[1] != SEVM_EXC_THROW) {
        return sevm_trap(cpu, SEVM_ERR_TRAP, "unknown exception operation %u", ip[1]);
    } else if (throw_value(cpu, f->r[ip[2]])) {
        return SEVM_OK;
    }
    f->pc += 8;
    return SEVM_OK;
}

SEVM_Status sevm_access_failed(SEVMCpu* cpu, SEVM_Status s, const char* what, uint64_t ptr, uint64_t length)
{
    const char* why = s == SEVM_ERR_READONLY_WRITE       ? "read-only memory"
                      : SEVM_PTR_SLOT(ptr) == SEVM_SLOT_NULL ? "null pointer"
                                                             : "out of bounds";
    if (throw_null(cpu, ptr))
        return SEVM_OK;
    return sevm_trap(cpu, s, "%s of %llu bytes at 0x%08X:0x%08X: %s", what,
                     (unsigned long long)length, (unsigned)SEVM_PTR_SLOT(ptr),
                     (unsigned)SEVM_PTR_OFFSET(ptr), why);
}

SEVM_Status sevm_call_failed(SEVMCpu* cpu, uint64_t ptr)
{
    if (throw_null(cpu, ptr))
        return SEVM_OK;
    return sevm_trap(cpu, SEVM_ERR_TRAP, "0x%08X:0x%08X is not a function", (unsigned)SEVM_PTR_SLOT(ptr),
                     (unsigned)SEVM_PTR_OFFSET(ptr));
}

SEVM_Status sevm_math2_failed(SEVMCpu* cpu, const uint8_t* ip, int result)
{
    if (result != 2)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "illegal math2 operation %u for data type %u", ip[1], ip[2]);
    if (throw_value(cpu, SEVM_EXC_DIVIDE_BY_ZERO))
        return SEVM_OK;
    return sevm_trap(cpu, SEVM_ERR_TRAP, "integer division by zero");
}

/* ---- Exceptions of host functions ------------------------------------------------------- */

int sevm_set_thrown(SEVMCpu* cpu, const char* type, size_t type_length, const char* message,
                    size_t message_length, int uncaught)
{
    sevm_thrown* t = &cpu->thrown;
    char* text = NULL;
    if (type_length < SIZE_MAX - 2 && message_length < SIZE_MAX - 2 - type_length)
        text = (char*)sevm_alloc(cpu->vm, type_length + message_length + 2);
    sevm_free(cpu->vm, t->text);
    memset(t, 0, sizeof *t);
    if (!text)
        return 0;
    if (type_length)
        memcpy(text, type, type_length);
    text[type_length] = 0;
    if (message_length)
        memcpy(text + type_length + 1, message, message_length);
    text[type_length + 1 + message_length] = 0;
    t->text = text;
    t->type_length = type_length;
    t->message_length = message_length;
    t->uncaught = uncaught;
    return 1;
}

SEVM_Status SEVM_Throw(SEVMCpu* cpu, const char* type, const char* message)
{
    if (!cpu || !cpu->run_depth || cpu->state != SEVM_CPU_ACTIVE || !type || !*type)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!message)
        message = "";
    if (!sevm_set_thrown(cpu, type, strlen(type), message, strlen(message), 0))
        return sevm_trap(cpu, SEVM_ERR_OUT_OF_MEMORY, "out of memory for an exception");
    cpu->state = SEVM_CPU_THROWING;
    return SEVM_ERR_TRAP;
}

SEVM_Status sevm_host_failed(SEVMCpu* cpu)
{
    const sevm_thrown* t = &cpu->thrown;
    if (cpu->state == SEVM_CPU_TRAPPED)
        return cpu->status;
    cpu->state = SEVM_CPU_ACTIVE;
    if (throw_value(cpu, SEVM_EXC_HOST))
        return SEVM_OK;
    cpu->thrown.uncaught = 1;
    return sevm_trap(cpu, SEVM_ERR_TRAP, "Unhandled exception. %s%s%s", t->text, t->message_length ? ": " : "",
                     t->text + t->type_length + 1);
}

const char* SEVM_GetUncaughtType(const SEVMCpu* cpu)
{
    return cpu && cpu->thrown.uncaught ? cpu->thrown.text : NULL;
}

const char* SEVM_GetUncaughtMessage(const SEVMCpu* cpu)
{
    return cpu && cpu->thrown.uncaught ? cpu->thrown.text + cpu->thrown.type_length + 1 : NULL;
}
