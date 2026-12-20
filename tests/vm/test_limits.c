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

int main(void)
{
    RUN(failing_allocations);
    return TEST_RESULT();
}
