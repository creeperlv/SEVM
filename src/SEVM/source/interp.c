#include "internal.h"

#include <stdarg.h>
#include <stdio.h>
#include <string.h>

#define MAX_NESTED_LOOPS 200u

SEVM_Status sevm_trap(SEVMCpu* cpu, SEVM_Status status, const char* format, ...)
{
    va_list args;
    if (cpu->state == SEVM_CPU_TRAPPED)
        return cpu->status;
    va_start(args, format);
    vsnprintf(cpu->error, sizeof cpu->error, format, args);
    va_end(args);
    cpu->state = SEVM_CPU_TRAPPED;
    cpu->status = status;
    if (cpu->vm->panic)
        cpu->vm->panic(cpu, status, cpu->error, cpu->vm->panic_user);
    return status;
}

/* ---- Frames --------------------------------------------------------------------- */

SEVM_Status sevm_push_frame(SEVMCpu* cpu, SEVMModule* module, uint32_t pc, const uint64_t* args,
                            uint32_t arg_count, uint8_t ret_reg, uint8_t barrier)
{
    sevm_frame* top = cpu->frame;
    sevm_frame* f = top->next;
    if (top->depth >= cpu->vm->config.max_call_depth)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "stack overflow: more than %u nested calls",
                         (unsigned)cpu->vm->config.max_call_depth);
    if (!f) {
        f = (sevm_frame*)sevm_alloc(cpu->vm, sizeof *f);
        if (!f)
            return sevm_trap(cpu, SEVM_ERR_OUT_OF_MEMORY, "out of memory for a call frame");
        f->next = NULL;
        f->prev = top;
        f->depth = top->depth + 1;
        top->next = f;
    }
    if (arg_count) /* otherwise args can be NULL */
        memcpy(f->r, args, arg_count * sizeof f->r[0]);
    memset(f->r + arg_count, 0, (256 - arg_count) * sizeof f->r[0]);
    f->module = module;
    f->pc = pc;
    f->ret_reg = ret_reg;
    f->barrier = barrier;
    f->handler = 0;
    cpu->frame = f;
    return SEVM_OK;
}

void sevm_unwind(SEVMCpu* cpu)
{
    cpu->frame = cpu->host;
    cpu->state = SEVM_CPU_IDLE;
}

SEVM_Status sevm_finish(SEVMCpu* cpu, uint64_t value)
{
    sevm_unwind(cpu);
    cpu->host->r[0] = value;
    memcpy(&cpu->exit_code, &value, sizeof value);
    return SEVM_HALTED;
}

/* ---- Memory instructions ---------------------------------------------------------- */

static uint64_t load_value(uint8_t dtype, const uint8_t* p)
{
    switch (dtype) {
    case SEVM_T_INT8:
    case SEVM_T_UINT8: return sevm_canonical(dtype, p[0]);
    case SEVM_T_INT16:
    case SEVM_T_UINT16: return sevm_canonical(dtype, sevm_rd16(p));
    case SEVM_T_INT32:
    case SEVM_T_UINT32:
    case SEVM_T_SINGLE: return sevm_canonical(dtype, sevm_rd32(p));
    default: return sevm_rd64(p);
    }
}

static void store_value(uint32_t size, uint8_t* p, uint64_t v)
{
    switch (size) {
    case 1: p[0] = (uint8_t)v; break;
    case 2: sevm_wr16(p, (uint16_t)v); break;
    case 4: sevm_wr32(p, (uint32_t)v); break;
    default: sevm_wr64(p, v); break;
    }
}

static int32_t sign16(const uint8_t* p)
{
    uint32_t v = sevm_rd16(p);
    return v & 0x8000u ? (int32_t)v - 0x10000 : (int32_t)v;
}

/* ---- Interpreter -------------------------------------------------------------------- */

/* NULL if there is no such syscall. The ids may come from registers, so they can be too large. */
static const sevm_syscall* find_syscall(const SEVM* vm, uint64_t ns, uint64_t fn)
{
    if (!ns || (ns | fn) > 0xFFFFu)
        return NULL;
    return sevm_find_syscall(vm, ((uint32_t)ns << 16) | (uint32_t)fn);
}

#define TRAP(...) return sevm_trap(cpu, SEVM_ERR_TRAP, __VA_ARGS__)

/* Runs until the CPU finishes (SEVM_HALTED), `limit` instructions were executed
 * (SEVM_OK), a handler yields, a nested call returns (SEVM_OK), or a trap. */
SEVM_Status sevm_interpret(SEVMCpu* cpu, uint64_t limit)
{
    SEVM* vm = cpu->vm;
    uint64_t remaining = limit ? limit : UINT64_MAX;
    uint32_t fuel = 0;
    sevm_frame* f;
    uint64_t* r;
    const uint8_t* code;
    uint32_t code_length, pc;

#define ENTER_FRAME()                        \
    do {                                     \
        f = cpu->frame;                      \
        r = f->r;                            \
        code = f->module->code;              \
        code_length = f->module->code_length; \
        pc = f->pc;                          \
    } while (0)

    ENTER_FRAME();
    for (;;) {
        const uint8_t* ip;
        if (fuel == 0) {
            f->pc = pc;
            if (sevm_load_u32(&vm->stop)) {
                uint64_t stop_code;
                memcpy(&stop_code, &vm->stop_code, sizeof stop_code);
                return sevm_finish(cpu, stop_code);
            }
            sevm_safepoint(cpu);
            if (remaining == 0)
                return SEVM_OK;
            fuel = remaining < SEVM_QUANTUM ? (uint32_t)remaining : SEVM_QUANTUM;
            if (limit)
                remaining -= fuel;
        }
        fuel--;
        f->pc = pc;
        if (pc >= code_length)
            TRAP("execution left the code section");
        ip = code + pc; /* pc is always a multiple of 8, and so is code_length */

        switch (ip[0]) {
        case SEVM_OP_NOP:
            pc += 8;
            break;

        case SEVM_OP_MATH2: {
            int ok = sevm_math2(ip[1], ip[2], r[ip[3]], r[ip[4]], &r[ip[5]]);
            if (ok != 1) {
                if (sevm_math2_failed(cpu, ip, ok) != SEVM_OK)
                    return cpu->status;
                goto caught;
            }
            pc += 8;
            break;
        }
        case SEVM_OP_MATH1:
            if (!sevm_math1(ip[1], ip[2], r[ip[3]], &r[ip[4]]))
                TRAP("illegal math1 operation %u for data type %u", ip[1], ip[2]);
            pc += 8;
            break;
        case SEVM_OP_CVT:
            if (!sevm_convert(ip[1], ip[2], r[ip[3]], &r[ip[4]]))
                TRAP("illegal conversion from data type %u to %u", ip[1], ip[2]);
            pc += 8;
            break;
        case SEVM_OP_CMP:
            if (!sevm_compare(ip[1], ip[2], r[ip[3]], r[ip[4]], &r[ip[5]]))
                TRAP("illegal comparison %u for data type %u", ip[1], ip[2]);
            pc += 8;
            break;

        case SEVM_OP_HALT:
            return sevm_finish(cpu, r[0]);

        case SEVM_OP_MOV:
            r[ip[2]] = r[ip[1]];
            pc += 8;
            break;

        case SEVM_OP_SET: {
            uint8_t n = ip[2];
            uint64_t v;
            if (n > 8)
                TRAP("invalid immediate length %u", n);
            if (code_length - pc < 16)
                TRAP("truncated instruction");
            v = sevm_rd64(ip + 8);
            r[ip[1]] = n == 8 ? v : v & (((uint64_t)1 << (n * 8)) - 1);
            pc += 16;
            break;
        }

        case SEVM_OP_LOAD_SYM: {
            uint32_t index = sevm_rd32(ip + 4);
            if (index >= f->module->symbol_count || !f->module->symbols[index].address)
                TRAP("symbol %u has no address", (unsigned)index);
            r[ip[1]] = f->module->symbols[index].address;
            pc += 8;
            break;
        }

        case SEVM_OP_LOAD: {
            uint64_t ptr = r[ip[2]];
            uint32_t size = sevm_dtype_size(ip[1]);
            int64_t at = (int64_t)SEVM_PTR_OFFSET(ptr) + sign16(ip + 4);
            SEVM_Status s = SEVM_ERR_OUT_OF_BOUNDS;
            const uint8_t* p = NULL;
            if (!size)
                TRAP("invalid data type %u", ip[1]);
            if (at >= 0 && at <= UINT32_MAX)
                p = sevm_access(cpu, SEVM_MAKE_PTR(SEVM_PTR_SLOT(ptr), at), size, 0, &s);
            if (!p) {
                s = sevm_access_failed(cpu, s, "load", SEVM_MAKE_PTR(SEVM_PTR_SLOT(ptr), at), size);
                if (s != SEVM_OK)
                    return s;
                goto caught;
            }
            r[ip[3]] = load_value(ip[1], p);
            pc += 8;
            break;
        }
        case SEVM_OP_STORE: {
            uint64_t ptr = r[ip[2]];
            uint32_t size = sevm_dtype_size(ip[1]);
            int64_t at = (int64_t)SEVM_PTR_OFFSET(ptr) + sign16(ip + 4);
            SEVM_Status s = SEVM_ERR_OUT_OF_BOUNDS;
            uint8_t* p = NULL;
            if (!size)
                TRAP("invalid data type %u", ip[1]);
            if (at >= 0 && at <= UINT32_MAX)
                p = sevm_access(cpu, SEVM_MAKE_PTR(SEVM_PTR_SLOT(ptr), at), size, 1, &s);
            if (!p) {
                s = sevm_access_failed(cpu, s, "store", SEVM_MAKE_PTR(SEVM_PTR_SLOT(ptr), at), size);
                if (s != SEVM_OK)
                    return s;
                goto caught;
            }
            store_value(size, p, r[ip[3]]);
            pc += 8;
            break;
        }

        case SEVM_OP_ALLOC:
            r[ip[2]] = sevm_mem_alloc(vm, r[ip[1]]);
            pc += 8;
            break;
        case SEVM_OP_FREE:
            if (sevm_mem_free(vm, cpu, r[ip[1]]) != SEVM_OK)
                return sevm_trap(cpu, SEVM_ERR_OUT_OF_BOUNDS,
                                 "free of 0x%08X:0x%08X, which is not an allocated block",
                                 (unsigned)SEVM_PTR_SLOT(r[ip[1]]),
                                 (unsigned)SEVM_PTR_OFFSET(r[ip[1]]));
            pc += 8;
            break;
        case SEVM_OP_REALLOC: {
            uint64_t out;
            if (sevm_mem_realloc(vm, cpu, r[ip[1]], r[ip[2]], &out) != SEVM_OK)
                return sevm_trap(cpu, SEVM_ERR_OUT_OF_BOUNDS,
                                 "realloc of 0x%08X:0x%08X, which is not an allocated block",
                                 (unsigned)SEVM_PTR_SLOT(r[ip[1]]),
                                 (unsigned)SEVM_PTR_OFFSET(r[ip[1]]));
            r[ip[3]] = out;
            pc += 8;
            break;
        }
        case SEVM_OP_MEMCPY: {
            uint64_t src = r[ip[1]], dst = r[ip[2]], n = r[ip[3]];
            if (n) {
                SEVM_Status s = SEVM_OK;
                uint8_t* to;
                const uint8_t* from = sevm_access(cpu, src, n, 0, &s);
                to = from ? sevm_access(cpu, dst, n, 1, &s) : NULL;
                if (!to) {
                    s = sevm_access_failed(cpu, s, from ? "memcpy write" : "memcpy read", from ? dst : src, n);
                    if (s != SEVM_OK)
                        return s;
                    goto caught;
                }
                memmove(to, from, (size_t)n);
            }
            pc += 8;
            break;
        }

        case SEVM_OP_JMP:
        case SEVM_OP_JMP_IF: {
            uint32_t offset;
            if (ip[0] == SEVM_OP_JMP_IF && (r[ip[1]] != 0) == (ip[2] != 0)) {
                pc += 8;
                break;
            }
            offset = sevm_rd32(ip + 4);
            if (offset & 7)
                TRAP("misaligned jump target");
            /* Both directions stay within uint32: a target outside wraps to a
             * value that the fetch check rejects, or is caught here. */
            if ((offset & 0x80000000u) ? pc < 0u - offset : offset >= code_length - pc)
                TRAP("jump out of the code section");
            pc += offset;
            break;
        }

        case SEVM_OP_CALL_SYM: {
            uint32_t index = sevm_rd32(ip + 4);
            const sevm_symbol* s;
            if (ip[1] > 16)
                TRAP("more than 16 direct arguments");
            if (index >= f->module->symbol_count)
                TRAP("invalid symbol index %u", (unsigned)index);
            s = &f->module->symbols[index];
            if (s->type == SEVM_SYM_FUNCTION) {
                f->pc = pc + 8;
                if (sevm_push_frame(cpu, s->target, (uint32_t)s->offset, r, ip[1], ip[2], 0) !=
                    SEVM_OK)
                    return cpu->status;
                ENTER_FRAME();
                break;
            }
            if (s->type == SEVM_SYM_NATIVE) {
                uint64_t ret = 0;
                SEVM_Status st = s->native->handler(cpu, 0, 0, r, ip[1], &ret, s->native->user);
                if (cpu->state != SEVM_CPU_ACTIVE) {
                    if (cpu->state == SEVM_CPU_IDLE)
                        return SEVM_HALTED;
                    if (sevm_host_failed(cpu) != SEVM_OK)
                        return cpu->status;
                    goto caught;
                }
                if (st != SEVM_OK && st != SEVM_YIELDED && st != SEVM_HALTED)
                    return sevm_trap(cpu, st, "native function '%.100s' failed: %.200s", s->name,
                                     cpu->error[0] ? cpu->error : SEVM_StatusName(st));
                if (st == SEVM_HALTED)
                    return sevm_finish(cpu, ret);
                r[ip[2]] = ret;
                pc += 8;
                f->pc = pc;
                if (st == SEVM_YIELDED) {
                    if (cpu->no_yield)
                        TRAP("a native function yielded outside of a coroutine");
                    return SEVM_YIELDED;
                }
                break;
            }
            TRAP("symbol %u is not a function", (unsigned)index);
        }

        case SEVM_OP_CALL_PTR: {
            uint64_t ptr = r[ip[3]];
            uint32_t slot = SEVM_PTR_SLOT(ptr), offset = SEVM_PTR_OFFSET(ptr);
            const sevm_block* b = slot == SEVM_SLOT_STACK ? NULL : sevm_lookup(vm, slot);
            if (ip[1] > 16)
                TRAP("more than 16 direct arguments");
            if (!b || b->kind != SEVM_KIND_CODE || offset >= b->size || (offset & 7)) {
                if (sevm_call_failed(cpu, ptr) != SEVM_OK)
                    return cpu->status;
                goto caught;
            }
            f->pc = pc + 8;
            if (sevm_push_frame(cpu, b->module, offset, r, ip[1], ip[2], 0) != SEVM_OK)
                return cpu->status;
            ENTER_FRAME();
            break;
        }

        case SEVM_OP_RET: {
            uint64_t value = r[ip[1]];
            uint8_t ret_reg = f->ret_reg;
            if (f->barrier) {
                cpu->frame = f->prev;
                cpu->nested_result = value;
                return SEVM_OK;
            }
            if (f->prev == cpu->host)
                return sevm_finish(cpu, value);
            cpu->frame = f->prev;
            ENTER_FRAME();
            r[ret_reg] = value;
            break;
        }

        case SEVM_OP_SYSCALL:
        case SEVM_OP_SYSCALLR: {
            int in_registers = ip[0] == SEVM_OP_SYSCALLR;
            uint64_t ns = in_registers ? r[ip[3]] : sevm_rd16(ip + 4);
            uint64_t fn = in_registers ? r[ip[4]] : sevm_rd16(ip + 6);
            const sevm_syscall* sc;
            uint64_t ret = 0;
            SEVM_Status st;
            if (ip[1] > 16)
                TRAP("more than 16 direct arguments");
            sc = find_syscall(vm, ns, fn);
            if (!sc)
                TRAP("unknown syscall 0x%04llX:0x%04llX", (unsigned long long)ns,
                     (unsigned long long)fn);
            cpu->error[0] = 0;
            st = sc->handler(cpu, (uint16_t)ns, (uint16_t)fn, r, ip[1], &ret, sc->user);
            if (cpu->state != SEVM_CPU_ACTIVE) {
                if (cpu->state == SEVM_CPU_IDLE)
                    return SEVM_HALTED;
                if (sevm_host_failed(cpu) != SEVM_OK)
                    return cpu->status;
                goto caught;
            }
            if (st == SEVM_HALTED)
                return sevm_finish(cpu, ret);
            if (st != SEVM_OK && st != SEVM_YIELDED) {
                char reason[SEVM_ERROR_SIZE];
                memcpy(reason, cpu->error, sizeof reason);
                return sevm_trap(cpu, st, "syscall 0x%04X:0x%04X failed: %.300s",
                                 (unsigned)ns, (unsigned)fn,
                                 reason[0] ? reason : SEVM_StatusName(st));
            }
            r[ip[2]] = ret;
            pc += 8;
            f->pc = pc;
            if (st == SEVM_YIELDED) {
                if (cpu->no_yield)
                    TRAP("a syscall yielded outside of a coroutine");
                return SEVM_YIELDED;
            }
            if (sevm_load_u32(&vm->stop) || SEVM_STOPPING(vm)) {
                if (limit)
                    remaining += fuel;
                fuel = 0;
            }
            break;
        }

        case SEVM_OP_SYSCALLT:
            r[ip[1]] = find_syscall(vm, sevm_rd16(ip + 4), sevm_rd16(ip + 6)) != NULL;
            pc += 8;
            break;

        case SEVM_OP_SYSCALLRT:
            r[ip[1]] = find_syscall(vm, r[ip[2]], r[ip[3]]) != NULL;
            pc += 8;
            break;

        case SEVM_OP_EXC:
            if (sevm_exception(cpu, ip) != SEVM_OK)
                return cpu->status;
        caught: /* exceptions.c chose the frame and its pc */
            ENTER_FRAME();
            break;

        default:
            TRAP("unknown opcode 0x%02X", ip[0]);
        }
    }
}

/* Runs the loop with the CPU marked as running, so that memory it can see is
 * not released under it. */
SEVM_Status sevm_run(SEVMCpu* cpu, uint64_t limit, int no_yield)
{
    int outer = cpu->run_depth == 0, saved = cpu->no_yield;
    SEVM_Status s;
    if (outer)
        sevm_set_running(cpu, 1);
    cpu->run_depth++;
    cpu->no_yield = no_yield;
    s = sevm_interpret(cpu, limit);
    cpu->no_yield = saved;
    cpu->run_depth--;
    if (outer)
        sevm_set_running(cpu, 0);
    return s;
}

/* ---- Public API ----------------------------------------------------------------------- */

SEVM_Status SEVM_Trap(SEVMCpu* cpu, SEVM_Status status, const char* message)
{
    if (!cpu || !cpu->run_depth || status <= SEVM_HALTED || status == SEVM_YIELDED)
        return SEVM_ERR_INVALID_ARGUMENT;
    return sevm_trap(cpu, status, "%s", message ? message : SEVM_StatusName(status));
}

SEVM_Status SEVM_BeginCall(SEVMCpu* cpu, uint64_t func_ptr)
{
    const sevm_block* b;
    SEVMModule* module = NULL;
    SEVM_Status s;
    uint32_t offset = SEVM_PTR_OFFSET(func_ptr);
    if (!cpu)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (cpu->run_depth || cpu->state == SEVM_CPU_ACTIVE)
        return sevm_cpu_error(cpu, SEVM_ERR_INVALID_ARGUMENT, "the CPU is already in a call");
#ifndef SEVM_NO_SCHEDULER
    sevm_stop_waiting(cpu);
#endif
    sevm_unwind(cpu);
    cpu->error[0] = 0;
    cpu->thrown.uncaught = 0;
    sevm_lock(cpu->vm); /* the CPU is not running: a heap slot could vanish meanwhile */
    b = SEVM_PTR_SLOT(func_ptr) == SEVM_SLOT_STACK ? NULL
                                                   : sevm_lookup(cpu->vm, SEVM_PTR_SLOT(func_ptr));
    if (b && b->kind == SEVM_KIND_CODE && offset < b->size && !(offset & 7))
        module = b->module;
    sevm_unlock(cpu->vm);
    if (!module)
        return sevm_cpu_error(cpu, SEVM_ERR_INVALID_ARGUMENT, "0x%08X:0x%08X is not a function",
                              (unsigned)SEVM_PTR_SLOT(func_ptr), (unsigned)offset);
    cpu->state = SEVM_CPU_ACTIVE;
    s = sevm_push_frame(cpu, module, offset, cpu->host->r, 16, 0, 0);
#ifndef SEVM_NO_GC
    if (s == SEVM_OK) { /* from now on, a collection on another thread looks into the frame */
        sevm_lock(cpu->vm);
        cpu->in_call = 1;
        sevm_unlock(cpu->vm);
    }
#endif
    return s;
}

SEVM_Status SEVM_CallPtr(SEVMCpu* cpu, uint64_t func_ptr)
{
    SEVM_Status s = SEVM_BeginCall(cpu, func_ptr);
    if (s != SEVM_OK)
        return s;
#ifndef SEVM_NO_SCHEDULER
    if (cpu->vm->threads.enabled)
        s = sevm_run_with_threads(cpu);
    else
#endif
        s = sevm_run(cpu, 0, 1);
    return s == SEVM_HALTED ? SEVM_OK : s;
}

static SEVM_Status find_function(SEVMCpu* cpu, const char* name, uint64_t* ptr)
{
    if (!cpu || !name)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (SEVM_FindSymbol(cpu->vm, name, ptr) != SEVM_OK)
        return sevm_cpu_error(cpu, SEVM_ERR_UNRESOLVED_SYMBOL, "function '%.200s' not found", name);
    return SEVM_OK;
}

SEVM_Status SEVM_Call(SEVMCpu* cpu, const char* func_name)
{
    uint64_t ptr;
    SEVM_Status s = find_function(cpu, func_name, &ptr);
    return s == SEVM_OK ? SEVM_CallPtr(cpu, ptr) : s;
}

SEVM_Status SEVM_CallCoroutine(SEVMCpu* cpu, const char* func_name)
{
    uint64_t ptr;
    SEVM_Status s = find_function(cpu, func_name, &ptr);
    if (s == SEVM_OK)
        s = SEVM_BeginCall(cpu, ptr);
    if (s != SEVM_OK)
        return s;
    s = sevm_run(cpu, 0, 0);
    return s == SEVM_HALTED ? SEVM_OK : s;
}

SEVM_Status SEVM_Run(SEVMCpu* cpu, uint64_t max_instructions)
{
    if (!cpu)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (cpu->state == SEVM_CPU_TRAPPED)
        return cpu->status;
    if (cpu->state == SEVM_CPU_IDLE)
        return SEVM_HALTED;
    if (cpu->run_depth)
        return sevm_cpu_error(cpu, SEVM_ERR_INVALID_ARGUMENT, "the CPU is already running");
#ifndef SEVM_NO_SCHEDULER
    if (cpu->wait.kind && !sevm_ready(cpu))
        return SEVM_YIELDED;
#endif
    return sevm_run(cpu, max_instructions, 0);
}

SEVM_Status SEVM_Step(SEVMCpu* cpu)
{
    return SEVM_Run(cpu, 1);
}

SEVM_Status SEVM_CallNested(SEVMCpu* cpu, uint64_t func_ptr, const uint64_t* args,
                            uint8_t arg_count, uint64_t* ret)
{
    const sevm_block* b;
    uint32_t offset = SEVM_PTR_OFFSET(func_ptr);
    SEVM_Status s;
    if (!cpu || arg_count > 16 || (arg_count && !args))
        return SEVM_ERR_INVALID_ARGUMENT;
    if (cpu->state != SEVM_CPU_ACTIVE || !cpu->run_depth)
        return sevm_cpu_error(cpu, SEVM_ERR_INVALID_ARGUMENT,
                              "nested calls are only possible from a host function");
    if (cpu->run_depth >= MAX_NESTED_LOOPS)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "stack overflow: too many nested host calls");
    b = SEVM_PTR_SLOT(func_ptr) == SEVM_SLOT_STACK ? NULL
                                                   : sevm_lookup(cpu->vm, SEVM_PTR_SLOT(func_ptr));
    if (!b || b->kind != SEVM_KIND_CODE || offset >= b->size || (offset & 7))
        return sevm_trap(cpu, SEVM_ERR_TRAP, "0x%08X:0x%08X is not a function",
                         (unsigned)SEVM_PTR_SLOT(func_ptr), (unsigned)offset);
    s = sevm_push_frame(cpu, b->module, offset, args, arg_count, 0, 1);
    if (s != SEVM_OK)
        return s;
    s = sevm_run(cpu, 0, 1);
    if (s == SEVM_OK && ret)
        *ret = cpu->nested_result;
    return s;
}
