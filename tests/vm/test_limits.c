/* Every allocation request of a complete run fails once. The allocator forwards
 * to malloc and counts live blocks. */
#include "sevm_build.h"
#include "sevm_test.h"

static long requests, fail_at, live;

static void* counting_alloc(void* user, size_t n)
{
    void* p;
    (void)user;
    if (++requests == fail_at)
        return NULL;
    p = malloc(n);
    if (p)
        live++;
    return p;
}

static void counting_free(void* user, void* p)
{
    (void)user;
    live--;
    free(p);
}

static SEVM_Status noop(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                        uint64_t* r, void* u)
{
    (void)c; (void)ns; (void)fn; (void)a; (void)n; (void)r; (void)u;
    return SEVM_OK;
}

static int scenario(const Buf* file)
{
    SEVM_Config c;
    SEVM* vm;
    SEVMCpu* cpu;
    int ok = 0;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.alloc = counting_alloc;
    c.free = counting_free;
    if (SEVM_CreateVMEx(&c, &vm) != SEVM_OK)
        return 0;
    if (SEVM_SetSyscall(vm, 0x100, 1, noop, NULL) == SEVM_OK &&
        SEVM_RegisterNative(vm, "h", "n", noop, NULL) == SEVM_OK &&
        SEVM_LoadModule(vm, file->p, file->n, NULL) == SEVM_OK &&
        SEVM_PrepareCall(vm, &cpu) == SEVM_OK && SEVM_Call(cpu, "main") == SEVM_OK)
        ok = SEVM_GetRegValue_uint64(cpu, 0) != 0;
    SEVM_DestroyVM(vm);
    return ok;
}

static void failing_allocations(void)
{
    Mod m = { 0 };
    Buf file;
    long total, i;
    m.name = "t";
    mod_func(&m, "callee");
    op_ret(&m, 0);
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_CALL_SYM, 1, 5, 0, 0);
    op_set(&m, 1, 100);
    op(&m, SEVM_OP_ALLOC, 1, 2, 0, 0, 0);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT8, 2, 1, 0); /* traps if ALLOC returned null */
    op(&m, SEVM_OP_REALLOC, 2, 1, 3, 0, 0);
    op(&m, SEVM_OP_FREE, 2, 0, 0, 0, 0);
    op_ret(&m, 3);
    mod_symbol(&m, "ro", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, 0, 1);
    file = mod_build(&m);
    fail_at = 0;
    CHECK(scenario(&file));
    CHECK_EQ(live, 0);
    total = requests;
    CHECK(total > 10);
    for (i = 1; i <= total; i++) {
        requests = 0;
        fail_at = i;
        CHECK(!scenario(&file));
        CHECK_EQ(live, 0);
    }
    buf_free(&file);
    mod_free(&m);
}

/* main allocates blocks of 1000 bytes until one fails, and returns their number. With `reuse`, it
 * frees each at once and stops after 100. */
static Buf allocating_module(int reuse)
{
    Mod m = { 0 };
    Buf file;
    m.name = "t";
    mod_func(&m, "main");
    op_set(&m, 1, 1000);
    op_set(&m, 2, 0);
    op_set(&m, 3, 1);
    op_set(&m, 5, 100);
    /* loop: */
    op(&m, SEVM_OP_ALLOC, 1, 4, 0, 0, 0);
    op(&m, SEVM_OP_CMP, SEVM_CMP_EQ, SEVM_T_MEMPTR, 4, 7, 6); /* r7 is 0 */
    op_u32(&m, SEVM_OP_JMP_IF, 6, 0, 0, (uint32_t)(reuse ? 40 : 24));
    if (reuse)
        op(&m, SEVM_OP_FREE, 4, 0, 0, 0, 0);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 2, 3, 2);
    if (reuse) {
        op(&m, SEVM_OP_CMP, SEVM_CMP_LT, SEVM_T_INT64, 2, 5, 6);
        op_u32(&m, SEVM_OP_JMP_IF, 6, 0, 0, (uint32_t)-48);
    } else {
        op_u32(&m, SEVM_OP_JMP, 0, 0, 0, (uint32_t)-32);
    }
    op_ret(&m, 2);
    file = mod_build(&m);
    mod_free(&m);
    return file;
}

static void memory_limit(void)
{
    int reuse;
    for (reuse = 0; reuse < 2; reuse++) {
        Buf file = allocating_module(reuse);
        SEVM_Config c;
        SEVM* vm;
        SEVMCpu* cpu;
        uint64_t p;
        memset(&c, 0, sizeof c);
        c.struct_size = sizeof c;
        c.memory_limit = 20000;
        CHECK_EQ(SEVM_CreateVMEx(&c, &vm), SEVM_OK);
        CHECK_EQ(SEVM_LoadModule(vm, file.p, file.n, NULL), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
        CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_OK);
        if (reuse) {
            CHECK_EQ(SEVM_GetRegValue_uint64(cpu, 0), 100);
            CHECK_EQ(SEVM_AllocMem(cpu, 20000), 0);
            p = SEVM_AllocMem(cpu, 10000);
            CHECK(p != 0);
            CHECK_EQ(SEVM_ReAllocMem(cpu, p, 12000), 0); /* both exist for a moment */
            CHECK_EQ(SEVM_GetMemSize(cpu, p), 10000);
            CHECK_EQ(SEVM_ReAllocMem(cpu, p, 5000), p);
            CHECK_EQ(SEVM_ReAllocMem(cpu, p, 12000), p);
            CHECK_EQ(SEVM_FreeMem(cpu, p), SEVM_OK);
            CHECK(SEVM_AllocMem(cpu, 15000) != 0);
        } else {
            uint64_t n = SEVM_GetRegValue_uint64(cpu, 0);
            CHECK(n >= 15 && n <= 19); /* fewer than 20, because the bookkeeping counts */
            CHECK_EQ(SEVM_AllocMem(cpu, 1000), 0);
        }
        SEVM_DestroyVM(vm);
        buf_free(&file);
    }
}

int main(void)
{
    RUN(failing_allocations);
    RUN(memory_limit);
    return TEST_RESULT();
}
