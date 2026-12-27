/* EXC: handlers in call frames, throwing, and the traps of the VM that a handler receives. */
#include "sevm_build.h"
#include "sevm_test.h"

/* The host of all tests. */
static SEVM* vm;
static SEVMCpu* cpu;
static Mod m;
static int panics;
static uint64_t nested_function;
static SEVM_Status nested_status;

static char panic_type[64]; /* what a panic handler gets */
static void on_panic(SEVMCpu* c, SEVM_Status status, const char* message, void* user)
{
    const char* type = SEVM_GetUncaughtType(c);
    (void)status; (void)message; (void)user;
    sprintf(panic_type, "%.60s", type ? type : "");
    panics++;
}

enum { CALL_BACK = 1, FAIL, YIELD, STOP, THROW, THROW_WRONG };
static SEVM_Status throw_status;
static SEVM_Status host(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                        uint64_t* ret, void* user)
{
    (void)ns; (void)argc; (void)user;
    switch (fn ? fn : THROW) { /* 0: called as a native function */
    case CALL_BACK:
        nested_status = SEVM_CallNested(c, nested_function, args, 1, ret);
        return nested_status;
    case FAIL: return SEVM_Trap(c, SEVM_ERR_TRAP, "the host failed");
    case YIELD: *ret = args[0]; return SEVM_YIELDED;
    case THROW:
        throw_status = SEVM_Throw(c, "Game.BadItem", args[0] == 1 ? "no item 1" : args[0] == 2 ? "" : NULL);
        CHECK_EQ(SEVM_Throw(c, "Second", "is ignored"), SEVM_ERR_INVALID_ARGUMENT);
        CHECK_EQ(SEVM_CallNested(c, nested_function, args, 1, ret), SEVM_ERR_INVALID_ARGUMENT);
        if (args[0] == 4)
            return SEVM_Trap(c, SEVM_ERR_OUT_OF_BOUNDS, "a trap wins");
        return args[0] == 3 ? SEVM_OK : throw_status; /* it is not needed */
    case THROW_WRONG: return SEVM_Throw(c, args[0] ? "" : NULL, "text");
    default: SEVM_RequestStop(vm, 55); return SEVM_OK;
    }
}

/* ---- Code. Handlers and jumps to places further down are set with here(). ---- */

static uint32_t at(void) { return (uint32_t)m.code.n; }
static uint32_t handler(int reg)
{
    op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, reg, 0, 0);
    return at() - 8;
}
static uint32_t jump_if_zero(int reg)
{
    op_u32(&m, SEVM_OP_JMP_IF, reg, 1, 0, 0);
    return at() - 8;
}
static void here(uint32_t instruction)
{
    uint32_t offset = at() - instruction;
    int i;
    for (i = 0; i < 4; i++)
        m.code.p[instruction + 4 + (uint32_t)i] = (uint8_t)(offset >> (8 * i));
}
static void no_handler(void) { op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 0, 0, 0); }
static void throw_reg(int reg) { op_u32(&m, SEVM_OP_EXC, SEVM_EXC_THROW, reg, 0, 0); }
static void add(int l, int r, int dst) { op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, l, r, dst); }
static void add_value(int reg, uint64_t v)
{
    op_set(&m, 200, v);
    add(reg, 200, reg);
}
static void call(uint32_t function, int argc, int ret) { op_u32(&m, SEVM_OP_CALL_SYM, argc, ret, 0, function); }

/* ---- Running ---- */

static void load(void)
{
    m.name = "t";
    panics = 0;
    if (SEVM_CreateVM(&vm) != SEVM_OK)
        abort();
    SEVM_SetPanicHandler(vm, on_panic, NULL);
    SEVM_SetSyscall(vm, 0x100, CALL_BACK, host, NULL);
    SEVM_SetSyscall(vm, 0x100, FAIL, host, NULL);
    SEVM_SetSyscall(vm, 0x100, YIELD, host, NULL);
    SEVM_SetSyscall(vm, 0x100, STOP, host, NULL);
    SEVM_SetSyscall(vm, 0x100, THROW, host, NULL);
    SEVM_SetSyscall(vm, 0x100, THROW_WRONG, host, NULL);
    SEVM_RegisterNative(vm, "game", "give", host, NULL);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    mod_free(&m);
    memset(&m, 0, sizeof m);
    if (SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        abort();
}
static void unload(void) { SEVM_DestroyVM(vm); }

static SEVM_Status run(const char* function, uint64_t arg)
{
    SEVM_SetRegValue_uint64(cpu, 0, arg);
    return SEVM_Call(cpu, function);
}
#define RETURNS(function, arg, value)                      \
    do {                                                   \
        CHECK_EQ(run(function, arg), SEVM_OK);             \
        CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), (value)); \
    } while (0)
#define FAILS(function, arg, status, text)                             \
    do {                                                               \
        int before = panics;                                           \
        CHECK_EQ(run(function, arg), (status));                        \
        CHECK(strstr(SEVM_GetLastErrorCPU(cpu), (text)) != NULL);      \
        CHECK_EQ(panics, before + 1);                                  \
    } while (0)

/* ---- Tests ---- */

static void same_frame(void)
{
    uint32_t h, target;
    mod_func(&m, "catch"); /* the other registers keep their values */
    op_set(&m, 17, 1000);
    h = handler(20);
    add_value(17, 1);
    throw_reg(0);
    add_value(17, 10000); /* skipped */
    here(h);
    throw_reg(0); /* the handler is used up: this does nothing */
    add(17, 20, 0);
    op_ret(&m, 0);

    mod_func(&m, "none");
    h = handler(20);
    no_handler();
    throw_reg(0);
    op_ret(&m, 0);
    here(h);
    add_value(0, 100);
    op_ret(&m, 0);

    mod_func(&m, "same_register"); /* the exception comes from the register that receives it */
    h = handler(0);
    throw_reg(0);
    here(h);
    op_ret(&m, 0);

    mod_func(&m, "back"); /* a handler in front of the throw, and again and again */
    target = at();
    h = jump_if_zero(0);
    add_value(0, (uint64_t)-1);
    op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 0, 0, target - at());
    throw_reg(0);
    here(h);
    op_ret(&m, 0);
    load();
    RETURNS("catch", 7, 1008);
    RETURNS("none", 5, 5);
    RETURNS("same_register", 6, 6);
    RETURNS("back", 5000, 0);
    CHECK_EQ(panics, 0);
    unload();
}

static void frames(void)
{
    uint32_t h, end, inner, middle, deep, clean;
    inner = mod_func(&m, "inner");
    throw_reg(0);
    add_value(0, 1000); /* only if nobody catches it */
    op_ret(&m, 0);

    middle = mod_func(&m, "middle"); /* handles even numbers and passes others on */
    h = handler(30);
    call(inner, 1, 0);
    no_handler();
    op_ret(&m, 0);
    here(h);
    op_set(&m, 31, 1);
    op(&m, SEVM_OP_MATH2, SEVM_M2_AND, SEVM_T_INT64, 30, 31, 31);
    end = jump_if_zero(31);
    throw_reg(30);
    here(end);
    add_value(30, 20);
    op_ret(&m, 30);

    mod_func(&m, "outer");
    op_set(&m, 40, 5);
    h = handler(41);
    call(middle, 1, 0);
    no_handler();
    add(0, 40, 0);
    op_ret(&m, 0);
    here(h);
    add_value(41, 300);
    add(41, 40, 0);
    op_ret(&m, 0);

    deep = mod_func(&m, "deep"); /* throws below n more calls */
    end = jump_if_zero(0);
    add_value(0, (uint64_t)-1);
    call(deep, 1, 0);
    op_ret(&m, 0);
    here(end);
    op_set(&m, 0, 77);
    throw_reg(0);
    op_ret(&m, 0);
    mod_func(&m, "far");
    h = handler(5);
    call(deep, 1, 0);
    op_ret(&m, 0);
    here(h);
    add_value(5, 1);
    op_ret(&m, 5);

    clean = mod_func(&m, "leaves_handler");
    h = handler(1);
    op_ret(&m, 0);
    here(h);
    op_set(&m, 0, 666);
    op_ret(&m, 0);
    mod_func(&m, "reused_frame"); /* `inner` gets the frame that had a handler */
    call(clean, 1, 0);
    call(inner, 1, 0);
    op_ret(&m, 0);
    load();
    RETURNS("inner", 1, 1001);
    RETURNS("middle", 4, 24);
    RETURNS("middle", 3, 23); /* nobody wants 3, so it goes on after the throw */
    RETURNS("outer", 4, 29);
    RETURNS("outer", 3, 308);
    RETURNS("deep", 10, 77);
    RETURNS("far", 0, 78);
    RETURNS("far", 4000, 78);
    RETURNS("reused_frame", 1, 1001);
    FAILS("far", 5000, SEVM_ERR_TRAP, "stack overflow"); /* no exception */
    RETURNS("far", 1, 78);
    unload();
}

/* fail(x) fails in its own way; try_fail returns what its handler receives. */
static const char* const failures[] = { "load", "store", "copy_from", "copy_to", "call", "divide", "modulo" };
static void traps(void)
{
    uint32_t i, h, f;
    char name[32];
    for (i = 0; i < 7; i++) {
        f = mod_func(&m, failures[i]); /* r0: the pointer or divisor */
        op_set(&m, 1, 8);
        op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
        switch (i) {
        case 0: op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT32, 0, 3, 4); break;
        case 1: op_mem(&m, SEVM_OP_STORE, SEVM_T_INT32, 0, 3, -4); break;
        case 2: op(&m, SEVM_OP_MEMCPY, 0, 2, 1, 0, 0); break;
        case 3: op(&m, SEVM_OP_MEMCPY, 2, 0, 1, 0, 0); break;
        case 4: op(&m, SEVM_OP_CALL_PTR, 1, 3, 0, 0, 0); break;
        default: op(&m, SEVM_OP_MATH2, i == 5 ? SEVM_M2_DIV : SEVM_M2_MOD, SEVM_T_INT32, 1, 0, 3);
        }
        op_ret(&m, 3);
        sprintf(name, "try_%s", failures[i]);
        mod_func(&m, name);
        h = handler(9);
        call(f, 1, 0);
        op_ret(&m, 0);
        here(h);
        op_ret(&m, 9);
    }
    load();
    for (i = 0; i < 7; i++) {
        sprintf(name, "try_%s", failures[i]);
        RETURNS(name, 0, i < 5 ? SEVM_EXC_NULL_POINTER : SEVM_EXC_DIVIDE_BY_ZERO);
    }
    CHECK_EQ(panics, 0);
    FAILS("load", 0, SEVM_ERR_OUT_OF_BOUNDS, "null pointer");
    FAILS("store", 0, SEVM_ERR_OUT_OF_BOUNDS, "null pointer");
    FAILS("copy_from", 0, SEVM_ERR_OUT_OF_BOUNDS, "memcpy read");
    FAILS("copy_to", 0, SEVM_ERR_OUT_OF_BOUNDS, "memcpy write");
    FAILS("call", 0, SEVM_ERR_TRAP, "is not a function");
    FAILS("divide", 0, SEVM_ERR_TRAP, "integer division by zero");
    /* A pointer to memory that does not exist is no null pointer, and stays a trap. */
    for (i = 0; i < 5; i++) {
        sprintf(name, "try_%s", failures[i]);
        FAILS(name, SEVM_MAKE_PTR(12345, 0), i == 4 ? SEVM_ERR_TRAP : SEVM_ERR_OUT_OF_BOUNDS, "0x00003039:");
    }
    RETURNS("try_divide", 2, 4);
    unload();
}

static void host_functions(void)
{
    uint32_t h, inner;
    inner = mod_func(&m, "inner"); /* throws, or uses null for 0 */
    h = jump_if_zero(0);
    throw_reg(0);
    add_value(0, 1000);
    op_ret(&m, 0);
    here(h);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT32, 0, 3, 0);
    op_ret(&m, 3);
    mod_func(&m, "call_back"); /* its handler is on the other side of a host function */
    h = handler(9);
    op_sys(&m, 1, 0, 0x100, CALL_BACK);
    op_ret(&m, 0);
    here(h);
    op_set(&m, 0, 666);
    op_ret(&m, 0);
    mod_func(&m, "catches"); /* the first function of a nested call, with a handler */
    h = handler(9);
    call(inner, 1, 0);
    op_ret(&m, 0);
    here(h);
    add_value(9, 50);
    op_ret(&m, 9);
    mod_func(&m, "after"); /* the handler outside still works after the call */
    h = handler(9);
    op_sys(&m, 1, 0, 0x100, CALL_BACK);
    throw_reg(0);
    here(h);
    add_value(9, 7);
    op_ret(&m, 9);
    mod_func(&m, "fail");
    h = handler(9);
    op_sys(&m, 0, 0, 0x100, FAIL);
    here(h);
    op_ret(&m, 0);
    load();
    if (SEVM_FindSymbol(vm, "inner", &nested_function) != SEVM_OK)
        abort();
    RETURNS("call_back", 5, 1005);
    CHECK_EQ(nested_status, SEVM_OK);
    FAILS("call_back", 0, SEVM_ERR_OUT_OF_BOUNDS, "null pointer");
    CHECK_EQ(nested_status, SEVM_ERR_OUT_OF_BOUNDS);
    FAILS("fail", 0, SEVM_ERR_TRAP, "the host failed");
    if (SEVM_FindSymbol(vm, "catches", &nested_function) != SEVM_OK)
        abort();
    RETURNS("call_back", 5, 55);
    RETURNS("call_back", 0, 51);
    RETURNS("after", 5, 62);
    unload();
}

/* What a guest reads with thrown(part, buf, len) and tells with uncaught(...). */
static uint64_t told(const char* function, uint64_t a, uint64_t b, uint64_t c, uint64_t d)
{
    SEVM_SetRegValue_uint64(cpu, 1, b);
    SEVM_SetRegValue_uint64(cpu, 2, c);
    SEVM_SetRegValue_uint64(cpu, 3, d);
    CHECK_EQ(run(function, a), SEVM_OK);
    return SEVM_GetRegValue_uint64(cpu, 0);
}

static void host_throws(void)
{
    uint32_t h, give, native, library;
    uint64_t text, i;
    char* big;
    library = mod_symbol(&m, "game", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    native = mod_symbol(&m, "give", SEVM_SYM_NATIVE, SEVM_SYM_FLAG_IMPORT, library, 0, 0);
    give = mod_func(&m, "give_item");
    op_sys(&m, 1, 0, 0x100, THROW);
    op_ret(&m, 0);
    mod_func(&m, "catches");
    h = handler(9);
    call(give, 1, 0);
    op_ret(&m, 0);
    here(h);
    op_ret(&m, 9);
    mod_func(&m, "same_frame");
    h = handler(9);
    op_sys(&m, 1, 0, 0x100, THROW);
    op_ret(&m, 0);
    here(h);
    op_ret(&m, 9);
    mod_func(&m, "call_back"); /* its handler is on the other side of a host function */
    h = handler(9);
    op_sys(&m, 1, 0, 0x100, CALL_BACK);
    op_ret(&m, 0);
    here(h);
    op_ret(&m, 9);
    mod_func(&m, "wrong");
    op_sys(&m, 1, 0, 0x100, THROW_WRONG);
    op_ret(&m, 0);
    mod_func(&m, "native_throws");
    op_u32(&m, SEVM_OP_CALL_SYM, 1, 0, 0, native);
    op_ret(&m, 0);
    mod_func(&m, "native_catches");
    h = handler(9);
    op_u32(&m, SEVM_OP_CALL_SYM, 1, 0, 0, native);
    op_ret(&m, 0);
    here(h);
    op_ret(&m, 9);
    mod_func(&m, "thrown");
    op_sys(&m, 3, 0, SEVM_TRACE_NAMESPACE, SEVM_TRACE_THROWN);
    op_ret(&m, 0);
    mod_func(&m, "uncaught");
    op_sys(&m, 4, 0, SEVM_TRACE_NAMESPACE, SEVM_TRACE_UNCAUGHT);
    op_ret(&m, 0);
    load();
    SEVM_FindSymbol(vm, "give_item", &nested_function);
    CHECK(SEVM_GetUncaughtType(cpu) == NULL && SEVM_GetUncaughtMessage(cpu) == NULL);
    CHECK(SEVM_GetUncaughtType(NULL) == NULL && SEVM_GetUncaughtMessage(NULL) == NULL);
    CHECK_EQ(SEVM_Throw(NULL, "T", "x"), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_Throw(cpu, "T", "x"), SEVM_ERR_INVALID_ARGUMENT); /* outside of a host function */
    text = SEVM_AllocMem(cpu, 16);
    CHECK_EQ(told("thrown", 0, text, 16, 0), 0); /* nothing yet */

    RETURNS("catches", 1, SEVM_EXC_HOST);
    CHECK_EQ(panics, 0);
    CHECK(throw_status != SEVM_OK);
    CHECK(SEVM_GetUncaughtType(cpu) == NULL);
    CHECK_EQ(told("thrown", 0, text, 16, 0), 12);
    CHECK(!memcmp(SEVM_GetMemValuePtr(cpu, text), "Game.BadItem\0", 13));
    CHECK_EQ(told("thrown", 1, text, 4, 0), 9);
    CHECK(!memcmp(SEVM_GetMemValuePtr(cpu, text), "no i.Bad", 8));
    CHECK_EQ(told("thrown", 1, 0, 0, 0), 9);
    FAILS("thrown", 2, SEVM_ERR_TRAP, "no part 2");
    RETURNS("same_frame", 0, SEVM_EXC_HOST);
    CHECK_EQ(told("thrown", 1, text, 16, 0), 0);
    RETURNS("same_frame", 3, SEVM_EXC_HOST);
    FAILS("catches", 4, SEVM_ERR_OUT_OF_BOUNDS, "a trap wins");
    CHECK(SEVM_GetUncaughtType(cpu) == NULL);

    FAILS("give_item", 1, SEVM_ERR_TRAP, "Unhandled exception. Game.BadItem: no item 1");
    CHECK_STR(panic_type, "Game.BadItem");
    CHECK_STR(SEVM_GetUncaughtType(cpu), "Game.BadItem");
    CHECK_STR(SEVM_GetUncaughtMessage(cpu), "no item 1");
    FAILS("call_back", 2, SEVM_ERR_TRAP, "Unhandled exception. Game.BadItem");
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "Unhandled exception. Game.BadItem");
    CHECK_STR(SEVM_GetUncaughtMessage(cpu), "");
    FAILS("wrong", 0, SEVM_ERR_INVALID_ARGUMENT, "syscall 0x0100");
    FAILS("wrong", 1, SEVM_ERR_INVALID_ARGUMENT, "syscall 0x0100");
    CHECK(SEVM_GetUncaughtType(cpu) == NULL); /* of the call before */

    /* The guest tells about its own. */
    SEVM_WriteMemValuePtr(cpu, text, "TypeAndText", 11);
    told("uncaught", text, 4, text + 7, 4);
    CHECK_STR(SEVM_GetUncaughtType(cpu), "Type");
    CHECK_STR(SEVM_GetUncaughtMessage(cpu), "Text");
    told("uncaught", 0, 0, 0, 0);
    CHECK_STR(SEVM_GetUncaughtType(cpu), "");
    SEVM_SetRegValue_uint64(cpu, 1, 17);
    CHECK_EQ(run("uncaught", text), SEVM_ERR_OUT_OF_BOUNDS);
    SEVM_SetRegValue_uint64(cpu, 1, 1);
    SEVM_SetRegValue_uint64(cpu, 3, UINT64_MAX);
    CHECK_EQ(run("uncaught", text), SEVM_ERR_OUT_OF_BOUNDS);
    /* A long text ends before the character that does not fit. */
    big = (char*)malloc(70001);
    for (i = 0; big && i < 35000; i++)
        memcpy(big + 1 + i * 2, "\xC3\xA4", 2);
    if (big) {
        big[0] = 'x';
        text = SEVM_AllocMem(cpu, 70001);
        SEVM_WriteMemValuePtr(cpu, text, big, 70001);
        told("uncaught", text, 1, text, 70001);
        CHECK_EQ(strlen(SEVM_GetUncaughtMessage(cpu)), 65535);
        free(big);
    }
    RETURNS("native_catches", 1, SEVM_EXC_HOST);
    FAILS("native_throws", 1, SEVM_ERR_TRAP, "Unhandled exception. Game.BadItem: no item 1");
    unload();
}

/* Handlers stay while a CPU is stopped, and no guest can use them to run on. */
static void stopping(void)
{
    uint32_t h, target, inner;
    int i;
    inner = mod_func(&m, "inner");
    op_sys(&m, 1, 0, 0x100, YIELD);
    throw_reg(0);
    op_ret(&m, 0);
    mod_func(&m, "main");
    h = handler(9);
    call(inner, 1, 0);
    op_ret(&m, 0);
    here(h);
    add_value(9, 1);
    op_ret(&m, 9);
    mod_func(&m, "endless");
    target = at();
    op(&m, SEVM_OP_NOP, 0, 0, 0, 0, 0);
    op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 9, 0, target - at());
    throw_reg(0);
    mod_func(&m, "endless_loop");
    target = at();
    add_value(0, 1);
    op_sys(&m, 0, 1, 0x100, STOP);
    op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 9, 0, target - at());
    throw_reg(0);
    mod_func(&m, "halts");
    h = handler(9);
    op(&m, SEVM_OP_HALT, 0, 0, 0, 0, 0);
    here(h);
    op_set(&m, 0, 666);
    op_ret(&m, 0);
    load();
    SEVM_SetRegValue_uint64(cpu, 0, 5);
    CHECK_EQ(SEVM_CallCoroutine(cpu, "main"), SEVM_YIELDED);
    CHECK_EQ(SEVM_Run(cpu, 0), SEVM_HALTED);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 6);

    SEVM_SetRegValue_uint64(cpu, 0, 5); /* one instruction at a time */
    SEVM_FindSymbol(vm, "main", &nested_function);
    CHECK_EQ(SEVM_BeginCall(cpu, nested_function), SEVM_OK);
    for (i = 0; i < 8; i++) /* handler, call, syscall, throw, set, add, ret */
        if (SEVM_Step(cpu) == SEVM_HALTED)
            break;
    CHECK_EQ(i, 6);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 6);

    SEVM_FindSymbol(vm, "endless", &nested_function);
    CHECK_EQ(SEVM_BeginCall(cpu, nested_function), SEVM_OK);
    CHECK_EQ(SEVM_Run(cpu, 100001), SEVM_OK);
    CHECK_EQ(SEVM_Run(cpu, 100001), SEVM_OK);
    SEVM_FindSymbol(vm, "halts", &nested_function);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_PrepareCall(vm, &cpu);
    RETURNS("halts", 3, 3);
    CHECK_EQ(run("endless_loop", 0), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(cpu), 55);
    unload();
}

static void wrong_instructions(void)
{
    static const struct { uint32_t offset; const char* text; } targets[] = {
        { 24, "outside of the code" }, { 0u - 8u, "outside of the code" }, { 12, "misaligned" },
        { 0x7FFFFFF8u, "outside of the code" }, { 0x80000000u, "outside of the code" }, { 16, NULL }
    };
    size_t i;
    int o;
    for (i = 0; i < sizeof targets / sizeof targets[0]; i++) {
        mod_func(&m, "main"); /* 24 bytes of code */
        op_u32(&m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 1, 0, targets[i].offset);
        throw_reg(0);
        op_ret(&m, 1);
        load();
        if (targets[i].text)
            FAILS("main", 0, SEVM_ERR_TRAP, targets[i].text);
        else
            RETURNS("main", 9, 9);
        unload();
    }
    for (o = 0; o < 256; o += o == 3 ? 252 : 3) {
        mod_func(&m, "main");
        op(&m, SEVM_OP_EXC, o, 0, 0, 0, 0);
        op_ret(&m, 0);
        load();
        FAILS("main", 0, SEVM_ERR_TRAP, "unknown exception operation");
        unload();
    }
}

/* A handler in one module, and the throw in another one. */
static void modules(void)
{
    uint32_t h, f;
    Mod other;
    mod_func(&m, "thrower");
    op(&m, SEVM_OP_NOP, 0, 0, 0, 0, 0);
    throw_reg(0);
    op_ret(&m, 0);
    other = m;
    other.name = "other";
    memset(&m, 0, sizeof m);
    mod_func(&m, "main"); /* r1: the function of the other module */
    h = handler(9);
    op(&m, SEVM_OP_CALL_PTR, 1, 0, 1, 0, 0);
    op_ret(&m, 0);
    for (f = 0; f < 50; f++)
        op(&m, SEVM_OP_HALT, 0, 0, 0, 0, 0);
    here(h); /* an offset that the other module does not have */
    add_value(9, 1);
    op_ret(&m, 9);
    load();
    CHECK_EQ(mod_load(vm, &other, NULL), SEVM_OK);
    mod_free(&other);
    SEVM_FindSymbol(vm, "other!thrower", &nested_function);
    SEVM_SetRegValue_uint64(cpu, 1, nested_function);
    RETURNS("main", 3, 4);
    unload();
}

int main(void)
{
    RUN(same_frame);
    RUN(frames);
    RUN(traps);
    RUN(host_functions);
    RUN(host_throws);
    RUN(stopping);
    RUN(wrong_instructions);
    RUN(modules);
    return TEST_RESULT();
}
