/* Eight OS threads run guest code that allocates, publishes, reads, resizes and
 * frees blocks of each other. Guest errors (use after free) must end in a clean
 * OUT_OF_BOUNDS status, never in a host error. ASan and TSan watch the rest. */
#include "sevm_build.h"
#include "sevm_test.h"
#include "sevm_threads.h"

enum { THREADS = 8, SHARED = 32, ROUNDS = 400, LOOPS = 50 };

static SEVM* vm;
static test_mutex shared_lock;
static uint64_t shared[SHARED];
static int faults, finished;

/* exchange(index, ptr) -> old ptr */
static SEVM_Status host_exchange(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                                 uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu; (void)ns; (void)fn; (void)argc; (void)user;
    mutex_lock(&shared_lock);
    *ret = shared[args[0] % SHARED];
    shared[args[0] % SHARED] = args[1];
    mutex_unlock(&shared_lock);
    return SEVM_OK;
}

/* peek(index) -> ptr, which another thread may free at any time */
static SEVM_Status host_peek(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                             uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu; (void)ns; (void)fn; (void)argc; (void)user;
    mutex_lock(&shared_lock);
    *ret = shared[args[0] % SHARED];
    mutex_unlock(&shared_lock);
    return SEVM_OK;
}

/* Reads a pinned block while the CPU counts as blocked. */
static SEVM_Status host_slow_read(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                                  uint8_t argc, uint64_t* ret, void* user)
{
    void* p;
    SEVMPin* pin;
    uint64_t a, b;
    (void)ns; (void)fn; (void)argc; (void)user;
    if (SEVM_PinMem(cpu, args[0], 16, 0, &p, &pin) != SEVM_OK)
        return SEVM_OK;
    SEVM_EnterBlocking(cpu);
    memcpy(&a, p, 8);
    thread_yield();
    memcpy(&b, (char*)p + 8, 8);
    SEVM_ExitBlocking(cpu);
    SEVM_UnpinMem(cpu, pin);
    *ret = a ^ b;
    return SEVM_OK;
}

static void build(Mod* m)
{
    uint32_t loop;
    m->name = "stress";
    mod_func(m, "work"); /* work(seed): LOOPS times with r20 as the changing index */
    op(m, SEVM_OP_MOV, 0, 20, 0, 0, 0);
    op_set(m, 21, LOOPS);
    op_set(m, 22, 1);
    op_set(m, 23, 16);
    op_set(m, 24, 4096);
    op_set(m, 25, 7);
    loop = (uint32_t)m->code.n;
    /* p = alloc(16); p[0] = p[1] = r20; old = exchange(r20, p) */
    op(m, SEVM_OP_ALLOC, 23, 30, 0, 0, 0);
    op_mem(m, SEVM_OP_STORE, SEVM_T_INT64, 30, 20, 0);
    op_mem(m, SEVM_OP_STORE, SEVM_T_INT64, 30, 20, 8);
    op(m, SEVM_OP_MOV, 20, 0, 0, 0, 0);
    op(m, SEVM_OP_MOV, 30, 1, 0, 0, 0);
    op_sys(m, 2, 31, 0x100, 1);
    /* old was owned by whoever took it out: resize and free it */
    op(m, SEVM_OP_REALLOC, 31, 24, 32, 0, 0);
    op(m, SEVM_OP_FREE, 32, 0, 0, 0, 0);
    /* q = peek(r20 + 7): its two words must be equal */
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 20, 25, 20);
    op(m, SEVM_OP_MOV, 20, 0, 0, 0, 0);
    op_sys(m, 1, 33, 0x100, 2);
    op_u32(m, SEVM_OP_JMP_IF, 33, 1, 0, 56);
    op(m, SEVM_OP_MOV, 33, 0, 0, 0, 0);
    op_sys(m, 1, 36, 0x100, 3);
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT64, 33, 34, 0);
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT64, 33, 35, 8);
    op(m, SEVM_OP_MATH2, SEVM_M2_XOR, SEVM_T_INT64, 34, 35, 35);
    op(m, SEVM_OP_MATH2, SEVM_M2_OR, SEVM_T_INT64, 35, 36, 40);
    op_u32(m, SEVM_OP_JMP_IF, 40, 0, 0, 24);
    op(m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT64, 21, 22, 21);
    op_u32(m, SEVM_OP_JMP_IF, 21, 0, 0, loop - (uint32_t)m->code.n);
    op_ret(m, 40); /* 0, or the difference */
}

static void worker(void* arg)
{
    SEVMCpu* cpu;
    uint64_t seed = (uint64_t)(size_t)arg * 1000003u;
    int i, bad = 0, done = 0, fault = 0;
    if (SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        abort();
    for (i = 0; i < ROUNDS; i++) {
        SEVM_Status s;
        SEVM_SetRegValue_uint64(cpu, 0, seed + (uint64_t)i * 31u);
        s = SEVM_Call(cpu, "work");
        if (s == SEVM_OK) {
            done++;
            bad += SEVM_GetRegValue_uint64(cpu, 0) != 0;
        } else if (s == SEVM_ERR_OUT_OF_BOUNDS) {
            fault++;
        } else {
            bad++;
        }
    }
    SEVM_DestroyVM_CPU(cpu);
    mutex_lock(&shared_lock);
    finished += done;
    faults += fault;
    CHECK_EQ(bad, 0);
    mutex_unlock(&shared_lock);
}

static void stress(void)
{
    SEVM_Config c = threaded_config();
    Mod m = { 0 };
    test_thread t[THREADS];
    int i;
    mutex_init(&shared_lock);
    build(&m);
    CHECK_EQ(SEVM_CreateVMEx(&c, &vm), SEVM_OK);
    SEVM_SetSyscall(vm, 0x100, 1, host_exchange, NULL);
    SEVM_SetSyscall(vm, 0x100, 2, host_peek, NULL);
    SEVM_SetSyscall(vm, 0x100, 3, host_slow_read, NULL);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    for (i = 0; i < THREADS; i++)
        t[i] = thread_create(worker, (void*)(size_t)(i + 1));
    for (i = 0; i < THREADS; i++)
        thread_join(t[i]);
    CHECK_EQ(finished + faults, THREADS * ROUNDS);
    CHECK(finished > 0);
    printf("     %d calls finished, %d ended with a guest use after free\n", finished, faults);
    SEVM_DestroyVM(vm);
    mod_free(&m);
    mutex_free(&shared_lock);
}

static void spin(void* arg)
{
    SEVMCpu* cpu = (SEVMCpu*)arg;
    SEVM_Status s = SEVM_Call(cpu, "forever");
    mutex_lock(&shared_lock);
    CHECK_EQ(s, SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(cpu), 5);
    mutex_unlock(&shared_lock);
}

static void stop_request(void)
{
    SEVM_Config c = threaded_config();
    Mod m = { 0 };
    SEVMCpu* cpus[4];
    test_thread t[4];
    int i;
    mutex_init(&shared_lock);
    m.name = "m";
    mod_func(&m, "forever");
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0);
    SEVM_CreateVMEx(&c, &vm);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    for (i = 0; i < 4; i++) {
        CHECK_EQ(SEVM_PrepareCall(vm, &cpus[i]), SEVM_OK);
        t[i] = thread_create(spin, cpus[i]);
    }
    SEVM_RequestStop(vm, 5);
    for (i = 0; i < 4; i++)
        thread_join(t[i]);
    SEVM_DestroyVM(vm);
    mod_free(&m);
    mutex_free(&shared_lock);
}

int main(void)
{
    RUN(stress);
    RUN(stop_request);
    return TEST_RESULT();
}
