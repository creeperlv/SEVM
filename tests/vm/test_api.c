#include "sevm_build.h"
#include "sevm_test.h"

static void version(void)
{
    CHECK_STR(SEVM_GetVersion(), "0.1.0");
    CHECK_EQ(SEVM_GetAbiVersion(), SEVM_ABI_VERSION);
    CHECK_STR(SEVM_StatusName(SEVM_ERR_TRAP), "SEVM_ERR_TRAP");
    CHECK_STR(SEVM_StatusName(99), "unknown status");
}

static void config_checks(void)
{
    SEVM* vm;
    SEVM_Config c;
    memset(&c, 0, sizeof c);
    CHECK_EQ(SEVM_CreateVMEx(&c, &vm), SEVM_ERR_INVALID_ARGUMENT); /* no struct_size */
    CHECK(vm == NULL);
    CHECK_EQ(SEVM_CreateVM(NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(vm, 0, 1, NULL, NULL), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(vm);
    SEVM_DestroyVM(NULL);
}

/* stack_size is the size of slot 1 for each CPU without its own size. */
static void default_stack_size(void)
{
    static const uint32_t sizes[][2] = { { 0, 65536 }, { 4096, 4096 } };
    const uint64_t stack = SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0);
    int i;
    for (i = 0; i < 2; i++) {
        SEVM* vm;
        SEVMCpu *a, *b, *other;
        SEVM_Config c;
        memset(&c, 0, sizeof c);
        c.struct_size = sizeof c;
        c.stack_size = sizes[i][0];
        CHECK_EQ(SEVM_CreateVMEx(&c, &vm), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCall(vm, &a), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCall(vm, &b), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCallEx(vm, 100, &other), SEVM_OK);
        CHECK_EQ(SEVM_GetMemSize(a, stack), sizes[i][1]);
        CHECK_EQ(SEVM_GetMemSize(b, stack), sizes[i][1]);
        CHECK_EQ(SEVM_GetMemSize(other, stack), 100);
        CHECK_EQ(SEVM_SetMemValue_uint32(a, stack + sizes[i][1] - 4, 7), SEVM_OK);
        CHECK_EQ(SEVM_SetMemValue_uint32(a, stack + sizes[i][1] - 3, 7), SEVM_ERR_OUT_OF_BOUNDS);
        CHECK_EQ(SEVM_GetMemValue_uint32(b, stack + sizes[i][1] - 4), 0); /* not shared */
        SEVM_DestroyVM(vm);
    }
}

/* fib(n), recursive, plus add(a, b) */
static void build_fib(Mod* m)
{
    uint32_t fib;
    m->name = "fib";
    fib = mod_func(m, "fib");
    op_set(m, 16, 2);
    op(m, SEVM_OP_CMP, SEVM_CMP_LT, SEVM_T_INT32, 0, 16, 17);
    op_u32(m, SEVM_OP_JMP_IF, 17, 1, 0, 16);
    op_ret(m, 0);
    op(m, SEVM_OP_MOV, 0, 18, 0, 0, 0);
    op_set(m, 19, 1);
    op(m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT32, 18, 19, 0);
    op_u32(m, SEVM_OP_CALL_SYM, 1, 20, 0, fib);
    op(m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT32, 18, 16, 0);
    op_u32(m, SEVM_OP_CALL_SYM, 1, 21, 0, fib);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT32, 20, 21, 0);
    op_ret(m, 0);
    mod_func(m, "add");
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_DOUBLE, 0, 1, 2);
    op_ret(m, 2);
    mod_func(m, "stack_text");
    op_set(m, 1, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 16));
    op_set(m, 2, 0x6F6C6C6568u); /* "hello" */
    op_mem(m, SEVM_OP_STORE, SEVM_T_UINT64, 1, 2, 0);
    op_ret(m, 1);
    mod_func(m, "crash");
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT32, 0, 1, 24);
    op_ret(m, 1);
    mod_func(m, "outer");
    op_u32(m, SEVM_OP_CALL_SYM, 1, 1, 0, 3);
    op_ret(m, 1);
    mod_func(m, "halts");
    op_set(m, 0, (uint64_t)(int64_t)-7);
    op(m, SEVM_OP_HALT, 0, 0, 0, 0, 0);
}

static int panics;
static void on_panic(SEVMCpu* cpu, SEVM_Status status, const char* message, void* user)
{
    (void)cpu;
    CHECK_EQ(status, SEVM_ERR_OUT_OF_BOUNDS);
    CHECK(strstr(message, "null pointer") != NULL);
    *(int*)user += 1;
}

static void calls(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    SEVMModule* module;
    Mod m = { 0 };
    char trace[256];
    uint64_t text, ptr;
    build_fib(&m);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    SEVM_SetPanicHandler(vm, on_panic, &panics);
    CHECK_EQ(mod_load(vm, &m, &module), SEVM_OK);
    CHECK_STR(SEVM_GetModuleName(module), "fib");
    CHECK_EQ(SEVM_GetEntryPoint(module, &ptr), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);

    SEVM_SetRegValue_int32(cpu, 0, 15);
    CHECK_EQ(SEVM_Call(cpu, "fib"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 610);

    SEVM_SetRegValue_double(cpu, 0, 1.5);
    SEVM_SetRegValue_double(cpu, 1, 2.25);
    CHECK_EQ(SEVM_Call(cpu, "fib!add"), SEVM_OK);
    CHECK(SEVM_GetRegValue_double(cpu, 0) == 3.75);

    /* The result may point to the stack, which outlives the call. */
    CHECK_EQ(SEVM_Call(cpu, "stack_text"), SEVM_OK);
    text = SEVM_GetRegValue_uint64(cpu, 0);
    CHECK_STR((const char*)SEVM_GetMemValuePtr(cpu, text), "hello");

    CHECK_EQ(SEVM_Call(cpu, "missing"), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "function 'missing' not found");

    /* A trap keeps the CPU and its frames; the next call works again. */
    SEVM_SetRegValue_uint64(cpu, 0, 0);
    CHECK_EQ(SEVM_Call(cpu, "outer"), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(panics, 1);
    SEVM_GetStackTrace(cpu, trace, sizeof trace);
    CHECK_STR(trace, "  at fib!crash+0x0\n  at fib!outer+0x0\n");
    CHECK_EQ(SEVM_GetStackTrace(cpu, trace, 5), 38);
    SEVM_SetRegValue_int32(cpu, 0, 10);
    CHECK_EQ(SEVM_Call(cpu, "fib"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 55);

    CHECK_EQ(SEVM_Call(cpu, "halts"), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(cpu), -7);

    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

/* Syscalls 0xF1: the frames of the guest and their names. */
static void guest_traces(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint64_t block, args[4], ret = 0;
    char text[32];
    int i;
    uint32_t inner;
    m.name = "fib";
    inner = mod_func(&m, "inner"); /* r0: buffer, r1: count */
    op_u32(&m, SEVM_OP_SYSCALL, 2, 0, 0, SEVM_TRACE_NAMESPACE | (uint32_t)SEVM_TRACE_FRAMES << 16);
    op_ret(&m, 0);
    mod_func(&m, "outer");
    op_u32(&m, SEVM_OP_CALL_SYM, 2, 0, 0, inner);
    op_ret(&m, 0);
    mod_func(&m, "name"); /* address, buffer, length */
    op_u32(&m, SEVM_OP_SYSCALL, 3, 0, 0, SEVM_TRACE_NAMESPACE | (uint32_t)SEVM_TRACE_SYMBOL << 16);
    op_ret(&m, 0);
    mod_func(&m, "wrong");
    op_u32(&m, SEVM_OP_SYSCALL, 1, 0, 0, SEVM_TRACE_NAMESPACE | (uint32_t)SEVM_TRACE_SYMBOL << 16);
    op_ret(&m, 0);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
    block = SEVM_AllocMem(cpu, 40);
    for (i = 1; i < 6; i++) {
        SEVM_SetMemValue_uint64(cpu, block + 8, 7);
        SEVM_SetRegValue_uint64(cpu, 0, block);
        SEVM_SetRegValue_int32(cpu, 1, i);
        CHECK_EQ(SEVM_Call(cpu, "outer"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 2);
        CHECK_EQ(SEVM_GetMemValue_uint64(cpu, block + 8) == 7, i == 1);
        CHECK_EQ(SEVM_GetMemValue_uint64(cpu, block + 16), 0);
    }
    for (i = 0; i < 2; i++) {
        args[0] = SEVM_GetMemValue_uint64(cpu, block + (uint64_t)i * 8);
        SEVM_SetRegValue_uint64(cpu, 0, args[0]);
        SEVM_SetRegValue_uint64(cpu, 1, block + 16);
        SEVM_SetRegValue_uint64(cpu, 2, 24);
        CHECK_EQ(SEVM_Call(cpu, "name"), SEVM_OK);
        ret = SEVM_GetRegValue_uint64(cpu, 0);
        CHECK(ret < 24);
        SEVM_GetMemValuePtrWrite(cpu, block + 16, 24, (uint8_t*)text);
        text[ret < 24 ? ret : 0] = 0;
        CHECK_STR(text, i ? "fib!outer+0x0" : "fib!inner+0x0");
    }
    /* Only the length, a part of the text, and no code */
    SEVM_SetRegValue_uint64(cpu, 0, args[0]);
    SEVM_SetRegValue_uint64(cpu, 2, 0);
    CHECK_EQ(SEVM_Call(cpu, "name"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_uint64(cpu, 0), ret);
    SEVM_SetRegValue_uint64(cpu, 0, args[0]);
    SEVM_SetRegValue_uint64(cpu, 1, block + 37);
    SEVM_SetRegValue_uint64(cpu, 2, 3);
    CHECK_EQ(SEVM_Call(cpu, "name"), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValue_uint8(cpu, block + 39), 'b');
    SEVM_SetRegValue_uint64(cpu, 0, args[0]);
    SEVM_SetRegValue_uint64(cpu, 1, block + 38);
    SEVM_SetRegValue_uint64(cpu, 2, 3);
    CHECK(SEVM_Call(cpu, "name") != SEVM_OK);
    for (i = 0; i < 3; i++) {
        SEVM_SetRegValue_uint64(cpu, 0, i == 0 ? block : i == 1 ? 0 : args[0] | 0xFFFFFFFFu);
        CHECK_EQ(SEVM_Call(cpu, "name"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_uint64(cpu, 0), 0);
    }
    CHECK_EQ(SEVM_Call(cpu, "wrong"), SEVM_ERR_TRAP);
    SEVM_SetRegValue_uint64(cpu, 0, block + 0xFFFFFFFCu);
    SEVM_SetRegValue_uint64(cpu, 1, 9);
    CHECK(SEVM_Call(cpu, "outer") != SEVM_OK);
    SEVM_SetRegValue_uint64(cpu, 0, block + 32); /* room for one */
    SEVM_SetRegValue_uint64(cpu, 1, 9);
    CHECK(SEVM_Call(cpu, "outer") != SEVM_OK);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

/* The global `$lines`: code offsets with a file and a line, and what happens if it is damaged. */
static uint32_t put_lines(Mod* m, const uint32_t* words, size_t count)
{
    Buf b = { 0 };
    size_t i;
    uint32_t at, size;
    for (i = 0; i < count; i++)
        buf_int(&b, words[i], 4);
    buf_put(&b, "a/B.cs\0C.cs", 12);
    size = (uint32_t)b.n;
    at = mod_data(m, b.p, b.n);
    buf_free(&b);
    return mod_symbol(m, "$lines", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_LOCAL | SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, at, size);
}

static void source_lines(void)
{
    /* version, files, rows, names of the files, rows of offset, file, line */
    static const uint32_t good[] = { 1, 2, 3, 56, 63, 0, 0, 7, 16, 1, 4000000000u, 24, 0, 0 };
    static const struct { int word; uint32_t value; } damage[] = {
        { 0, 2 }, { 1, 0xFFFFFFFFu }, { 1, 0 }, { 2, 0xFFFFFFFFu }, { 2, 0x15555556u }, { 2, 0 }, { 3, 68 }, { 3, 0xFFFFFFF0u },
        { 6, 2 }, { 6, 0xFFFFFFFFu }, { 5, 100 }
    };
    size_t i;
    for (i = 0; i <= sizeof damage / sizeof damage[0]; i++) {
        SEVM* vm;
        SEVMCpu* cpu;
        Mod m = { 0 };
        char trace[256];
        uint32_t words[14], crash, middle;
        memcpy(words, good, sizeof words);
        if (i)
            words[damage[i - 1].word] = damage[i - 1].value;
        m.name = "m";
        crash = mod_func(&m, "crash");
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT32, 0, 1, 0);
        op_ret(&m, 0);
        middle = mod_func(&m, "middle");
        op_u32(&m, SEVM_OP_CALL_SYM, 1, 0, 0, crash);
        op_ret(&m, 0); /* without a line */
        mod_func(&m, "outer");
        op_u32(&m, SEVM_OP_CALL_SYM, 1, 0, 0, middle);
        op_ret(&m, 0);
        put_lines(&m, words, 14);
        CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
        CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
        SEVM_SetRegValue_uint64(cpu, 0, 0);
        CHECK_EQ(SEVM_Call(cpu, "outer"), SEVM_ERR_OUT_OF_BOUNDS);
        SEVM_GetStackTrace(cpu, trace, sizeof trace);
        if (!i)
            CHECK_STR(trace, "  at m!crash+0x0 in a/B.cs:7\n  at m!middle+0x0 in C.cs:4000000000\n  at m!outer+0x0\n");
        else
            CHECK(!strncmp(trace, "  at m!crash+0x0\n", 17));
        SEVM_DestroyVM(vm);
        mod_free(&m);
    }
}

static void step_and_run(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint64_t ptr;
    int steps = 0;
    build_fib(&m);
    SEVM_CreateVM(&vm);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(vm, "add", &ptr), SEVM_OK);
    CHECK_EQ(SEVM_BeginCall(cpu, ptr), SEVM_OK);
    CHECK_EQ(SEVM_BeginCall(cpu, ptr), SEVM_ERR_INVALID_ARGUMENT);
    while (SEVM_Step(cpu) == SEVM_OK)
        steps++;
    CHECK_EQ(steps, 1); /* the second instruction finishes */
    CHECK_EQ(SEVM_Step(cpu), SEVM_HALTED);
    SEVM_FindSymbol(vm, "fib", &ptr);
    SEVM_SetRegValue_int32(cpu, 0, 20);
    CHECK_EQ(SEVM_BeginCall(cpu, ptr), SEVM_OK);
    steps = 0;
    while (SEVM_Run(cpu, 5000) == SEVM_OK)
        steps++;
    CHECK(steps > 10);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 6765);
    CHECK_EQ(SEVM_BeginCall(cpu, 5), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(vm); /* also destroys the CPU */
    mod_free(&m);
}

/* ---- Host functions, coroutines ---- */

static SEVM_Status host_yield(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                              uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu; (void)ns; (void)fn; (void)argc;
    *(uint64_t*)user = args[0];
    *ret = args[0] + 1;
    return SEVM_YIELDED;
}

static void coroutines(void)
{
    SEVM* vm;
    SEVMCpu *a, *b;
    Mod m = { 0 };
    uint64_t seen = 0;
    m.name = "co";
    mod_func(&m, "count"); /* yields r0, r0 + 1, r0 + 2, then returns */
    op_sys(&m, 1, 0, 0x100, 1);
    op_sys(&m, 1, 0, 0x100, 1);
    op_sys(&m, 1, 0, 0x100, 1);
    op_ret(&m, 0);
    SEVM_CreateVM(&vm);
    SEVM_SetSyscall(vm, 0x100, 1, host_yield, &seen);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &a);
    SEVM_PrepareCall(vm, &b);
    SEVM_SetRegValue_int64(a, 0, 10);
    SEVM_SetRegValue_int64(b, 0, 20);
    CHECK_EQ(SEVM_CallCoroutine(a, "count"), SEVM_YIELDED);
    CHECK_EQ(seen, 10);
    CHECK_EQ(SEVM_CallCoroutine(b, "count"), SEVM_YIELDED);
    CHECK_EQ(seen, 20);
    CHECK_EQ(SEVM_Run(a, 0), SEVM_YIELDED);
    CHECK_EQ(seen, 11);
    CHECK_EQ(SEVM_Run(b, 0), SEVM_YIELDED);
    CHECK_EQ(seen, 21);
    CHECK_EQ(SEVM_Run(a, 0), SEVM_YIELDED);
    CHECK_EQ(SEVM_Run(a, 0), SEVM_HALTED);
    CHECK_EQ(SEVM_GetRegValue_int64(a, 0), 13);
    SEVM_DestroyVM_CPU(b); /* a suspended CPU can be destroyed */
    /* SEVM_Call cannot be resumed, so yielding traps. */
    CHECK_EQ(SEVM_Call(a, "count"), SEVM_ERR_TRAP);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

static SEVM_Status host_apply(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                              uint8_t argc, uint64_t* ret, void* user)
{
    uint64_t value = args[1];
    (void)ns; (void)fn; (void)argc; (void)user;
    return SEVM_CallNested(cpu, args[0], &value, 1, ret);
}

static SEVM_Status host_stop(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                             uint8_t argc, uint64_t* ret, void* user)
{
    (void)ns; (void)fn; (void)argc; (void)user; (void)ret;
    SEVM_RequestStop(SEVM_GetVM(cpu), (int64_t)args[0]);
    return SEVM_OK;
}

static SEVM_Status host_fail(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                             uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu; (void)ns; (void)fn; (void)args; (void)argc; (void)ret; (void)user;
    return SEVM_ERR_OUT_OF_BOUNDS;
}

static SEVM_Status host_trap(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                             uint8_t argc, uint64_t* ret, void* user)
{
    (void)ns; (void)fn; (void)argc; (void)ret; (void)user;
    return SEVM_Trap(cpu, (SEVM_Status)args[0], args[1] ? "the reason" : NULL);
}

static void host_traps(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    m.name = "t";
    mod_func(&m, "main");
    op_sys(&m, 2, 0, 0x100, 1);
    op_ret(&m, 0);
    SEVM_CreateVM(&vm);
    SEVM_SetSyscall(vm, 0x100, 1, host_trap, NULL);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_Trap(cpu, SEVM_ERR_TRAP, "x"), SEVM_ERR_INVALID_ARGUMENT); /* nothing runs */
    CHECK_EQ(SEVM_Trap(NULL, SEVM_ERR_TRAP, "x"), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_SetRegValue_int64(cpu, 0, SEVM_ERR_OUT_OF_BOUNDS);
    SEVM_SetRegValue_int64(cpu, 1, 1);
    CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "the reason");
    SEVM_SetRegValue_int64(cpu, 0, SEVM_ERR_TRAP);
    SEVM_SetRegValue_int64(cpu, 1, 0);
    CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), SEVM_StatusName(SEVM_ERR_TRAP));
    SEVM_SetRegValue_int64(cpu, 0, SEVM_OK); /* not an error, so the call itself is wrong */
    CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

static void nested_calls(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint32_t recurse, halt;
    m.name = "nest";
    mod_func(&m, "twice");
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 0, 0, 1);
    op_ret(&m, 1);
    mod_func(&m, "main"); /* apply(twice, 21) */
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 0);
    op_set(&m, 1, 21);
    op_sys(&m, 2, 5, 0x100, 2);
    op_ret(&m, 5);
    recurse = mod_func(&m, "recurse"); /* apply(recurse, 0) without end */
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, recurse);
    op_sys(&m, 2, 5, 0x100, 2);
    op_ret(&m, 5);
    halt = mod_func(&m, "halt");
    op(&m, SEVM_OP_HALT, 0, 0, 0, 0, 0);
    mod_func(&m, "nested_halt");
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, halt);
    op_set(&m, 1, 9);
    op_sys(&m, 2, 5, 0x100, 2);
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0);
    mod_func(&m, "stop");
    op_set(&m, 0, 33);
    op_sys(&m, 1, 5, 0x100, 3);
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0);
    mod_func(&m, "fail");
    op_sys(&m, 0, 5, 0x100, 4);
    op_ret(&m, 5);
    mod_func(&m, "unknown");
    op_sys(&m, 0, 5, 0x100, 99);
    op_ret(&m, 5);

    SEVM_CreateVM(&vm);
    SEVM_SetSyscall(vm, 0x100, 2, host_apply, NULL);
    SEVM_SetSyscall(vm, 0x100, 3, host_stop, NULL);
    SEVM_SetSyscall(vm, 0x100, 4, host_fail, NULL);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 42);
    CHECK_EQ(SEVM_Call(cpu, "recurse"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(cpu), "stack overflow") != NULL);
    CHECK_EQ(SEVM_Call(cpu, "nested_halt"), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(cpu), 9);
    CHECK_EQ(SEVM_Call(cpu, "fail"), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_Call(cpu, "unknown"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "unknown syscall 0x0100:0x0063");
    CHECK_EQ(SEVM_CallNested(cpu, 0, NULL, 0, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_Call(cpu, "stop"), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(cpu), 33);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

/* Returns its own ids, which are also its arguments. */
static SEVM_Status host_ids(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                            uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu; (void)user;
    CHECK(argc == 2 && args[0] == ns && args[1] == fn);
    *ret = (uint64_t)ns << 16 | fn;
    return SEVM_OK;
}

/* The host functions are looked up and called with ids from the code and from registers. */
static void syscall_variants(void)
{
    /* namespace, function, exists */
    static const struct { uint64_t ns, fn; int exists; } cases[] = {
        { 0x100, 1, 1 }, { 0x100, 2, 0 }, { 0x101, 1, 0 }, { 0x100, 5, 0 }, { 0, 1, 0 }, { 0xFFFF, 0xFFFF, 1 },
        { 0x10100, 1, 0 }, { 0x100, 0x10001, 0 }, { 0x100000100u, 1, 0 }, { 0x100, (uint64_t)-1, 0 },
    };
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    char expected[64];
    size_t i;
    m.name = "t";
    mod_func(&m, "test"); /* the number of existing ones, plus 10 for each missing one that is found */
    op_syst(&m, 1, 0x100, 1);
    op_syst(&m, 2, 0x100, 2);
    op_syst(&m, 3, 0, 1);
    op_syst(&m, 4, 0xFFFF, 0xFFFF);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 1, 4, 1);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 2, 3, 2);
    op_set(&m, 5, 10);
    op(&m, SEVM_OP_MATH2, SEVM_M2_MUL, SEVM_T_INT64, 2, 5, 2);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 1, 2, 1);
    op_ret(&m, 1);
    mod_func(&m, "test_r");
    op(&m, SEVM_OP_SYSCALLRT, 0, 0, 1, 0, 0);
    op_ret(&m, 0);
    mod_func(&m, "call_r"); /* the ids are arguments of the function, and also of the syscall */
    op(&m, SEVM_OP_SYSCALLR, 2, 7, 0, 1, 0);
    op_ret(&m, 7);
    mod_func(&m, "too_many");
    op(&m, SEVM_OP_SYSCALLR, 17, 7, 0, 1, 0);
    op_ret(&m, 7);
    SEVM_CreateVM(&vm);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_Call(cpu, "test"), SEVM_OK); /* a VM without any syscall */
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 0);
    SEVM_SetSyscall(vm, 0x100, 1, host_ids, NULL);
    SEVM_SetSyscall(vm, 0xFFFF, 0xFFFF, host_ids, NULL);
    SEVM_SetSyscall(vm, 0x100, 5, host_ids, NULL);
    SEVM_SetSyscall(vm, 0x100, 5, NULL, NULL); /* removed */
    CHECK_EQ(SEVM_Call(cpu, "test"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 2);
    for (i = 0; i < sizeof cases / sizeof *cases; i++) {
        SEVM_SetRegValue_uint64(cpu, 0, cases[i].ns);
        SEVM_SetRegValue_uint64(cpu, 1, cases[i].fn);
        CHECK_EQ(SEVM_Call(cpu, "test_r"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_uint64(cpu, 0), (uint64_t)cases[i].exists);
        SEVM_SetRegValue_uint64(cpu, 0, cases[i].ns);
        SEVM_SetRegValue_uint64(cpu, 1, cases[i].fn);
        if (cases[i].exists) {
            CHECK_EQ(SEVM_Call(cpu, "call_r"), SEVM_OK);
            CHECK_EQ(SEVM_GetRegValue_uint64(cpu, 0), cases[i].ns << 16 | cases[i].fn);
        } else {
            CHECK_EQ(SEVM_Call(cpu, "call_r"), SEVM_ERR_TRAP);
            sprintf(expected, "unknown syscall 0x%04llX:0x%04llX", (unsigned long long)cases[i].ns,
                    (unsigned long long)cases[i].fn);
            CHECK_STR(SEVM_GetLastErrorCPU(cpu), expected);
        }
    }
    CHECK_EQ(SEVM_Call(cpu, "too_many"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "more than 16 direct arguments");
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

int main(void)
{
    RUN(version);
    RUN(config_checks);
    RUN(default_stack_size);
    RUN(calls);
    RUN(guest_traces);
    RUN(source_lines);
    RUN(step_and_run);
    RUN(coroutines);
    RUN(nested_calls);
    RUN(host_traps);
    RUN(syscall_variants);
    return TEST_RESULT();
}
