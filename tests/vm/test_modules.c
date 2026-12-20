#include "sevm_build.h"
#include "sevm_test.h"

/* A resolver that serves modules built in memory, as an embedder would. */
typedef struct {
    const char* name;
    Buf bytes;
    int requests, releases;
} Entry;
static Entry store[8];
static int store_count;

static void on_release(void* user, const void* bytes, size_t n)
{
    int i;
    (void)user;
    (void)n;
    for (i = 0; i < store_count; i++)
        if (store[i].bytes.p == bytes)
            store[i].releases++;
}

static SEVM_Status resolve(void* user, const char* name, const void** bytes, size_t* n,
                           SEVM_ReleaseModuleFunc* release)
{
    int i;
    (void)user;
    for (i = 0; i < store_count; i++)
        if (!strcmp(store[i].name, name)) {
            store[i].requests++;
            *bytes = store[i].bytes.p;
            *n = store[i].bytes.n;
            *release = on_release;
            return SEVM_OK;
        }
    return SEVM_ERR_UNRESOLVED_SYMBOL;
}

static void put(Mod* m)
{
    store[store_count].name = m->name;
    store[store_count].bytes = mod_build(m);
    store[store_count].requests = store[store_count].releases = 0;
    store_count++;
    mod_free(m);
}

static void clear_store(void)
{
    while (store_count)
        buf_free(&store[--store_count].bytes);
}

/* run(x) = own counter + run(x) of both dependencies */
static void make(const char* name, const char* dep1, const char* dep2, uint32_t add)
{
    Mod m = { 0 };
    uint32_t f1 = 0, f2 = 0, g = 0;
    m.name = name;
    buf_int(&m.data, add, 4);
    mod_symbol(&m, "counter", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_EXPORT, SEVM_NO_INDEX, g, 4);
    if (dep1) {
        uint32_t lib = mod_symbol(&m, dep1, SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
        f1 = mod_symbol(&m, "run", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_IMPORT, lib, 0, 0);
    }
    if (dep2) {
        uint32_t lib = mod_symbol(&m, dep2, SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
        f2 = mod_symbol(&m, "run", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_IMPORT, lib, 0, 0);
    }
    mod_func(&m, "run");
    op_u32(&m, SEVM_OP_LOAD_SYM, 17, 0, 0, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT32, 17, 18, 0);
    if (dep1) {
        op_u32(&m, SEVM_OP_CALL_SYM, 1, 19, 0, f1);
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 18, 19, 18);
    }
    if (dep2) {
        op_u32(&m, SEVM_OP_CALL_SYM, 1, 19, 0, f2);
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 18, 19, 18);
    }
    op_ret(&m, 18);
    put(&m);
}

static SEVM_Status load_first(SEVM* vm)
{
    return SEVM_LoadModule(vm, store[0].bytes.p, store[0].bytes.n, NULL);
}

static void diamond(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    uint64_t a, d;
    make("a", "b", "c", 1);
    make("b", "d", NULL, 10);
    make("c", "d", NULL, 100);
    make("d", NULL, NULL, 1000);
    SEVM_CreateVM(&vm);
    SEVM_SetModuleResolverFunc(vm, resolve, NULL);
    CHECK_EQ(load_first(vm), SEVM_OK);
    CHECK_STR(SEVM_GetLastError(vm), "");
    CHECK_EQ(store[3].requests, 1);
    CHECK_EQ(store[3].releases, 1);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_Call(cpu, "a!run"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 2111);
    CHECK_EQ(SEVM_FindSymbol(vm, "a!run", &a), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(vm, "d!run", &d), SEVM_OK);
    CHECK_EQ(SEVM_PTR_SLOT(a), 0xFFFFFFFFu);
    CHECK_EQ(SEVM_PTR_SLOT(d), 0xFFFFFFF9u);
    CHECK_EQ(SEVM_FindSymbol(vm, "d!counter", &d), SEVM_OK);
    CHECK_EQ(SEVM_PTR_SLOT(d), 0xFFFFFFF8u);
    CHECK_EQ(SEVM_FindSymbol(vm, "x!run", &d), SEVM_ERR_UNRESOLVED_SYMBOL);
    SEVM_DestroyVM(vm);
    clear_store();
}

static void cycle(void)
{
    SEVM* vm;
    uint64_t p;
    make("a", "b", NULL, 1);
    make("b", "a", NULL, 2);
    SEVM_CreateVM(&vm);
    SEVM_SetModuleResolverFunc(vm, resolve, NULL);
    CHECK_EQ(load_first(vm), SEVM_OK);
    CHECK_EQ(store[0].requests, 0);
    CHECK_EQ(store[1].requests, 1);
    CHECK_EQ(SEVM_FindSymbol(vm, "b!run", &p), SEVM_OK);
    SEVM_DestroyVM(vm);
    clear_store();
}

static void failures_leave_no_trace(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    uint64_t p;
    make("a", "b", NULL, 1);
    make("b", "missing", NULL, 2);
    SEVM_CreateVM(&vm);
    SEVM_SetModuleResolverFunc(vm, resolve, NULL);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(load_first(vm), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_STR(SEVM_GetLastError(vm), "b: module 'missing' not found");
    CHECK_EQ(SEVM_FindSymbol(vm, "run", &p), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_EQ(SEVM_GetMemNextSlotID(cpu, 0), 0);
    clear_store();
    make("a", NULL, NULL, 5);
    CHECK_EQ(load_first(vm), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(vm, "run", &p), SEVM_OK);
    CHECK_EQ(SEVM_PTR_SLOT(p), 0xFFFFFFFFu); /* the ids were given back */
    SEVM_DestroyVM(vm);
    clear_store();

    make("a", "b", NULL, 1);
    make("b", NULL, NULL, 1);
    store[1].bytes.p[12] = 'z'; /* module b calls itself z */
    SEVM_CreateVM(&vm);
    CHECK_EQ(load_first(vm), SEVM_ERR_UNRESOLVED_SYMBOL); /* no resolver */
    SEVM_SetModuleResolverFunc(vm, resolve, NULL);
    CHECK_EQ(load_first(vm), SEVM_ERR_INVALID_BINARY);
    CHECK_EQ(store[1].releases, 1);
    SEVM_DestroyVM(vm);
    clear_store();
}

static void imported_globals(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint32_t lib, at;
    uint64_t counter;
    make("lib", NULL, NULL, 7);
    m.name = "user";
    lib = mod_symbol(&m, "lib", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    mod_symbol(&m, "counter", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_IMPORT, lib, 0, 0);
    mod_func(&m, "bump"); /* ++*table, where table is relocated to lib!counter */
    at = (uint32_t)m.data.n;
    buf_int(&m.data, 0, 8);
    mod_reloc(&m, at, 1, 0);
    mod_symbol(&m, "table", SEVM_SYM_GLOBAL, 0, SEVM_NO_INDEX, at, 8);
    op_u32(&m, SEVM_OP_LOAD_SYM, 1, 0, 0, 3);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_MEMPTR, 1, 1, 0);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT32, 1, 2, 0);
    op_set(&m, 3, 1);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT32, 2, 3, 2);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_INT32, 1, 2, 0);
    op_ret(&m, 2);
    SEVM_CreateVM(&vm);
    SEVM_SetModuleResolverFunc(vm, resolve, NULL);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    CHECK_EQ(SEVM_Call(cpu, "bump"), SEVM_OK);
    CHECK_EQ(SEVM_Call(cpu, "bump"), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(vm, "lib!counter", &counter), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValue_int32(cpu, counter), 9);
    SEVM_DestroyVM(vm);
    mod_free(&m);
    clear_store();
}

static SEVM_Status host_square(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                               uint8_t argc, uint64_t* ret, void* user)
{
    (void)cpu;
    (void)ns;
    (void)fn;
    CHECK_EQ(argc, 1);
    *ret = args[0] * args[0] + *(uint64_t*)user;
    return SEVM_OK;
}

static void natives(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint64_t offset = 1;
    uint32_t lib;
    m.name = "n";
    lib = mod_symbol(&m, "host", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    mod_symbol(&m, "square", SEVM_SYM_NATIVE, 0, lib, 0, 0);
    mod_func(&m, "main");
    op_u32(&m, SEVM_OP_CALL_SYM, 1, 3, 0, 1);
    op_ret(&m, 3);
    SEVM_CreateVM(&vm);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_ERR_UNRESOLVED_SYMBOL);
    CHECK_STR(SEVM_GetLastError(vm), "n: native function 'square' of 'host' not found");
    CHECK_EQ(SEVM_RegisterNative(vm, "host", "square", host_square, &offset), SEVM_OK);
    CHECK_EQ(SEVM_RegisterNative(vm, "host", "square", host_square, NULL),
             SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    SEVM_PrepareCall(vm, &cpu);
    SEVM_SetRegValue_int64(cpu, 0, 12);
    CHECK_EQ(SEVM_Call(cpu, "main"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 145);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

int main(void)
{
    RUN(diamond);
    RUN(cycle);
    RUN(failures_leave_no_trace);
    RUN(imported_globals);
    RUN(natives);
    return TEST_RESULT();
}
