#include "sevm_build.h"
#include "sevm_test.h"

static void build_vector(Mod* m)
{
    m->name = "vec";
    m->author = "a";
    m->version = "1.0";
    op_set(m, 0, 42);
    op_ret(m, 0);
    op(m, SEVM_OP_NOP, 0, 0, 0, 0, 0);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT32, 1, 2, 3);
    op(m, SEVM_OP_MATH1, SEVM_M1_SQRT, SEVM_T_DOUBLE, 4, 5, 0);
    op(m, SEVM_OP_CVT, SEVM_T_UINT8, SEVM_T_SINGLE, 6, 7, 0);
    op(m, SEVM_OP_HALT, 0, 0, 0, 0, 0);
    op(m, SEVM_OP_MOV, 8, 9, 0, 0, 0);
    op_u32(m, SEVM_OP_LOAD_SYM, 10, 0, 0, 2);
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT16, 10, 11, -2);
    op_mem(m, SEVM_OP_STORE, SEVM_T_MEMPTR, 10, 11, 8);
    op(m, SEVM_OP_ALLOC, 12, 13, 0, 0, 0);
    op(m, SEVM_OP_FREE, 13, 0, 0, 0, 0);
    op(m, SEVM_OP_MEMCPY, 1, 2, 3, 0, 0);
    op(m, SEVM_OP_REALLOC, 1, 2, 3, 0, 0);
    op(m, SEVM_OP_CMP, SEVM_CMP_GTE, SEVM_T_UINT64, 1, 2, 3);
    op_u32(m, SEVM_OP_JMP, 0, 0, 0, 0u - 0x88u);
    op_u32(m, SEVM_OP_JMP_IF, 3, 1, 0, 8);
    op_u32(m, SEVM_OP_CALL_SYM, 2, 4, 0, 1);
    op(m, SEVM_OP_CALL_PTR, 16, 5, 6, 0, 0);
    op_sys(m, 3, 7, 0x0102, 0x0304);
    op_syst(m, 7, 0x0102, 0x0304);
    op(m, SEVM_OP_SYSCALLR, 3, 7, 8, 9, 0);
    op(m, SEVM_OP_SYSCALLRT, 7, 8, 9, 0, 0);
    op_u32(m, SEVM_OP_EXC, SEVM_EXC_HANDLER, 20, 0, 8);
    op_u32(m, SEVM_OP_EXC, SEVM_EXC_THROW, 20, 0, 0);
    mod_symbol(m, "main", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_EXPORT | SEVM_SYM_FLAG_ENTRY, SEVM_NO_INDEX, 0, 0x18);
    mod_symbol(m, "helper", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_LOCAL, SEVM_NO_INDEX, 0x18, 0xC0);
    mod_symbol(m, "msg", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_LOCAL | SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, 0x20, 3);
    buf_int(&m->data, 0, 8);
    buf_int(&m->data, 12, 8);
    mod_data(m, "hi", 3);
    mod_reloc(m, 0x10, 1, 0);
    mod_reloc(m, 0x18, SEVM_NO_INDEX, 1);
}

static void golden(void)
{
    Mod m = { 0 };
    Buf expected = read_hex(SEVM_VECTORS "/all.hex"), actual;
    SEVM* vm;
    SEVMCpu* cpu;
    SEVMModule* module;
    uint64_t entry;
    build_vector(&m);
    actual = mod_build(&m);
    CHECK_EQ(actual.n, expected.n);
    CHECK(actual.n == expected.n && !memcmp(actual.p, expected.p, actual.n));

    SEVM_CreateVM(&vm);
    CHECK_EQ(SEVM_LoadModule(vm, expected.p, expected.n, &module), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_GetEntryPoint(module, &entry), SEVM_OK);
    CHECK_EQ(entry, SEVM_MAKE_PTR(0xFFFFFFFFu, 0));
    CHECK_EQ(SEVM_CallPtr(cpu, entry), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 42);
    /* relocations: offset in bytes 0-3, slot in bytes 4-7 */
    CHECK_EQ(SEVM_GetMemValue_uint32(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x10)), 0x18);
    CHECK_EQ(SEVM_GetMemValue_uint32(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x14)), 0xFFFFFFFFu);
    CHECK_EQ(SEVM_GetMemValue_uint32(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x18)), 13);
    CHECK_EQ(SEVM_GetMemValue_uint32(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x1C)), 0xFFFFFFFEu);
    /* read-only: the range, its edges, and the code section */
    CHECK_EQ(SEVM_SetMemValue_uint8(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x1F), 1), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_uint8(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x20), 1), SEVM_ERR_READONLY_WRITE);
    CHECK_EQ(SEVM_SetMemValue_uint8(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x22), 1), SEVM_ERR_READONLY_WRITE);
    CHECK_EQ(SEVM_SetMemValue_uint16(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0x1F), 1), SEVM_ERR_READONLY_WRITE);
    CHECK_EQ(SEVM_SetMemValue_uint8(cpu, SEVM_MAKE_PTR(0xFFFFFFFFu, 0), 1), SEVM_ERR_READONLY_WRITE);
    CHECK_EQ(SEVM_GetMemValue_uint8(cpu, SEVM_MAKE_PTR(0xFFFFFFFFu, 0)), SEVM_OP_SET);
    CHECK_EQ(SEVM_FreeMem(cpu, SEVM_MAKE_PTR(0xFFFFFFFEu, 0)), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_LoadModule(vm, expected.p, expected.n, NULL), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(vm);
    buf_free(&actual);
    buf_free(&expected);
    mod_free(&m);
}

static void truncation_and_corruption(void)
{
    Buf b = read_hex(SEVM_VECTORS "/all.hex");
    SEVM* vm;
    size_t i;
    int bit;
    for (i = 0; i < b.n; i++) {
        uint8_t* exact = (uint8_t*)malloc(i ? i : 1); /* exact size, so ASan sees overreads */
        memcpy(exact, b.p, i);
        SEVM_CreateVM(&vm);
        CHECK_EQ(SEVM_LoadModule(vm, exact, i, NULL), SEVM_ERR_INVALID_BINARY);
        CHECK(SEVM_GetLastError(vm)[0] != 0);
        SEVM_DestroyVM(vm);
        free(exact);
    }
    for (i = 0; i < b.n; i++)
        for (bit = 0; bit < 8; bit++) {
            SEVMCpu* cpu;
            SEVMModule* module;
            uint64_t entry;
            b.p[i] ^= (uint8_t)(1 << bit);
            SEVM_CreateVM(&vm);
            if (SEVM_LoadModule(vm, b.p, b.n, &module) == SEVM_OK &&
                SEVM_GetEntryPoint(module, &entry) == SEVM_OK && SEVM_PrepareCall(vm, &cpu) == SEVM_OK &&
                SEVM_BeginCall(cpu, entry) == SEVM_OK)
                SEVM_Run(cpu, 1000); /* must not crash */
            SEVM_DestroyVM(vm);
            b.p[i] ^= (uint8_t)(1 << bit);
        }
    buf_free(&b);
}

static SEVM_Status load(Mod* m, char* error)
{
    SEVM* vm;
    SEVM_Status s;
    SEVM_CreateVM(&vm);
    s = mod_load(vm, m, NULL);
    strcpy(error, SEVM_GetLastError(vm));
    SEVM_DestroyVM(vm);
    mod_free(m);
    memset(m, 0, sizeof *m);
    return s;
}

static void rejected(void)
{
    Mod m = { 0 };
    char error[512];
    m.name = "m";
    op_ret(&m, 0);
    mod_symbol(&m, "f", SEVM_SYM_FUNCTION, 0, SEVM_NO_INDEX, 8, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    CHECK_STR(error, "function 'f': invalid offset");
    m.name = "m";
    op_ret(&m, 0);
    mod_symbol(&m, "f", SEVM_SYM_FUNCTION, 0, SEVM_NO_INDEX, 4, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_symbol(&m, "g", SEVM_SYM_GLOBAL, 0, SEVM_NO_INDEX, 1, UINT64_MAX);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_symbol(&m, "g", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    CHECK_STR(error, "read-only global 'g' has no size");
    m.name = "m";
    mod_symbol(&m, "g", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_IMPORT, SEVM_NO_INDEX, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_STR(error, "'g' was not bound by the linker");
    m.name = "m";
    mod_symbol(&m, "g", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_IMPORT, 0, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY); /* its own library */
    m.name = "m";
    op_ret(&m, 0);
    mod_symbol(&m, "library", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    mod_symbol(&m, "f", SEVM_SYM_FUNCTION, 0, 0, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_symbol(&m, "t", 9, 0, SEVM_NO_INDEX, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_data(&m, "abcdefg", 7); /* no NUL, too short for a pointer */
    mod_symbol_at(&m, 0, SEVM_SYM_GLOBAL, 0, SEVM_NO_INDEX, 0, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_data(&m, "abcdefg", 7);
    mod_reloc(&m, 0, SEVM_NO_INDEX, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_data(&m, "abcdefgh", 8);
    mod_reloc(&m, 0xFFFFFFFCu, SEVM_NO_INDEX, 0);
    CHECK_EQ(load(&m, error), SEVM_ERR_INVALID_BINARY);
    m.name = "m";
    mod_symbol(&m, "library", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    mod_reloc(&m, 0, 0, 0);
    CHECK(load(&m, error) != SEVM_OK);
}

/* ---- Signatures ---- */

static size_t signed_length;
static int32_t verify(void* user, const void* data, size_t n, const void* sig, size_t sig_n)
{
    (void)user;
    signed_length = n;
    return !memcmp(data, "SEVM", 4) && sig_n == 3 && !memcmp(sig, "sig", 3);
}

static void signatures(void)
{
    Buf b = read_hex(SEVM_VECTORS "/all.hex");
    size_t covered = b.n, flag = 4 + 4 + 7 + 5 + 7 + 4 + 4;
    SEVM* vm;
    CHECK_EQ(b.p[flag], 0);
    b.p[flag] = 1;
    buf_int(&b, 3, 4);
    buf_put(&b, "sig", 3);
    SEVM_CreateVM(&vm);
    CHECK_EQ(SEVM_LoadModule(vm, b.p, b.n, NULL), SEVM_ERR_INVALID_SIGNATURE);
    SEVM_SetSignatureVerifier(vm, verify, NULL, 0);
    CHECK_EQ(SEVM_LoadModule(vm, b.p, b.n, NULL), SEVM_OK);
    CHECK_EQ(signed_length, covered);
    SEVM_DestroyVM(vm);
    b.p[b.n - 1] = 'X';
    SEVM_CreateVM(&vm);
    SEVM_SetSignatureVerifier(vm, verify, NULL, 1);
    CHECK_EQ(SEVM_LoadModule(vm, b.p, b.n, NULL), SEVM_ERR_INVALID_SIGNATURE);
    CHECK_EQ(SEVM_LoadModule(vm, b.p, b.n - 1, NULL), SEVM_ERR_INVALID_BINARY);
    SEVM_SetSignatureVerifier(vm, NULL, NULL, 1);
    CHECK_EQ(SEVM_LoadModule(vm, b.p, b.n, NULL), SEVM_OK);
    SEVM_DestroyVM(vm);
    buf_free(&b);
}

int main(void)
{
    RUN(golden);
    RUN(truncation_and_corruption);
    RUN(rejected);
    RUN(signatures);
    return TEST_RESULT();
}
