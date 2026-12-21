/* Uses the functions of sevmgc as a host. Objects, layouts and frames are written into guest memory. */
#include "sevm_build.h"
#include "sevm_test.h"

static Buf module;

typedef struct {
    SEVM* vm;
    SEVMCpu* cpu;
} Gc;

static uint64_t call(SEVMCpu* cpu, const char* name, uint64_t a, uint64_t b)
{
    char full[64];
    SEVM_Status s;
    sprintf(full, "sevmgc!%s", name);
    SEVM_SetRegValue_uint64(cpu, 0, a);
    SEVM_SetRegValue_uint64(cpu, 1, b);
    s = SEVM_Call(cpu, full);
    if (s != SEVM_OK) {
        fprintf(stderr, "%s: %s: %s\n", name, SEVM_StatusName(s), SEVM_GetLastErrorCPU(cpu));
        CHECK_EQ(s, SEVM_OK);
    }
    return SEVM_GetRegValue_uint64(cpu, 0);
}

static uint64_t rd(Gc* g, uint64_t p) { return SEVM_GetMemValue_uint64(g->cpu, p); }
static void wr(Gc* g, uint64_t p, uint64_t v) { CHECK_EQ(SEVM_SetMemValue_uint64(g->cpu, p, v), SEVM_OK); }
static uint64_t alloc(Gc* g, uint64_t layout, uint64_t size) { return call(g->cpu, "gc_alloc", layout, size); }
static uint64_t objects(Gc* g) { return call(g->cpu, "gc_info", 2, 0); }
static void collect(Gc* g) { call(g->cpu, "gc_collect", 0, 0); }
static int alive(Gc* g, uint64_t p) { return SEVM_GetMemSize(g->cpu, p) != 0; }

static Gc start(size_t memory_limit)
{
    Gc g;
    SEVM_Config c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.memory_limit = memory_limit;
    CHECK_EQ(SEVM_CreateVMEx(&c, &g.vm), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(g.vm, module.p, module.n, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(g.vm, &g.cpu), SEVM_OK);
    return g;
}

enum { TAGGED = -2147483647 - 1 };

/* fixed offsets and offsets in an element, each list ends with -1 */
static uint64_t layout(Gc* g, uint32_t fixed_size, uint32_t stride, const int* fixed, const int* element)
{
    uint64_t p = SEVM_MAKE_PTR(SEVM_AllocMem(g->cpu, 128) >> 32, 0);
    uint32_t n = 0, m = 0;
    for (; fixed[n] != -1; n++)
        SEVM_SetMemValue_uint32(g->cpu, p + 16 + n * 4, (uint32_t)fixed[n]);
    for (; element[m] != -1; m++)
        SEVM_SetMemValue_uint32(g->cpu, p + 16 + (n + m) * 4, (uint32_t)element[m]);
    SEVM_SetMemValue_uint32(g->cpu, p, n);
    SEVM_SetMemValue_uint32(g->cpu, p + 4, m);
    SEVM_SetMemValue_uint32(g->cpu, p + 8, fixed_size);
    SEVM_SetMemValue_uint32(g->cpu, p + 12, stride);
    return p;
}

static const int none[] = { -1 }, zero[] = { 0, -1 }, pair[] = { 0, 8, -1 };

/* A block of the host with one word, which is a root. */
static uint64_t root(Gc* g)
{
    uint64_t p = SEVM_AllocMem(g->cpu, 8);
    call(g->cpu, "gc_add_roots", p, layout(g, 8, 0, zero, none));
    return p;
}

static void cycles_and_trees(void)
{
    Gc g = start(0);
    uint64_t node = layout(&g, 16, 0, pair, none), leaf = layout(&g, 0, 0, none, none), r = root(&g);
    uint64_t a = alloc(&g, node, 16), b = alloc(&g, node, 16), c = alloc(&g, leaf, 5);
    uint64_t lost1 = alloc(&g, node, 16), lost2 = alloc(&g, node, 16), lost3 = alloc(&g, leaf, 0);
    uint32_t slots;
    wr(&g, r, a);
    wr(&g, a, b);
    wr(&g, b, a);     /* a cycle that is used */
    wr(&g, b + 8, c + 3); /* a pointer into an object */
    wr(&g, lost1, lost2); /* a cycle that is not */
    wr(&g, lost2, lost1);
    wr(&g, lost2 + 8, c);
    CHECK_EQ(objects(&g), 6);
    CHECK_EQ(call(g.cpu, "gc_info", 1, 0), 16 * 4 + 5);
    slots = SEVM_GetMemSlotCount(g.cpu);
    collect(&g);
    CHECK_EQ(objects(&g), 3);
    CHECK_EQ(call(g.cpu, "gc_info", 1, 0), 16 * 2 + 5);
    CHECK_EQ(SEVM_GetMemSlotCount(g.cpu), slots - 3);
    CHECK(alive(&g, a) && alive(&g, b) && alive(&g, c));
    CHECK(!alive(&g, lost1) && !alive(&g, lost2) && !alive(&g, lost3));
    collect(&g); /* the marks are gone */
    CHECK_EQ(objects(&g), 3);
    wr(&g, r, 0);
    collect(&g);
    CHECK_EQ(objects(&g), 0);
    CHECK_EQ(call(g.cpu, "gc_info", 1, 0), 0);
    SEVM_DestroyVM(g.vm);
}

static void arrays_and_tagged_words(void)
{
    static const int second[] = { 4, -1 }, tagged[] = { TAGGED | 8, -1 };
    Gc g = start(0);
    uint64_t strings = layout(&g, 4, 8, none, zero), structs = layout(&g, 4, 12, none, second);
    uint64_t values = layout(&g, 16, 8, tagged, (const int[]){ TAGGED, -1 }), leaf = layout(&g, 0, 0, none, none);
    uint64_t r = root(&g), array = alloc(&g, strings, 4 + 100 * 8), item[8];
    int i;
    wr(&g, r, array);
    for (i = 0; i < 8; i++)
        item[i] = alloc(&g, leaf, 8);
    wr(&g, array + 4, item[0]);
    wr(&g, array + 4 + 99 * 8, item[1]);
    collect(&g);
    CHECK_EQ(objects(&g), 3);

    for (i = 0; i < 8; i++)
        item[i] = alloc(&g, leaf, 8);
    wr(&g, r, array = alloc(&g, structs, 4 + 2 * 12));
    wr(&g, array + 4 + 4, item[0]);
    wr(&g, array + 4 + 12 + 4, item[1]);
    collect(&g);
    CHECK_EQ(objects(&g), 3);
    CHECK(alive(&g, item[0]) && alive(&g, item[1]) && !alive(&g, item[2]));

    for (i = 0; i < 8; i++)
        item[i] = alloc(&g, leaf, 8);
    wr(&g, r, array = alloc(&g, values, 16 + 3 * 8));
    wr(&g, array + 0, item[0]);                                  /* not described */
    wr(&g, array + 8, UINT64_C(0xFFFC000000000000) | item[1] >> 32);
    wr(&g, array + 16, UINT64_C(0xFFFF000000000000) | item[2] >> 32);
    wr(&g, array + 24, UINT64_C(0xFFFB000000000000) | item[3] >> 32); /* no reference */
    wr(&g, array + 32, item[4]);                                 /* a number, for a tagged word */
    collect(&g);
    CHECK_EQ(objects(&g), 3);
    CHECK(alive(&g, item[1]) && alive(&g, item[2]));
    SEVM_DestroyVM(g.vm);
}

/* The collector must not touch blocks that are not its own, and must accept any pointer. */
static void other_memory(void)
{
    Gc g = start(0);
    uint64_t node = layout(&g, 16, 0, pair, none), r = root(&g), a = alloc(&g, node, 16);
    uint64_t own = SEVM_AllocMem(g.cpu, 8), kept = SEVM_AllocMem(g.cpu, 8);
    wr(&g, r, a);
    wr(&g, a, kept);
    wr(&g, a + 8, UINT64_C(0xFFFFFFFF00000010));
    collect(&g);
    CHECK_EQ(objects(&g), 1);
    CHECK(alive(&g, own) && alive(&g, kept));
    wr(&g, a, UINT64_C(0xFFFFFFFFFFFFFFFF));
    wr(&g, a + 8, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0));
    collect(&g);
    CHECK_EQ(objects(&g), 1);
    call(g.cpu, "gc_free", own, 0);
    CHECK(!alive(&g, own));
    call(g.cpu, "gc_free", a, 0);
    CHECK(!alive(&g, a));
    CHECK_EQ(objects(&g), 0);
    call(g.cpu, "gc_free", 0, 0);
    kept = call(g.cpu, "gc_realloc", kept, 100);
    CHECK_EQ(SEVM_GetMemSize(g.cpu, kept), 100);
    CHECK_EQ(call(g.cpu, "gc_info", 1, 0), 0);
    a = alloc(&g, node, 16);
    CHECK_EQ(call(g.cpu, "gc_realloc", a, 1000), a);
    CHECK_EQ(call(g.cpu, "gc_info", 1, 0), 1000);
    SEVM_DestroyVM(g.vm);
}

/* A list of a million objects needs no recursion, and memory ids are used again. */
static void long_list(void)
{
    Gc g = start(0);
    Mod m = { 0 };
    uint64_t node = layout(&g, 16, 0, pair, none), r = root(&g), p, i;
    uint32_t alloc_symbol, loop;
    enum { COUNT = 1000000 };
    m.name = "list";
    alloc_symbol = mod_symbol(&m, "sevmgc", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    alloc_symbol = mod_symbol(&m, "gc_alloc", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_IMPORT, alloc_symbol, 0, 0);
    mod_func(&m, "build"); /* layout, root, count: every object points to the one before */
    op(&m, SEVM_OP_MOV, 0, 16, 0, 0, 0);
    op(&m, SEVM_OP_MOV, 1, 17, 0, 0, 0);
    op(&m, SEVM_OP_MOV, 2, 18, 0, 0, 0);
    op_set(&m, 19, 1);
    loop = (uint32_t)m.code.n;
    op(&m, SEVM_OP_MOV, 16, 0, 0, 0, 0);
    op_set(&m, 1, 16);
    op_u32(&m, SEVM_OP_CALL_SYM, 2, 20, 0, alloc_symbol);
    op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT64, 17, 21, 0);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_UINT64, 20, 21, 8);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_UINT64, 17, 20, 0);
    op(&m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT64, 18, 19, 18);
    op_u32(&m, SEVM_OP_JMP_IF, 18, 0, 0, loop - (uint32_t)m.code.n);
    op_ret(&m, 0);
    CHECK_EQ(mod_load(g.vm, &m, NULL), SEVM_OK);
    SEVM_SetRegValue_uint64(g.cpu, 0, node);
    SEVM_SetRegValue_uint64(g.cpu, 1, r);
    SEVM_SetRegValue_uint64(g.cpu, 2, COUNT);
    CHECK_EQ(SEVM_Call(g.cpu, "build"), SEVM_OK);
    collect(&g);
    CHECK_EQ(objects(&g), COUNT);
    for (i = 0, p = rd(&g, r); p; p = rd(&g, p + 8))
        i++;
    CHECK_EQ(i, COUNT);
    wr(&g, r, 0);
    collect(&g);
    CHECK_EQ(objects(&g), 0);
    mod_free(&m);
    SEVM_DestroyVM(g.vm);
}

#define CELL SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0)

/* Two CPUs of one VM: each has a shadow stack, and a collection on one keeps the objects of the other. */
static void shadow_stacks(void)
{
    static const int words[] = { 8, 16, -1 };
    Gc g = start(0), h;
    uint64_t leaf = layout(&g, 0, 0, none, none), frame = layout(&g, 24, 0, words, none);
    uint64_t small = layout(&g, 8, 0, none, none), a, b, c, d, s, t;
    h.vm = g.vm;
    CHECK_EQ(SEVM_PrepareCall(g.vm, &h.cpu), SEVM_OK);
    call(g.cpu, "gc_attach", 0, 0);
    call(h.cpu, "gc_attach", 0, 0);
    s = rd(&g, CELL);
    t = rd(&h, CELL);
    CHECK(s != 0 && t != 0 && s != t);
    CHECK_EQ(rd(&g, s), s + 8);
    CHECK_EQ(SEVM_GetMemSize(g.cpu, s), 256 * 1024);
    call(g.cpu, "gc_attach", 0, 0);
    CHECK_EQ(rd(&g, CELL), s);

    a = alloc(&g, leaf, 1);
    b = alloc(&g, leaf, 1);
    c = alloc(&g, leaf, 1);
    d = alloc(&g, leaf, 1);
    wr(&g, s + 8, frame); /* first frame */
    wr(&g, s + 16, a);
    wr(&g, s + 24, 0);
    wr(&g, s + 32, small);
    wr(&g, s + 40, frame); /* third frame */
    wr(&g, s + 48, 0);
    wr(&g, s + 56, b);
    wr(&g, s, s + 64);
    wr(&g, s + 64, d); /* above the top */
    wr(&h, t + 8, frame);
    wr(&h, t + 16, c);
    wr(&h, t + 24, c);
    wr(&h, t, t + 32);
    collect(&g);
    CHECK_EQ(objects(&g), 3);
    CHECK(alive(&g, a) && alive(&g, b) && alive(&g, c));
    collect(&h);
    CHECK_EQ(objects(&g), 3);
    wr(&g, s, s + 40);
    collect(&h);
    CHECK_EQ(objects(&g), 2);
    call(g.cpu, "gc_reset", 0, 0);
    CHECK_EQ(rd(&g, s), s + 8);
    collect(&g);
    CHECK_EQ(objects(&g), 1);
    CHECK(alive(&g, c));
    call(h.cpu, "gc_detach", 0, 0);
    call(h.cpu, "gc_detach", 0, 0);
    CHECK_EQ(rd(&h, CELL), 0);
    CHECK(!alive(&g, t));
    SEVM_DestroyVM_CPU(h.cpu);
    collect(&g);
    CHECK_EQ(objects(&g), 0);
    call(g.cpu, "gc_detach", 0, 0);
    CHECK_EQ(call(g.cpu, "gc_configure", 1, 4096), 1);
    call(g.cpu, "gc_attach", 0, 0);
    CHECK_EQ(SEVM_GetMemSize(g.cpu, rd(&g, CELL)), 4096);
    SEVM_DestroyVM(g.vm);
}

static void handles(void)
{
    Gc g = start(0);
    uint64_t leaf = layout(&g, 0, 0, none, none), p[20], h[20];
    int i;
    for (i = 0; i < 20; i++) {
        p[i] = alloc(&g, leaf, 1);
        h[i] = call(g.cpu, "gc_handle_new", p[i], 0);
        CHECK(h[i] != 0);
    }
    collect(&g);
    CHECK_EQ(objects(&g), 20);
    for (i = 0; i < 20; i++)
        CHECK_EQ(call(g.cpu, "gc_handle_get", h[i], 0), p[i]);
    for (i = 0; i < 20; i += 2)
        call(g.cpu, "gc_handle_free", h[i], 0);
    collect(&g);
    CHECK_EQ(objects(&g), 10);
    CHECK(!alive(&g, p[0]) && alive(&g, p[1]));
    CHECK_EQ(call(g.cpu, "gc_handle_new", p[1], 0), h[18]); /* used again */
    CHECK_EQ(call(g.cpu, "gc_handle_new", p[1], 0), h[16]);
    CHECK_EQ(call(g.cpu, "gc_handle_get", h[3], 0), p[3]);
    SEVM_DestroyVM(g.vm);
}

static void limits(void)
{
    Gc g = start(1000000);
    uint64_t leaf = layout(&g, 0, 0, none, none), node = layout(&g, 16, 0, pair, none), r = root(&g), p, before;
    int i;
    /* far more than the limit, with collections only when memory is short */
    call(g.cpu, "gc_configure", 2, 1u << 30);
    for (i = 0; i < 1000; i++) {
        p = alloc(&g, leaf, 10000);
        CHECK(p != 0);
    }
    CHECK_EQ(alloc(&g, leaf, 2000000), 0);
    CHECK_EQ(alloc(&g, leaf, UINT64_C(0x100000000)), 0);
    CHECK_EQ(alloc(&g, leaf, UINT64_C(0xFFFFFFFFFFFFFFFF)), 0);
    /* everything is in use: null, and the objects stay */
    for (i = 0;; i++) {
        p = alloc(&g, node, 1000);
        if (!p)
            break;
        wr(&g, p, rd(&g, r));
        wr(&g, r, p);
    }
    CHECK(i > 500);
    CHECK_EQ(objects(&g), i);
    CHECK_EQ(alloc(&g, node, 1000), 0);
    CHECK_EQ(call(g.cpu, "gc_realloc", rd(&g, r), 500000), 0);
    CHECK_EQ(SEVM_GetMemSize(g.cpu, rd(&g, r)), 1000);
    CHECK_EQ(objects(&g), i);
    wr(&g, r, 0);
    CHECK(alloc(&g, leaf, 10000) != 0);
    SEVM_DestroyVM(g.vm);

    g = start(0);
    leaf = layout(&g, 0, 0, none, none);
    CHECK_EQ(call(g.cpu, "gc_configure", 99, 1), 0);
    alloc(&g, leaf, 1);
    before = call(g.cpu, "gc_info", 3, 0);
    for (i = 0; i < 100; i++)
        alloc(&g, leaf, 1000);
    CHECK_EQ(call(g.cpu, "gc_info", 3, 0), before); /* below the smallest heap */
    call(g.cpu, "gc_configure", 2, 10000);
    for (i = 0; i < 100; i++)
        alloc(&g, leaf, 1000);
    p = call(g.cpu, "gc_info", 3, 0) - before;
    CHECK(p >= 10 && p <= 14);
    call(g.cpu, "gc_configure", 4, 1);
    before = call(g.cpu, "gc_info", 3, 0);
    for (i = 0; i < 10; i++)
        alloc(&g, leaf, 1);
    CHECK_EQ(call(g.cpu, "gc_info", 3, 0), before + 10);
    CHECK_EQ(objects(&g), 1);
    SEVM_DestroyVM(g.vm);
}

int main(int argc, char** argv)
{
    char chunk[4096];
    size_t n;
    FILE* f;
    if (argc != 2 || !(f = fopen(argv[1], "rb")))
        return 2;
    while ((n = fread(chunk, 1, sizeof chunk, f)) > 0)
        buf_put(&module, chunk, n);
    fclose(f);
    RUN(cycles_and_trees);
    RUN(arrays_and_tagged_words);
    RUN(other_memory);
    RUN(long_list);
    RUN(shadow_stacks);
    RUN(handles);
    RUN(limits);
    buf_free(&module);
    return TEST_RESULT();
}
