/* libFuzzer target for the collector inside the VM, also built as a corpus replay test.
 * An input is a list of steps: calls of the collector on one of three CPUs, and writes to any
 * place in guest memory. So layouts, shadow stacks, static data and objects get wrong content
 * at any time. */
#include "sevm_build.h"

int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size);

enum { CPUS = 3, VALUES = 16, FUNCTIONS = SEVM_GC_INFO, MAX_STEPS = 400 };

/* Real allocations that notice leaks. */
static size_t blocks;
static void* counted_alloc(void* user, size_t n)
{
    void* p = malloc(n);
    (void)user;
    blocks += p != NULL;
    return p;
}
static void counted_free(void* user, void* p)
{
    (void)user;
    blocks--;
    free(p);
}

typedef struct {
    const uint8_t *p, *end;
    uint64_t values[VALUES]; /* results of calls, which later steps use; the last: a shadow stack */
    uint32_t next;
} Input;

static uint8_t byte(Input* in)
{
    return in->p < in->end ? *in->p++ : 0;
}

static uint64_t value(Input* in)
{
    static const uint64_t edges[] = {
        0, 1, 7, 8, 16, 24, 40, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, UINT64_C(0x100000000),
        UINT64_C(0xFFFC000000000000), UINT64_C(0xFFFFFFFFFFFFFFFF), UINT64_C(0x800000000000),
        UINT64_C(0x100000001), 1000
    };
    uint8_t b = byte(in);
    uint64_t v = in->values[b % VALUES];
    switch (b >> 5) {
    case 0: case 1: case 2: return v;
    case 3: return v + byte(in);
    case 4: return UINT64_C(0xFFFC000000000000) | v >> 32; /* a tagged word */
    case 5: return edges[b % (sizeof edges / sizeof *edges)];
    case 6: return (uint64_t)byte(in) << (b & 31);
    default: v = byte(in); return v | (uint64_t)byte(in) << 8 | (uint64_t)byte(in) << 32;
    }
}

static void remember(Input* in, uint64_t v)
{
    in->values[in->next++ % (VALUES - 1)] = v;
}

int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size)
{
    static const uint32_t layouts[][6] = {
        { 2, 0, 16, 0, 0, 8 }, { 0, 0, 0, 0, 0, 0 }, { 0, 1, 4, 8, 0, 0 }, { 1, 1, 8, 16, 0, 0x80000008 }, { 2, 0, 24, 0, 8, 16 }
    };
    SEVM* vm;
    SEVMCpu* cpus[CPUS];
    SEVM_Config c;
    uint64_t functions[FUNCTIONS + 1];
    Input in;
    Mod m = { 0 };
    int i, j, step;
    memset(&c, 0, sizeof c);
    memset(&in, 0, sizeof in);
    c.struct_size = sizeof c;
    c.alloc = counted_alloc;
    c.free = counted_free;
    c.memory_limit = 200000; /* keeps every collection short */
    if (SEVM_CreateVMEx(&c, &vm) != SEVM_OK || SEVM_EnableGC(vm) != SEVM_OK)
        abort();
    m.name = "f";
    for (i = 1; i <= FUNCTIONS; i++) {
        static const int arguments[] = { 0, 2, 2, 1, 0, 0, 0, 0, 2, 1, 1, 1, 2, 1 };
        char name[8];
        sprintf(name, "f%d", i);
        mod_func(&m, name);
        op_sys(&m, arguments[i], 0, SEVM_GC_NAMESPACE, i);
        op_ret(&m, 0);
    }
    if (mod_load(vm, &m, NULL) != SEVM_OK)
        abort();
    for (i = 1; i <= FUNCTIONS; i++) {
        char name[8];
        sprintf(name, "f%d", i);
        SEVM_FindSymbol(vm, name, &functions[i]);
    }
    for (i = 0; i < CPUS; i++)
        if (SEVM_PrepareCallEx(vm, 64, &cpus[i]) != SEVM_OK)
            abort();
    for (i = 0; i < (int)(sizeof layouts / sizeof *layouts); i++) {
        uint64_t p = SEVM_AllocMem(cpus[0], 24);
        for (j = 0; j < 6; j++)
            SEVM_SetMemValue_uint32(cpus[0], p + (uint64_t)j * 4, layouts[i][j]);
        remember(&in, p);
    }
    SEVM_SetRegValue_uint64(cpus[0], 0, 1); /* shadow stacks that fit into the limit */
    SEVM_SetRegValue_uint64(cpus[0], 1, 512);
    if (SEVM_CallPtr(cpus[0], functions[SEVM_GC_CONFIGURE]) != SEVM_OK)
        abort();
    in.p = data;
    in.end = data + size;
    for (step = 0; step < MAX_STEPS && in.p < in.end; step++) {
        uint8_t what = byte(&in);
        SEVMCpu* cpu = cpus[(what >> 5) % CPUS];
        uint64_t a = 0, b = 0;
        what &= 31;
        if (what == SEVM_GC_COLLECT || what == SEVM_GC_ATTACH || what == SEVM_GC_DETACH || what == SEVM_GC_RESET)
            ;
        else {
            a = value(&in);
            if (what != SEVM_GC_FREE && what != SEVM_GC_INFO && !(what >= SEVM_GC_HANDLE_NEW && what <= SEVM_GC_HANDLE_FREE))
                b = value(&in);
        }
        if (what >= 1 && what <= FUNCTIONS) {
            SEVM_SetRegValue_uint64(cpu, 0, a);
            SEVM_SetRegValue_uint64(cpu, 1, b);
            if (SEVM_CallPtr(cpu, functions[what]) == SEVM_OK &&
                (what <= SEVM_GC_REALLOC || what == SEVM_GC_HANDLE_NEW || what == SEVM_GC_HANDLE_GET))
                remember(&in, SEVM_GetRegValue_uint64(cpu, 0));
            if (what == SEVM_GC_ATTACH && in.values[VALUES - 1] == 0) /* never overwritten */
                in.values[VALUES - 1] = SEVM_GetMemValue_uint64(cpu, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0));
        } else if (what == FUNCTIONS + 1) { /* a part of a collection; now and then, allocations do it too */
            int32_t active;
            if (b % 4 == 0)
                SEVM_ConfigureGC(vm, SEVM_GC_WORK, b / 4 % 16);
            if (b % 4 == 1)
                SEVM_ConfigureGC(vm, SEVM_GC_MINIMUM, 1);
            SEVM_StepGC(cpu, a % 64, &active);
        } else if (what < 20) {
            SEVM_SetMemValue_uint32(cpu, a, (uint32_t)b);
        } else if (what < 28) {
            SEVM_SetMemValue_uint64(cpu, a, b);
        } else if (what == 28) {
            remember(&in, SEVM_AllocMem(cpu, (uint32_t)a % 5000));
        } else if (what == 29) {
            SEVM_FreeMem(cpu, a);
        } else if (what == 30) {
            remember(&in, SEVM_GetMemValue_uint64(cpu, a)); /* such as the address of the shadow stack */
        } else {
            i = (int)(a % CPUS);
            SEVM_DestroyVM_CPU(cpus[i]);
            if (SEVM_PrepareCallEx(vm, b & 1 ? 0 : 64, &cpus[i]) != SEVM_OK)
                abort();
        }
    }
    SEVM_DestroyVM(vm);
    mod_free(&m);
    if (blocks)
        abort(); /* leak */
    return 0;
}

#ifdef SEVM_FUZZ_REPLAY
#include "fuzz_replay.h"
#endif
