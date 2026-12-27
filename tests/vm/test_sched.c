/* Threads of the guest that take turns on one host thread. */
#include "sevm_build.h"
#include "sevm_test.h"

/* ---- Guest code --------------------------------------------------------------------- */

/* Every function gets the address of a shared block and keeps it in r30. */
enum { SHARED = 30, RESULT = 20 };

static void begin(Mod* m, const char* name)
{
    mod_func(m, name);
    op(m, SEVM_OP_MOV, 0, SHARED, 0, 0, 0);
}
static void sys(Mod* m, int ns, int fn, int argc)
{
    op_u32(m, SEVM_OP_SYSCALL, argc, RESULT, 0, (uint32_t)ns | (uint32_t)fn << 16);
}
static void load(Mod* m, int reg, int word) { op_mem(m, SEVM_OP_LOAD, SEVM_T_INT64, SHARED, reg, word * 8); }
static void store(Mod* m, int word, int reg) { op_mem(m, SEVM_OP_STORE, SEVM_T_INT64, SHARED, reg, word * 8); }
static void add(Mod* m, int reg, int64_t n)
{
    op_set(m, 25, (uint64_t)n);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, reg, 25, reg);
}
static void note(Mod* m, uint64_t v) /* tells the host */
{
    op_set(m, 0, v);
    sys(m, 0x100, 1, 1);
}
static void note_result(Mod* m)
{
    op(m, SEVM_OP_MOV, RESULT, 0, 0, 0, 0);
    sys(m, 0x100, 1, 1);
}
/* Starts the function whose address is in a word, and keeps the id in another. */
static void start(Mod* m, int function_word, int id_word)
{
    load(m, 0, function_word);
    op(m, SEVM_OP_MOV, SHARED, 1, 0, 0, 0);
    op_set(m, 2, 0);
    sys(m, 6, 1, 3);
    store(m, id_word, RESULT);
}
/* A call of namespace 6 with words of the block as arguments. */
static void on(Mod* m, int fn, int word)
{
    load(m, 0, word);
    sys(m, 6, fn, 1);
}
static void on2(Mod* m, int fn, int word, int word2)
{
    load(m, 1, word2);
    load(m, 0, word);
    sys(m, 6, fn, 2);
}
static void join(Mod* m, int id_word)
{
    load(m, 0, id_word);
    op_set(m, 1, 0);
    sys(m, 6, 2, 2);
}
static uint32_t loop_start(Mod* m, int n)
{
    op_set(m, 26, (uint64_t)n);
    return (uint32_t)m->code.n;
}
static void loop_end(Mod* m, uint32_t at)
{
    add(m, 26, -1);
    op_u32(m, SEVM_OP_JMP_IF, 26, 0, 0, at - (uint32_t)m->code.n);
}
static void ret(Mod* m, int64_t v)
{
    op_set(m, 0, (uint64_t)v);
    op_ret(m, 0);
}

/* ---- The host ---------------------------------------------------------------------------- */

typedef struct Host {
    SEVM* vm;
    SEVMCpu* cpu;
    uint64_t shared;
    int64_t notes[256];
    int count, panics;
    int64_t time, slept; /* its clock only moves when it sleeps */
    int stop_when_sleeping;
    long allocations, fail_at;
} Host;

static SEVM_Status host_note(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                             uint64_t* r, void* user)
{
    Host* h = (Host*)user;
    (void)cpu; (void)ns; (void)fn; (void)n; (void)r;
    if (h->count < 256)
        h->notes[h->count++] = (int64_t)a[0];
    return SEVM_OK;
}
static SEVM_Status host_nested(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                               uint64_t* r, void* user)
{
    (void)ns; (void)fn; (void)n; (void)user;
    return SEVM_CallNested(cpu, a[0], a + 1, 1, r);
}
/* Calls the guest on a CPU of its own, from inside of a thread. */
static SEVM_Status host_other_cpu(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                                  uint64_t* r, void* user)
{
    SEVMCpu* other;
    SEVM_Status s;
    (void)ns; (void)fn; (void)n; (void)user;
    if (SEVM_PrepareCall(SEVM_GetVM(cpu), &other) != SEVM_OK)
        return SEVM_ERR_OUT_OF_MEMORY;
    SEVM_SetRegValue_uint64(other, 0, a[1]);
    s = SEVM_CallPtr(other, a[0]);
    *r = SEVM_GetRegValue_uint64(other, 0);
    SEVM_DestroyVM_CPU(other);
    return s;
}
static SEVM_Status host_exit(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                             uint64_t* r, void* user)
{
    (void)ns; (void)fn; (void)n; (void)user;
    *r = a[0];
    return SEVM_EndThreads(cpu, (int64_t)a[0]);
}
static SEVM_Status host_throw(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* a, uint8_t n,
                              uint64_t* r, void* user)
{
    (void)ns; (void)fn; (void)a; (void)n; (void)r; (void)user;
    return SEVM_Throw(cpu, "Game.Lost", "in a thread");
}
static void on_panic(SEVMCpu* cpu, SEVM_Status s, const char* message, void* user)
{
    (void)cpu; (void)s; (void)message;
    ((Host*)user)->panics++;
}
static int64_t host_clock(void* user) { return ((Host*)user)->time; }
static void host_sleep(void* user, int64_t ns)
{
    Host* h = (Host*)user;
    CHECK(ns > 0);
    h->time += ns;
    h->slept += ns;
    if (h->stop_when_sleeping)
        SEVM_RequestStop(h->vm, 77);
}
static void* host_alloc(void* user, size_t n)
{
    Host* h = (Host*)user;
    return ++h->allocations == h->fail_at ? NULL : malloc(n);
}
static void host_free(void* user, void* p) { (void)user; free(p); }

static void set_word(Host* h, int word, uint64_t v)
{
    CHECK_EQ(SEVM_SetMemValue_uint64(h->cpu, h->shared + (uint64_t)word * 8, v), SEVM_OK);
}
static int64_t word(Host* h, int i) { return SEVM_GetMemValue_int64(h->cpu, h->shared + (uint64_t)i * 8); }

/* Word 10 is the address of "a", word 11 of "b". */
static void open_host(Host* h, Mod* m, uint32_t slice, int with_clock)
{
    SEVM_ThreadConfig c = { 0 };
    uint64_t p;
    c.struct_size = sizeof c;
    c.slice = slice;
    c.max_threads = 8;
    c.user = h;
    if (with_clock) {
        c.clock = host_clock;
        c.sleep = host_sleep;
    }
    memset(h, 0, sizeof *h);
    m->name = "guest";
    CHECK_EQ(SEVM_CreateVM(&h->vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableEmulatedThreads(h->vm, &c), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(h->vm, 0x100, 1, host_note, h), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(h->vm, 0x100, 2, host_nested, h), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(h->vm, 0x100, 3, host_exit, h), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(h->vm, 0x100, 4, host_other_cpu, h), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(h->vm, 0x100, 5, host_throw, h), SEVM_OK);
    SEVM_SetPanicHandler(h->vm, on_panic, h);
    CHECK_EQ(mod_load(h->vm, m, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(h->vm, &h->cpu), SEVM_OK);
    h->shared = SEVM_AllocMem(h->cpu, 1024);
    if (SEVM_FindSymbol(h->vm, "a", &p) == SEVM_OK)
        set_word(h, 10, p);
    if (SEVM_FindSymbol(h->vm, "b", &p) == SEVM_OK)
        set_word(h, 11, p);
    mod_free(m);
}
static SEVM_Status call(Host* h, const char* name)
{
    SEVM_SetRegValue_uint64(h->cpu, 0, h->shared);
    return SEVM_Call(h->cpu, name);
}
static void close_host(Host* h) { SEVM_DestroyVM(h->vm); }
static void check_notes(Host* h, const char* expected)
{
    char text[1024];
    int i;
    size_t n = 0;
    text[0] = 0;
    for (i = 0; i < h->count && n < sizeof text - 24; i++)
        n += (size_t)snprintf(text + n, sizeof text - n, i ? " %lld" : "%lld", (long long)h->notes[i]);
    CHECK_STR(text, expected);
    h->count = 0;
}

/* ---- Tests ----------------------------------------------------------------------------------- */

static void turns(void)
{
    Mod m = { 0 };
    Host h;
    uint32_t at;
    int f;
    for (f = 0; f < 2; f++) {
        begin(&m, f ? "b" : "a");
        at = loop_start(&m, 4);
        note(&m, (uint64_t)f + 1);
        loop_end(&m, at);
        ret(&m, 100 + f);
    }
    begin(&m, "main");
    start(&m, 10, 0);
    start(&m, 11, 1);
    load(&m, 0, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT64, SHARED, 1, 8 * 20); /* where the result goes */
    sys(&m, 6, 2, 2);
    note_result(&m);
    load(&m, 0, 20);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 0, 0, 0);
    sys(&m, 0x100, 1, 1);
    join(&m, 1);
    note_result(&m);
    ret(&m, 5);
    open_host(&h, &m, 1, 0); /* one instruction each, like SEVM_Step */
    set_word(&h, 20, h.shared + 21 * 8);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(h.cpu, 0), 5);
    /* The first thread started a few instructions earlier. */
    check_notes(&h, "1 1 2 1 2 1 2 2 0 100 0");
    CHECK_EQ(call(&h, "main"), SEVM_OK); /* the same order every time */
    check_notes(&h, "1 1 2 1 2 1 2 2 0 100 0");
    close_host(&h);
}

/* Two threads add to a word in three instructions. */
static int64_t count(uint32_t slice, int locked)
{
    Mod m = { 0 };
    Host h;
    uint32_t at;
    int64_t result;
    begin(&m, "a");
    at = loop_start(&m, 500);
    if (locked)
        on(&m, 0x11, 2);
    load(&m, 5, 3);
    add(&m, 5, 1);
    store(&m, 3, 5);
    if (locked)
        on(&m, 0x14, 2);
    loop_end(&m, at);
    ret(&m, 0);
    begin(&m, "main");
    op_set(&m, 0, 0);
    sys(&m, 6, 0x10, 1);
    store(&m, 2, RESULT);
    start(&m, 10, 0);
    start(&m, 10, 1);
    join(&m, 0);
    join(&m, 1);
    on(&m, 0x15, 2);
    note_result(&m);
    ret(&m, 0);
    open_host(&h, &m, slice, 0);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    check_notes(&h, "0");
    result = word(&h, 3);
    close_host(&h);
    return result;
}
static void mutexes(void)
{
    uint32_t slice;
    CHECK(count(5, 0) < 1000); /* so the threads do interrupt each other */
    for (slice = 1; slice < 24; slice++)
        CHECK_EQ(count(slice, 1), 1000);
    CHECK_EQ(count(0, 1), 1000);
}

/* A producer and a consumer with room for one value. */
static void conditions(void)
{
    uint32_t slice;
    for (slice = 1; slice < 12; slice++) {
        Mod m = { 0 };
        Host h;
        uint32_t at, wait;
        int f;
        for (f = 0; f < 2; f++) {
            begin(&m, f ? "b" : "a");
            at = loop_start(&m, 5);
            on(&m, 0x11, 2);
            wait = (uint32_t)m.code.n;
            load(&m, 5, 3); /* full? */
            op_u32(&m, SEVM_OP_JMP_IF, 5, !f, 0, 8 * 5);
            on2(&m, 0x21, 4, 2);
            op_u32(&m, SEVM_OP_JMP, 0, 0, 0, wait - (uint32_t)m.code.n);
            if (f) {
                load(&m, 0, 5);
                sys(&m, 0x100, 1, 1);
            } else {
                store(&m, 5, 26);
            }
            op_set(&m, 5, f ? 0 : 1);
            store(&m, 3, 5);
            on(&m, 0x24, 4);
            on(&m, 0x14, 2);
            loop_end(&m, at);
            ret(&m, 0);
        }
        begin(&m, "main");
        op_set(&m, 0, 0);
        sys(&m, 6, 0x10, 1);
        store(&m, 2, RESULT);
        sys(&m, 6, 0x20, 0);
        store(&m, 4, RESULT);
        start(&m, 11, 1);
        start(&m, 10, 0);
        join(&m, 0);
        join(&m, 1);
        on(&m, 0x25, 4);
        note_result(&m);
        ret(&m, 0);
        open_host(&h, &m, slice, 0);
        CHECK_EQ(call(&h, "main"), SEVM_OK);
        check_notes(&h, "5 4 3 2 1 0");
        close_host(&h);
    }
}

static void deadlock(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "a");
    on(&m, 0x41, 2);
    ret(&m, 0);
    begin(&m, "main");
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    store(&m, 2, RESULT);
    start(&m, 10, 0);
    join(&m, 0);
    ret(&m, 0);
    begin(&m, "fine");
    ret(&m, 3);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(h.cpu), "deadlock") != NULL);
    CHECK_EQ(h.panics, 1);
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_HALTED); /* no thread is left */
    CHECK_EQ(call(&h, "fine"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(h.cpu, 0), 3);
    close_host(&h);
}

static void trap_in_thread(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "a");
    op_set(&m, 5, 0);
    op(&m, SEVM_OP_MATH2, SEVM_M2_DIV, SEVM_T_INT64, 5, 5, 5);
    ret(&m, 0);
    begin(&m, "b"); /* never ends */
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, 0);
    begin(&m, "main");
    sys(&m, 6, 4, 0);
    note_result(&m);
    start(&m, 11, 1);
    start(&m, 10, 0);
    join(&m, 0);
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(h.cpu), "thread 3: integer division by zero");
    check_notes(&h, "1"); /* the id of the main thread */
    CHECK_EQ(h.panics, 1);
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_HALTED);
    close_host(&h);

    memset(&m, 0, sizeof m);
    begin(&m, "a"); /* an exception that nothing catches: the call of the host knows it */
    sys(&m, 0x100, 5, 0);
    ret(&m, 0);
    begin(&m, "main");
    start(&m, 10, 0);
    join(&m, 0);
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(h.cpu), "thread 2: Unhandled exception. Game.Lost: in a thread");
    CHECK_STR(SEVM_GetUncaughtType(h.cpu), "Game.Lost");
    CHECK_STR(SEVM_GetUncaughtMessage(h.cpu), "in a thread");
    close_host(&h);
}

/* thread.exit, and a function of the host that ends the program, in a thread and in main. */
static void ends(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "a");
    op_set(&m, 0, 9);
    sys(&m, 6, 6, 1);
    note(&m, 666);
    ret(&m, 0);
    begin(&m, "b");
    op_set(&m, 0, 41);
    sys(&m, 0x100, 3, 1);
    note(&m, 666);
    ret(&m, 0);
    begin(&m, "main");
    start(&m, 10, 0);
    join(&m, 0);
    note_result(&m);
    start(&m, 11, 0);
    join(&m, 0);
    note(&m, 666);
    ret(&m, 0);
    begin(&m, "main_exits");
    start(&m, 10, 0);
    op_set(&m, 0, 42);
    sys(&m, 6, 6, 1);
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(h.cpu), 41);
    check_notes(&h, "0");
    CHECK_EQ(call(&h, "main_exits"), SEVM_OK);
    CHECK_EQ(SEVM_GetExitCode(h.cpu), 42);
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_HALTED);
    close_host(&h);
}

/* The host has its own main loop and several CPUs. */
static void rounds(void)
{
    Mod m = { 0 };
    Host h;
    SEVMCpu* second;
    uint64_t f;
    uint32_t at;
    begin(&m, "work");
    at = loop_start(&m, 3);
    sys(&m, 6, 4, 0);
    note_result(&m);
    sys(&m, 6, 5, 0); /* yield */
    loop_end(&m, at);
    ret(&m, 8);
    begin(&m, "waits");
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    op(&m, SEVM_OP_MOV, RESULT, 0, 0, 0, 0);
    sys(&m, 6, 0x41, 1);
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(SEVM_PrepareCall(h.vm, &second), SEVM_OK);
    CHECK_EQ(SEVM_RunThreads(h.vm, 1), SEVM_HALTED);
    CHECK_EQ(SEVM_FindSymbol(h.vm, "work", &f), SEVM_OK);
    CHECK_EQ(SEVM_BeginCall(h.cpu, f), SEVM_OK);
    CHECK_EQ(SEVM_BeginCall(second, f), SEVM_OK);
    CHECK_EQ(SEVM_RunThreads(h.vm, 1), SEVM_OK);
    check_notes(&h, "1 2");
    CHECK_EQ(SEVM_RunThreads(h.vm, 2), SEVM_OK);
    check_notes(&h, "1 2 1 2");
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_HALTED);
    CHECK_EQ(SEVM_GetRegValue_int64(second, 0), 8);
    CHECK_EQ(SEVM_GetThreadId(h.cpu), 1);
    CHECK_EQ(SEVM_GetThreadId(second), 2);
    /* Without the scheduler: every CPU by hand. */
    CHECK_EQ(SEVM_FindSymbol(h.vm, "waits", &f), SEVM_OK);
    CHECK_EQ(SEVM_BeginCall(second, f), SEVM_OK);
    CHECK_EQ(SEVM_Run(second, 0), SEVM_YIELDED);
    CHECK_EQ(SEVM_Run(second, 0), SEVM_YIELDED);
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_YIELDED); /* only the host could help */
    SEVM_DestroyVM_CPU(second);
    CHECK_EQ(SEVM_RunThreads(h.vm, 0), SEVM_HALTED);
    close_host(&h);
}

static void waiting_for_time(void)
{
    Mod m = { 0 };
    Host h;
    int round;
    begin(&m, "a");
    op_set(&m, 0, 100);
    sys(&m, 5, 3, 1);
    note(&m, 2);
    ret(&m, 0);
    begin(&m, "main");
    start(&m, 10, 0);
    op_set(&m, 0, 0);
    sys(&m, 6, 0x10, 1);
    store(&m, 2, RESULT);
    sys(&m, 6, 0x20, 0);
    store(&m, 3, RESULT);
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    store(&m, 4, RESULT);
    on(&m, 0x11, 2);
    op_set(&m, 2, 50);
    load(&m, 1, 2);
    load(&m, 0, 3);
    sys(&m, 6, 0x22, 3);
    note_result(&m);
    on(&m, 0x14, 2); /* the mutex is locked again */
    note_result(&m);
    op_set(&m, 1, 1000);
    load(&m, 0, 4);
    sys(&m, 6, 0x42, 2);
    note_result(&m);
    op_set(&m, 0, (uint64_t)-1);
    sys(&m, 5, 3, 1);
    note_result(&m);
    ret(&m, 0);
    for (round = 0; round < 2; round++) {
        Mod copy = { 0 };
        copy = m;
        memset(&m, 0, sizeof m);
        if (round == 0) { /* keep the code for the second round */
            m.code.p = NULL;
            buf_put(&m.code, copy.code.p, copy.code.n);
            buf_put(&m.data, copy.data.p, copy.data.n);
            buf_put(&m.symbols, copy.symbols.p, copy.symbols.n);
            m.symbol_count = copy.symbol_count;
        }
        open_host(&h, &copy, 0, 1);
        if (round == 0) {
            CHECK_EQ(call(&h, "main"), SEVM_OK);
            check_notes(&h, "-110 0 2 -110 -22");
            CHECK_EQ(h.slept, 1050);
        } else { /* SEVM_RequestStop while all sleep */
            h.stop_when_sleeping = 1;
            CHECK_EQ(call(&h, "main"), SEVM_OK);
            CHECK_EQ(SEVM_GetExitCode(h.cpu), 77);
            check_notes(&h, "");
        }
        close_host(&h);
    }
}

static void without_clock(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "main");
    op_u32(&m, SEVM_OP_SYSCALLT, RESULT, 0, 0, 5u | 3u << 16);
    note_result(&m);
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    op(&m, SEVM_OP_MOV, RESULT, 0, 0, 0, 0);
    op_set(&m, 1, 10);
    sys(&m, 6, 0x42, 2);
    note_result(&m);
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    check_notes(&h, "0 -38");
    close_host(&h);
}

static void errors_and_values(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "a"); /* values of threads are separate */
    on2(&m, 0x51, 5, 20);
    load(&m, 0, 21);
    sys(&m, 0x100, 1, 1);
    on(&m, 0x12, 2);
    note_result(&m);
    on(&m, 0x14, 2);
    note_result(&m);
    ret(&m, 0);
    begin(&m, "main");
    op_set(&m, 0, 0);
    sys(&m, 6, 0x10, 1);
    store(&m, 2, RESULT);
    sys(&m, 6, 0x50, 0);
    store(&m, 5, RESULT);
    on2(&m, 0x52, 5, 2);
    note_result(&m); /* 0 */
    on2(&m, 0x51, 5, 20);
    load(&m, 0, 21);
    sys(&m, 0x100, 1, 1); /* the handle of the mutex, 2 */
    on(&m, 0x11, 2);
    note_result(&m); /* 0 */
    on(&m, 0x11, 2);
    note_result(&m); /* EDEADLK */
    on(&m, 0x15, 2);
    note_result(&m); /* EBUSY */
    start(&m, 10, 0);
    on(&m, 0x03, 0);
    note_result(&m); /* detach: 0 */
    join(&m, 0);
    note_result(&m); /* EINVAL */
    sys(&m, 6, 5, 0);
    on(&m, 0x14, 2);
    note_result(&m);
    on(&m, 0x15, 2);
    note_result(&m); /* destroyed */
    on(&m, 0x11, 2);
    note_result(&m); /* EINVAL */
    on(&m, 0x53, 5);
    note_result(&m);
    on2(&m, 0x52, 5, 2);
    note_result(&m); /* EINVAL */
    ret(&m, 0);
    open_host(&h, &m, 0, 0);
    set_word(&h, 20, h.shared + 21 * 8);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    check_notes(&h, "0 2 0 -35 -16 0 -22 0 -16 -1 0 0 -22 0 -22");
    close_host(&h);
}

/* Readers together, a writer alone, and nobody waits for ever. */
static void rwlocks(void)
{
    uint32_t slice;
    for (slice = 1; slice < 9; slice++) {
        Mod m = { 0 };
        Host h;
        uint32_t at;
        begin(&m, "a");
        at = loop_start(&m, 20);
        on(&m, 0x32, 2);
        load(&m, 5, 3);
        add(&m, 5, 1);
        store(&m, 3, 5);
        store(&m, 4, 5);
        on(&m, 0x33, 2);
        loop_end(&m, at);
        ret(&m, 0);
        begin(&m, "b"); /* sees both words the same */
        at = loop_start(&m, 20);
        on(&m, 0x31, 2);
        load(&m, 5, 3);
        load(&m, 6, 4);
        on(&m, 0x33, 2);
        op(&m, SEVM_OP_CMP, SEVM_CMP_EQ, SEVM_T_INT64, 5, 6, 5);
        op_u32(&m, SEVM_OP_JMP_IF, 5, 0, 0, 8 * 4);
        note(&m, 666);
        loop_end(&m, at);
        ret(&m, 0);
        begin(&m, "main");
        sys(&m, 6, 0x30, 0);
        store(&m, 2, RESULT);
        start(&m, 10, 0);
        start(&m, 11, 1);
        start(&m, 10, 12);
        start(&m, 11, 13);
        join(&m, 0);
        join(&m, 1);
        join(&m, 12);
        join(&m, 13);
        on(&m, 0x34, 2);
        note_result(&m);
        ret(&m, 0);
        open_host(&h, &m, slice, 0);
        CHECK_EQ(call(&h, "main"), SEVM_OK);
        check_notes(&h, "0");
        CHECK_EQ(word(&h, 3), 40);
        close_host(&h);
    }
}

static void nested_calls(void)
{
    Mod m = { 0 };
    Host h;
    begin(&m, "a");
    sys(&m, 6, 5, 0); /* nothing happens */
    on(&m, 0x11, 2);  /* free */
    on(&m, 0x14, 2);
    on(&m, 0x41, 3);  /* would wait */
    ret(&m, 0);
    begin(&m, "b");
    on(&m, 0x43, 3);
    ret(&m, 6);
    begin(&m, "main");
    op_set(&m, 0, 0);
    sys(&m, 6, 0x10, 1);
    store(&m, 2, RESULT);
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    store(&m, 3, RESULT);
    load(&m, 0, 10);
    op(&m, SEVM_OP_MOV, SHARED, 1, 0, 0, 0);
    sys(&m, 0x100, 2, 2);
    ret(&m, 0);
    begin(&m, "other"); /* on its own CPU, "main2" waits in a way that threads can end */
    op_set(&m, 0, 0);
    sys(&m, 6, 0x40, 1);
    store(&m, 3, RESULT);
    start(&m, 11, 0);
    load(&m, 0, 12);
    op(&m, SEVM_OP_MOV, SHARED, 1, 0, 0, 0);
    sys(&m, 0x100, 4, 2);
    note_result(&m);
    join(&m, 0);
    note_result(&m);
    ret(&m, 0);
    begin(&m, "waits");
    on(&m, 0x41, 3);
    ret(&m, 4);
    open_host(&h, &m, 0, 0);
    CHECK_EQ(call(&h, "main"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(h.cpu), "cannot wait inside of a call") != NULL);
    {
        uint64_t p;
        CHECK_EQ(SEVM_FindSymbol(h.vm, "waits", &p), SEVM_OK);
        set_word(&h, 12, p);
    }
    CHECK_EQ(call(&h, "other"), SEVM_OK);
    check_notes(&h, "4 0");
    close_host(&h);
}

static void limits(void)
{
    Mod m = { 0 };
    Host h;
    uint32_t at;
    begin(&m, "a");
    at = (uint32_t)m.code.n;
    load(&m, 5, 3);
    add(&m, 5, 1);
    store(&m, 3, 5);
    op_u32(&m, SEVM_OP_JMP, 0, 0, 0, at - (uint32_t)m.code.n);
    begin(&m, "main");
    at = loop_start(&m, 9);
    start(&m, 10, 0);
    loop_end(&m, at);
    load(&m, 0, 0);
    sys(&m, 0x100, 1, 1);
    load(&m, 0, 10);
    op_set(&m, 1, 0);
    op_set(&m, 2, (uint64_t)1 << 40);
    sys(&m, 6, 1, 3);
    note_result(&m);
    ret(&m, 0);
    begin(&m, "fine");
    sys(&m, 6, 5, 0);
    ret(&m, 0);
    open_host(&h, &m, 100, 0);
    CHECK_EQ(call(&h, "main"), SEVM_OK);
    check_notes(&h, "-11 -22");
    /* The threads go on while the host calls something else. */
    {
        int64_t before = word(&h, 3);
        CHECK_EQ(call(&h, "fine"), SEVM_OK);
        CHECK(word(&h, 3) > before);
    }
    close_host(&h); /* with 8 threads that never end */
}

/* Every allocation fails once. */
static void out_of_memory(void)
{
    long fail_at;
    for (fail_at = 1; fail_at < 200; fail_at++) {
        Mod m = { 0 };
        Host h = { 0 };
        SEVM_Config c = { 0 };
        SEVM_ThreadConfig t = { 0 };
        SEVM_Status s;
        begin(&m, "a");
        op_set(&m, 0, 1);
        sys(&m, 6, 0x40, 1);
        sys(&m, 6, 0x50, 0);
        op(&m, SEVM_OP_MOV, RESULT, 0, 0, 0, 0);
        sys(&m, 6, 0x52, 2);
        ret(&m, 0);
        begin(&m, "main");
        op_u32(&m, SEVM_OP_LOAD_SYM, 0, 0, 0, 0);
        op_set(&m, 2, 0);
        sys(&m, 6, 1, 3);
        op(&m, SEVM_OP_MOV, RESULT, 0, 0, 0, 0);
        op_set(&m, 1, 0);
        sys(&m, 6, 2, 2);
        ret(&m, 0);
        m.name = "guest";
        h.fail_at = fail_at;
        c.struct_size = sizeof c;
        c.user = &h;
        c.alloc = host_alloc;
        c.free = host_free;
        t.struct_size = sizeof t;
        s = SEVM_CreateVMEx(&c, &h.vm);
        if (s == SEVM_OK) {
            s = SEVM_EnableEmulatedThreads(h.vm, &t);
            if (s == SEVM_OK)
                s = mod_load(h.vm, &m, NULL);
            if (s == SEVM_OK)
                s = SEVM_PrepareCall(h.vm, &h.cpu);
            if (s == SEVM_OK)
                s = SEVM_Call(h.cpu, "main");
            CHECK(s == SEVM_OK || s == SEVM_ERR_OUT_OF_MEMORY);
            SEVM_DestroyVM(h.vm);
        }
        mod_free(&m);
        if (h.allocations < fail_at)
            break;
    }
    CHECK(fail_at > 10 && fail_at < 200);
}

static void wrong_use(void)
{
    SEVM* vm;
    SEVM_ThreadConfig c = { 0 };
    CHECK_EQ(SEVM_EnableEmulatedThreads(NULL, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_RunThreads(NULL, 0), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(SEVM_RunThreads(vm, 0), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_EnableEmulatedThreads(vm, &c), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_EnableEmulatedThreads(vm, NULL), SEVM_OK);
    CHECK_EQ(SEVM_RunThreads(vm, 0), SEVM_HALTED);
    CHECK_EQ(SEVM_GetThreadId(NULL), 0);
    SEVM_DestroyVM(vm);
}

int main(void)
{
    RUN(turns);
    RUN(mutexes);
    RUN(conditions);
    RUN(deadlock);
    RUN(trap_in_thread);
    RUN(ends);
    RUN(rounds);
    RUN(waiting_for_time);
    RUN(without_clock);
    RUN(errors_and_values);
    RUN(rwlocks);
    RUN(nested_calls);
    RUN(limits);
    RUN(out_of_memory);
    RUN(wrong_use);
    return TEST_RESULT();
}
