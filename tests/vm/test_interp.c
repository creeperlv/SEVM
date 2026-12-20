#include "sevm_build.h"
#include "sevm_test.h"

static char error[512];
static uint64_t result;

/* Loads the module, calls "main" and releases everything. */
static SEVM_Status exec(Mod* m, uint64_t arg)
{
    SEVM* vm;
    SEVMCpu* cpu;
    SEVM_Status s;
    m->name = "t";
    SEVM_CreateVM(&vm);
    s = mod_load(vm, m, NULL);
    strcpy(error, SEVM_GetLastError(vm));
    CHECK_EQ(s, SEVM_OK);
    if (s == SEVM_OK) {
        SEVM_PrepareCall(vm, &cpu);
        SEVM_SetRegValue_uint64(cpu, 0, arg);
        s = SEVM_Call(cpu, "main");
        strcpy(error, SEVM_GetLastErrorCPU(cpu));
        result = SEVM_GetRegValue_uint64(cpu, 0);
    }
    SEVM_DestroyVM(vm);
    mod_free(m);
    memset(m, 0, sizeof *m);
    return s;
}

static void loop(void)
{
    Mod m = { 0 }; /* sum of 1..n */
    mod_func(&m, "main");
    op_set(&m, 2, 1);
    op_u32(&m, SEVM_OP_JMP_IF, 0, 1, 0, 32);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 1, 0, 1);
    op(&m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT64, 0, 2, 0);
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, (uint32_t)-24);
    op_ret(&m, 1);
    CHECK_EQ(exec(&m, 100000), SEVM_OK);
    CHECK_EQ(result, 5000050000);
}

static void set_lengths(void)
{
    int n;
    for (n = 0; n <= 9; n++) {
        Mod m = { 0 };
        mod_func(&m, "main");
        op(&m, SEVM_OP_SET, 1, n, 0, 0, 0);
        buf_int(&m.code, 0x8877665544332211u, 8);
        op_ret(&m, 1);
        if (n == 9) {
            CHECK_EQ(exec(&m, 0), SEVM_ERR_TRAP);
        } else {
            uint64_t mask = n == 8 ? UINT64_MAX : ((uint64_t)1 << (8 * n)) - 1;
            CHECK_EQ(exec(&m, 0), SEVM_OK);
            CHECK_EQ(result, 0x8877665544332211u & mask);
        }
    }
}

static void trap_of(Mod* m, const char* message)
{
    CHECK_EQ(exec(m, 0), SEVM_ERR_TRAP);
    CHECK_STR(error, message);
}

static void bad_control_flow(void)
{
    Mod m = { 0 };
    mod_func(&m, "main");
    op(&m, SEVM_OP_NOP, 0, 0, 0, 0, 0);
    trap_of(&m, "execution left the code section");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 4);
    trap_of(&m, "misaligned jump target");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, (uint32_t)-8);
    trap_of(&m, "jump out of the code section");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0x80000000u);
    trap_of(&m, "jump out of the code section");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0x7FFFFFF8u);
    trap_of(&m, "jump out of the code section");
    mod_func(&m, "main");
    op(&m, SEVM_OP_SET, 1, 8, 0, 0, 0); /* payload missing */
    trap_of(&m, "truncated instruction");
    mod_func(&m, "main");
    op(&m, 0x77, 0, 0, 0, 0, 0);
    trap_of(&m, "unknown opcode 0x77");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_CALL_SYM, 0, 0, 0, 5);
    trap_of(&m, "invalid symbol index 5");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 5);
    trap_of(&m, "symbol 5 has no address");
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_CALL_SYM, 17, 0, 0, 0);
    trap_of(&m, "more than 16 direct arguments");
}

static void load_store(void)
{
    static const uint64_t value = 0xF1E2D3C4B5A69788u;
    static const uint64_t expected[] = { 0, 0xFFFFFFFFFFFFFF88u, 0xFFFFFFFFFFFF9788u,
                                         0xFFFFFFFFB5A69788u, 0xF1E2D3C4B5A69788u, 0x88, 0x9788,
                                         0xB5A69788u, 0xF1E2D3C4B5A69788u, 0xB5A69788u,
                                         0xF1E2D3C4B5A69788u, 0xF1E2D3C4B5A69788u };
    int t;
    for (t = 1; t <= 11; t++) {
        Mod m = { 0 }; /* odd address, negative offset */
        mod_func(&m, "main");
        op_set(&m, 1, 64);
        op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
        op_set(&m, 3, 33);
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_MEMPTR, 2, 3, 4);
        op_mem(&m, SEVM_OP_STORE, t, 4, 0, -20);
        op_mem(&m, SEVM_OP_LOAD, t, 2, 5, 13);
        op(&m, SEVM_OP_FREE, 2, 0, 0, 0, 0);
        op_ret(&m, 5);
        CHECK_EQ(exec(&m, value), SEVM_OK);
        CHECK_EQ(result, expected[t]);
    }
}

static void memory_faults(void)
{
    static const int offsets[] = { 8, 9, -1, 0x7FFF };
    Mod m = { 0 };
    uint32_t g;
    int i;
    for (i = 0; i < 4; i++) { /* just inside or outside a 16-byte block */
        mod_func(&m, "main");
        op_set(&m, 1, 16);
        op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 2, 3, offsets[i]);
        op_ret(&m, 3);
        CHECK_EQ(exec(&m, 0), i == 0 ? SEVM_OK : SEVM_ERR_OUT_OF_BOUNDS);
    }
    mod_func(&m, "main");
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT8, 0, 1, 100);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_STR(error, "store of 1 bytes at 0x00000000:0x00000064: null pointer");
    mod_func(&m, "main"); /* write to the code section */
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 0);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT8, 0, 1, 0);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_READONLY_WRITE);
    g = mod_data(&m, "const", 6); /* write to a read-only global */
    mod_func(&m, "main");
    mod_symbol(&m, "g", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, g, 6);
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 1);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT8, 0, 1, 1);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT8, 0, 1, 5);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_READONLY_WRITE);
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 0);
    op(&m, SEVM_OP_FREE, 0, 0, 0, 0, 0);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_OUT_OF_BOUNDS);
    mod_func(&m, "main"); /* double free */
    op_set(&m, 1, 8);
    op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
    op(&m, SEVM_OP_FREE, 2, 0, 0, 0, 0);
    op(&m, SEVM_OP_FREE, 2, 0, 0, 0, 0);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_OUT_OF_BOUNDS);
    mod_func(&m, "main"); /* too large: null, no trap */
    op_set(&m, 1, 0x100000000u);
    op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
    op_ret(&m, 2);
    CHECK_EQ(exec(&m, 0), SEVM_OK);
    CHECK_EQ(result, 0);
}

static void copies(void)
{
    Mod m = { 0 };
    mod_func(&m, "main"); /* overlapping copy forward by one byte on the stack */
    op_set(&m, 1, SEVM_MAKE_PTR(1, 0));
    op_set(&m, 2, 0x0807060504030201u);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT64, 1, 2, 0);
    op_set(&m, 3, SEVM_MAKE_PTR(1, 1));
    op_set(&m, 4, 7);
    op(&m, SEVM_OP_MEMCPY, 1, 3, 4, 0, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 1, 5, 0);
    op(&m, SEVM_OP_MEMCPY, 6, 6, 6, 0, 0); /* null, length 0 */
    op_ret(&m, 5);
    CHECK_EQ(exec(&m, 0), SEVM_OK);
    CHECK_EQ(result, 0x0706050403020101u);
    mod_func(&m, "main");
    op_set(&m, 1, SEVM_MAKE_PTR(1, 0));
    op_set(&m, 4, 0x100000001u);
    op(&m, SEVM_OP_MEMCPY, 1, 1, 4, 0, 0);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_OUT_OF_BOUNDS);
    mod_func(&m, "main"); /* realloc keeps the pointer and the content */
    op_set(&m, 1, 8);
    op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
    op_set(&m, 3, 77);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT64, 2, 3, 0);
    op_set(&m, 1, 4096);
    op(&m, SEVM_OP_REALLOC, 2, 1, 4, 0, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 2, 5, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 4, 6, 4088);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 5, 6, 5);
    op_ret(&m, 5);
    CHECK_EQ(exec(&m, 0), SEVM_OK);
    CHECK_EQ(result, 77);
}

static void calling_convention(void)
{
    enum { N = 40 };
    Mod m = { 0 };
    int i;
    /* sum40(a0..a39) = sum of i * a[i]: r0-r14 direct, the rest behind r15 */
    mod_func(&m, "sum40");
    for (i = 0; i < N; i++) {
        int reg = i;
        if (i >= 15) {
            op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 15, 20, (i - 15) * 8);
            reg = 20;
        }
        op_set(&m, 21, (uint64_t)i);
        op(&m, SEVM_OP_MATH2, SEVM_M2_MUL, SEVM_T_INT64, reg, 21, 22);
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 23, 22, 23);
    }
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 23, 100, 23); /* r100 must be 0 */
    op_ret(&m, 23);
    mod_func(&m, "main");
    op_set(&m, 100, 12345);
    op_set(&m, 16, (N - 15) * 8);
    op(&m, SEVM_OP_ALLOC, 16, 15, 0, 0, 0);
    for (i = 0; i < N; i++) {
        op_set(&m, i < 15 ? i : 17, (uint64_t)(i + 1));
        if (i >= 15)
            op_mem(&m, SEVM_OP_STORE, SEVM_T_INT64, 15, 17, (i - 15) * 8);
    }
    op_u32(&m, SEVM_OP_LOAD_SYM, 50, 0, 0, 0);
    op_u32(&m, SEVM_OP_CALL_SYM, 16, 30, 0, 0);
    op(&m, SEVM_OP_CALL_PTR, 16, 31, 50, 0, 0);
    op(&m, SEVM_OP_FREE, 15, 0, 0, 0, 0);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 30, 31, 30);
    op_ret(&m, 30);
    CHECK_EQ(exec(&m, 0), SEVM_OK);
    /* sum of i * (i + 1) for i < 40, twice */
    CHECK_EQ(result, 2 * 21320);
}

static void bad_function_pointers(void)
{
    static const uint64_t bad[] = { 0, SEVM_MAKE_PTR(1, 0), SEVM_MAKE_PTR(0xFFFFFFFEu, 0),
                                    SEVM_MAKE_PTR(0xFFFFFFFFu, 4),
                                    SEVM_MAKE_PTR(0xFFFFFFFFu, 4096) };
    size_t i;
    for (i = 0; i < sizeof bad / sizeof bad[0]; i++) {
        Mod m = { 0 };
        mod_func(&m, "main");
        op(&m, SEVM_OP_CALL_PTR, 0, 1, 0, 0, 0);
        op_ret(&m, 1);
        CHECK_EQ(exec(&m, bad[i]), SEVM_ERR_TRAP);
        CHECK(strstr(error, "is not a function") != NULL);
    }
}

static void deep_recursion(void)
{
    Mod m = { 0 };
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_CALL_SYM, 1, 1, 0, 0);
    op_ret(&m, 1);
    CHECK_EQ(exec(&m, 0), SEVM_ERR_TRAP);
    CHECK_STR(error, "stack overflow: more than 4096 nested calls");
}

int main(void)
{
    RUN(loop);
    RUN(set_lengths);
    RUN(bad_control_flow);
    RUN(load_store);
    RUN(memory_faults);
    RUN(copies);
    RUN(calling_convention);
    RUN(bad_function_pointers);
    RUN(deep_recursion);
    return TEST_RESULT();
}
