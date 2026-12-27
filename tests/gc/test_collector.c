/* Uses the garbage collector through a module that has nothing but its syscalls. Objects, layouts and
 * frames are written into guest memory. */
#include "sevm_build.h"
#include "sevm_test.h"
#include "sevm_threads.h"

static Buf module;

typedef struct {
    SEVM* vm;
    SEVMCpu* cpu;
} Gc;

static uint64_t call(SEVMCpu* cpu, const char* name, uint64_t a, uint64_t b)
{
    char full[64];
    SEVM_Status s;
    sprintf(full, "gc!%s", name);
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

/* 0 if there is nothing more to do. */
static int step(Gc* g, uint64_t work)
{
    int32_t active = -1;
    CHECK_EQ(SEVM_StepGC(g->cpu, work, &active), SEVM_OK);
    return active;
}

static Gc start(size_t memory_limit)
{
    Gc g;
    SEVM_Config c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.memory_limit = memory_limit;
    CHECK_EQ(SEVM_CreateVMEx(&c, &g.vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableGC(g.vm), SEVM_OK);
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
    alloc_symbol = mod_symbol(&m, "gc", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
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

/* ---- Guests that break the rules ---- */

/* Expects a trap whose message contains `text`. The CPU can be used again. */
static void traps(SEVMCpu* cpu, const char* name, uint64_t a, uint64_t b, const char* text)
{
    char full[64];
    sprintf(full, "gc!%s", name);
    SEVM_SetRegValue_uint64(cpu, 0, a);
    SEVM_SetRegValue_uint64(cpu, 1, b);
    CHECK(SEVM_Call(cpu, full) > SEVM_HALTED);
    if (!strstr(SEVM_GetLastErrorCPU(cpu), text)) {
        fprintf(stderr, "%s: '%s' instead of '%s'\n", name, SEVM_GetLastErrorCPU(cpu), text);
        CHECK(0);
    }
}

static void bad_layouts(void)
{
    static const struct {
        uint32_t fixed, repeat, fixed_size, stride, entry, size;
        const char* problem; /* NULL: fine */
    } cases[] = {
        { 1, 0, 8, 0, 0, 8, NULL },
        { 1, 0, 8, 0, 1, 8, "does not fit" },
        { 1, 0, 8, 0, 0, 7, "does not fit" },
        { 1, 0, 8, 0, 0, 0, "does not fit" },
        { 1, 0, 8, 0, 0x7FFFFFFF, 8, "does not fit" },
        { 1, 0, 8, 0, 0xFFFFFFFF, 8, "does not fit" },
        { 0, 1, 0, 8, 0, 80, NULL },
        { 0, 1, 0, 8, 8, 80, "does not fit" },
        { 0, 1, 0, 1, 0, 80, "does not fit" },
        { 0, 1, 0xFFFFFFFF, 0xFFFFFFFF, 0, 80, NULL }, /* no element */
        { 0, 1, 100, 8, 0, 80, NULL },
        { 0, 1, 0, 0, 0, 80, "invalid layout" },
        { 0, 2, 0, 1, 0, 80, "invalid layout" },
        { 28, 0, 8, 0, 0, 80, NULL }, /* as many entries as the block has */
        { 28, 0, 8, 0, 0, 20, "does not fit" }, /* more than bytes */
        { 29, 0, 8, 0, 0, 80, "invalid layout" },
        { 0xFFFFFFFF, 0, 8, 0, 0, 80, "invalid layout" },
        { 0xFFFFFFFF, 0xFFFFFFFF, 8, 0xFFFFFFFF, 0, 80, "invalid layout" },
        { 1, 0xFFFFFFFF, 8, 0xFFFFFFFF, 0, 80, "invalid layout" }
    };
    size_t i;
    for (i = 0; i < sizeof cases / sizeof *cases; i++) {
        Gc g = start(0);
        uint64_t node = layout(&g, 16, 0, pair, none), l = layout(&g, 0, 0, none, none), r = root(&g), a, lost;
        a = alloc(&g, l, cases[i].size);
        lost = alloc(&g, node, 16);
        wr(&g, r, a);
        SEVM_SetMemValue_uint32(g.cpu, l, cases[i].fixed); /* after the allocation */
        SEVM_SetMemValue_uint32(g.cpu, l + 4, cases[i].repeat);
        SEVM_SetMemValue_uint32(g.cpu, l + 8, cases[i].fixed_size);
        SEVM_SetMemValue_uint32(g.cpu, l + 12, cases[i].stride);
        SEVM_SetMemValue_uint32(g.cpu, l + 16, cases[i].entry);
        if (!cases[i].problem) {
            collect(&g);
            CHECK(objects(&g) == 1 && !alive(&g, lost));
        } else {
            traps(g.cpu, "gc_collect", 0, 0, cases[i].problem);
            CHECK_EQ(objects(&g), 2); /* nothing was released */
            if (!strcmp(cases[i].problem, "invalid layout"))
                traps(g.cpu, "gc_alloc", l, 8, "invalid layout");
            SEVM_SetMemValue_uint32(g.cpu, l, 0);
            SEVM_SetMemValue_uint32(g.cpu, l + 4, 0);
            collect(&g); /* works again */
            CHECK(objects(&g) == 1 && !alive(&g, lost));
        }
        SEVM_DestroyVM(g.vm);
    }
}

static void bad_addresses(void)
{
    Gc g = start(0);
    uint64_t leaf = layout(&g, 0, 0, none, none), node = layout(&g, 16, 0, pair, none), r, a;
    traps(g.cpu, "gc_alloc", 0, 8, "invalid layout");
    traps(g.cpu, "gc_alloc", CELL, 8, "invalid layout");
    traps(g.cpu, "gc_alloc", UINT64_C(0xFFFFFFFFFFFFFFFF), 8, "invalid layout");
    traps(g.cpu, "gc_alloc", leaf + 113, 8, "invalid layout");
    CHECK(alloc(&g, leaf + 112, 8) != 0); /* zeros at the end of the block */
    a = alloc(&g, node, 16);
    traps(g.cpu, "gc_free", a + 8, 0, "not a block");
    traps(g.cpu, "gc_free", CELL, 0, "not a block");
    traps(g.cpu, "gc_realloc", a + 8, 32, "not a block");
    CHECK_EQ(objects(&g), 2);
    r = root(&g);
    wr(&g, r, a);
    CHECK_EQ(SEVM_FreeMem(g.cpu, node), SEVM_OK); /* a layout that is in use */
    traps(g.cpu, "gc_collect", 0, 0, "invalid layout");
    CHECK_EQ(SEVM_FreeMem(g.cpu, a), SEVM_OK); /* as the FREE instruction does */
    CHECK_EQ(objects(&g), 1);
    collect(&g);
    CHECK_EQ(objects(&g), 0);
    CHECK_EQ(SEVM_FreeMem(g.cpu, r), SEVM_OK);
    traps(g.cpu, "gc_collect", 0, 0, "static data is gone");
    SEVM_DestroyVM(g.vm);
}

static void bad_shadow_stacks(void)
{
    static const int words[] = { 8, 16, -1 }, outside[] = { 17, -1 };
    Gc g = start(0), h;
    uint64_t frame = layout(&g, 24, 0, words, none), empty = layout(&g, 0, 0, none, none);
    uint64_t short_frame = layout(&g, 4, 0, none, none), wide = layout(&g, 24, 0, outside, none), s;
    const uint64_t frames[] = { 0, empty, short_frame, wide, UINT64_C(0xFFFFFFFFFFFFFFF8) };
    size_t i;
    call(g.cpu, "gc_attach", 0, 0);
    s = rd(&g, CELL);
    {
        const uint64_t tops[] = { 0, s, s + 7, s + 256 * 1024 + 1, SEVM_MAKE_PTR(0xFFFFFFFF, 8), frame + 8, UINT64_MAX };
        for (i = 0; i < sizeof tops / sizeof *tops; i++) {
            wr(&g, s, tops[i]);
            traps(g.cpu, "gc_collect", 0, 0, "invalid top");
        }
    }
    wr(&g, s, s + 32);
    for (i = 0; i < sizeof frames / sizeof *frames; i++) {
        wr(&g, s + 8, frames[i]);
        traps(g.cpu, "gc_collect", 0, 0, "invalid frame");
    }
    wr(&g, s + 8, frame);
    collect(&g);
    wr(&g, s, s + 31); /* the frame ends above the top */
    traps(g.cpu, "gc_collect", 0, 0, "invalid frame");
    wr(&g, s, s + 33); /* no room for another frame */
    traps(g.cpu, "gc_collect", 0, 0, "invalid frame");
    call(g.cpu, "gc_reset", 0, 0);
    collect(&g);
    wr(&g, CELL, 0); /* the VM knows the stack */
    call(g.cpu, "gc_attach", 0, 0);
    CHECK_EQ(rd(&g, CELL), s);

    /* a CPU that a host destroys takes its shadow stack along */
    h.vm = g.vm;
    CHECK_EQ(SEVM_PrepareCall(g.vm, &h.cpu), SEVM_OK);
    call(h.cpu, "gc_attach", 0, 0);
    s = rd(&h, CELL);
    SEVM_DestroyVM_CPU(h.cpu);
    CHECK(!alive(&g, s));
    collect(&g);
    CHECK_EQ(SEVM_CreateVM_CPU(g.vm, &h.cpu), SEVM_OK);
    traps(h.cpu, "gc_attach", 0, 0, "no stack");
    call(h.cpu, "gc_reset", 0, 0);
    call(h.cpu, "gc_detach", 0, 0);
    SEVM_DestroyVM_CPU(h.cpu);

    s = rd(&g, CELL);
    CHECK_EQ(SEVM_FreeMem(g.cpu, s), SEVM_OK);
    traps(g.cpu, "gc_collect", 0, 0, "shadow stack is gone");
    call(g.cpu, "gc_reset", 0, 0);
    traps(g.cpu, "gc_detach", 0, 0, "not a block");
    collect(&g);
    call(g.cpu, "gc_attach", 0, 0);
    CHECK(rd(&g, CELL) != 0);
    SEVM_DestroyVM(g.vm);
}

static void bad_handles(void)
{
    Gc g = start(0);
    uint64_t h = call(g.cpu, "gc_handle_new", 5, 0), k;
    const uint64_t wrong[] = { 0, 2, UINT64_C(0x100000001), UINT64_MAX };
    size_t i;
    CHECK_EQ(h, 1);
    for (i = 0; i < sizeof wrong / sizeof *wrong; i++) {
        traps(g.cpu, "gc_handle_get", wrong[i], 0, "not a handle");
        traps(g.cpu, "gc_handle_free", wrong[i], 0, "not a handle");
    }
    call(g.cpu, "gc_handle_free", h, 0);
    traps(g.cpu, "gc_handle_free", h, 0, "not a handle");
    traps(g.cpu, "gc_handle_get", h, 0, "not a handle");
    CHECK_EQ(call(g.cpu, "gc_handle_new", 7, 0), h);
    k = call(g.cpu, "gc_handle_new", 9, 0);
    CHECK(k != h);
    CHECK_EQ(call(g.cpu, "gc_handle_get", h, 0), 7);
    call(g.cpu, "gc_configure", 3, UINT64_MAX); /* no overflow */
    alloc(&g, layout(&g, 0, 0, none, none), 1000);
    collect(&g);
    SEVM_DestroyVM(g.vm);

    /* The lists of the collector count as memory of the guest. */
    g = start(300000);
    for (i = 0; i < 100000; i++) {
        SEVM_SetRegValue_uint64(g.cpu, 0, 0);
        if (SEVM_Call(g.cpu, "gc!gc_handle_new") != SEVM_OK)
            break;
    }
    CHECK(i > 1000 && i < 300000 / 16);
    CHECK(strstr(SEVM_GetLastErrorCPU(g.cpu), "out of memory") != NULL);
    CHECK_EQ(SEVM_AllocMem(g.cpu, 200000), 0);
    SEVM_DestroyVM(g.vm);
}

static void wrong_calls(void)
{
    Gc g = start(0);
    Mod m = { 0 };
    m.name = "wrong";
    mod_func(&m, "few");
    op_sys(&m, 1, 0, SEVM_GC_NAMESPACE, SEVM_GC_ALLOC);
    op_ret(&m, 0);
    mod_func(&m, "unknown");
    op_sys(&m, 0, 0, SEVM_GC_NAMESPACE, SEVM_GC_INFO + 1);
    op_ret(&m, 0);
    CHECK_EQ(mod_load(g.vm, &m, NULL), SEVM_OK);
    CHECK_EQ(SEVM_Call(g.cpu, "few"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(g.cpu), "needs 2 arguments") != NULL);
    CHECK_EQ(SEVM_Call(g.cpu, "unknown"), SEVM_ERR_TRAP);
    CHECK_EQ(SEVM_EnableGC(NULL), SEVM_ERR_INVALID_ARGUMENT);
    mod_free(&m);
    SEVM_DestroyVM(g.vm);
}

/* Yields, or calls the function whose address is in `user` while the caller waits. */
static SEVM_Status host_wait(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                             uint64_t* ret, void* user)
{
    uint64_t function = *(const uint64_t*)user;
    (void)ns; (void)fn; (void)args; (void)argc;
    return function ? SEVM_CallNested(cpu, function, NULL, 0, ret) : SEVM_YIELDED;
}

/* Objects that only a register refers to. */
static void registers(void)
{
    /* The function changes the reference to `p + add | or`, after a shift to the right. */
    static const struct {
        uint64_t shift, add, or_;
        int survives;
    } ways[] = {
        { 0, 0, 0, 1 },
        { 0, 7, 0, 1 },                              /* into the object */
        { 32, 0, UINT64_C(0xFFFC000000000000), 1 },  /* a tagged word */
        { 32, 0, UINT64_C(0xFFFF123400000000), 1 },
        { 32, 0, 0, 0 },                             /* a number */
        { 32, 0, UINT64_C(0xFFFFFFFE00000000), 0 },  /* an address in a module */
        { 32, 0, UINT64_C(0xFFFB000000000000), 0 }
    };
    Gc g = start(0), h;
    Mod m = { 0 };
    uint64_t node = layout(&g, 16, 0, pair, none), r = root(&g), p;
    uint32_t library, alloc_symbol, collect_symbol;
    size_t i;
    uint64_t nested = 0, collect_address;
    int way;
    CHECK_EQ(SEVM_SetSyscall(g.vm, 0x100, 1, host_wait, &nested), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(g.vm, "gc!gc_collect", &collect_address), SEVM_OK);
    m.name = "holder";
    library = mod_symbol(&m, "gc", SEVM_SYM_LIBRARY, 0, SEVM_NO_INDEX, 0, 0);
    alloc_symbol = mod_symbol(&m, "gc_alloc", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_IMPORT, library, 0, 0);
    collect_symbol = mod_symbol(&m, "gc_collect", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_IMPORT, library, 0, 0);
    mod_func(&m, "hold"); /* layout, shift, add, or, whether to call the host, root: writes the number of the object to the root */
    for (i = 1; i < 6; i++)
        op(&m, SEVM_OP_MOV, (int)i, 40 + (int)i, 0, 0, 0);
    op_set(&m, 1, 16);
    op_u32(&m, SEVM_OP_CALL_SYM, 2, 20, 0, alloc_symbol);
    op_set(&m, 0, 0);
    op_set(&m, 30, UINT64_C(0xFFFFFFFFFFFFFFF0)); /* numbers that are no reference */
    op_set(&m, 31, UINT64_C(0x3FF0000000000000));
    op_set(&m, 32, UINT64_C(0x100000008));
    op_set(&m, 21, 32); /* the root gets the memory id, which is no reference */
    op(&m, SEVM_OP_MATH2, SEVM_M2_SHR, SEVM_T_UINT64, 20, 21, 22);
    op_mem(&m, SEVM_OP_STORE, SEVM_T_UINT64, 45, 22, 0);
    op(&m, SEVM_OP_MATH2, SEVM_M2_SHR, SEVM_T_UINT64, 20, 41, 20);
    op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_UINT64, 20, 42, 20);
    op(&m, SEVM_OP_MATH2, SEVM_M2_OR, SEVM_T_UINT64, 20, 43, 20);
    op_u32(&m, SEVM_OP_JMP_IF, 44, 0, 0, 24);
    op_u32(&m, SEVM_OP_CALL_SYM, 0, 23, 0, collect_symbol);
    op_ret(&m, 22);
    op_sys(&m, 0, 23, 0x100, 1);
    op_ret(&m, 22);
    CHECK_EQ(mod_load(g.vm, &m, NULL), SEVM_OK);
    h.vm = g.vm;
    CHECK_EQ(SEVM_PrepareCall(g.vm, &h.cpu), SEVM_OK);
    for (way = 0; way < 3; way++) { /* collects itself; yields; a function that the host calls collects */
        int yields = way == 1;
        nested = way == 2 ? collect_address : 0;
        for (i = 0; i < sizeof ways / sizeof *ways; i++) {
            SEVM_SetRegValue_uint64(h.cpu, 0, node);
            SEVM_SetRegValue_uint64(h.cpu, 1, ways[i].shift);
            SEVM_SetRegValue_uint64(h.cpu, 2, ways[i].add);
            SEVM_SetRegValue_uint64(h.cpu, 3, ways[i].or_);
            SEVM_SetRegValue_uint64(h.cpu, 4, (uint64_t)(way != 0));
            SEVM_SetRegValue_uint64(h.cpu, 5, r);
            CHECK_EQ(SEVM_CallCoroutine(h.cpu, "hold"), yields ? SEVM_YIELDED : SEVM_OK);
            p = rd(&g, r) << 32;
            CHECK(p != 0);
            if (yields)
                collect(&g); /* on another CPU */
            CHECK_EQ(alive(&g, p), ways[i].survives);
            if (yields)
                CHECK_EQ(SEVM_Run(h.cpu, 0), SEVM_HALTED);
            SEVM_SetRegValue_uint64(h.cpu, 0, p); /* registers of the host do not count */
            collect(&g);
            CHECK_EQ(objects(&g), 0);
        }
    }
    mod_free(&m);
    SEVM_DestroyVM(g.vm);
}

typedef struct {
    SEVMCpu* cpu;
    uint64_t layout;
    int calls;
} Worker;

/* The result does not matter: an object can vanish before its handle exists. */
static uint64_t try_call(Worker* w, const char* name, uint64_t a, uint64_t b)
{
    SEVM_SetRegValue_uint64(w->cpu, 0, a);
    SEVM_SetRegValue_uint64(w->cpu, 1, b);
    w->calls++;
    return SEVM_Call(w->cpu, name) == SEVM_OK ? SEVM_GetRegValue_uint64(w->cpu, 0) : 0;
}

static void misuse(void* arg)
{
    Worker* w = (Worker*)arg;
    int i;
    for (i = 0; i < 300; i++) {
        uint64_t p, h, stack;
        try_call(w, "gc!gc_attach", 0, 0);
        p = try_call(w, "gc!gc_alloc", w->layout, 40);
        h = try_call(w, "gc!gc_handle_new", p, 0);
        if (i % 8 == 0)
            try_call(w, "gc!gc_collect", 0, 0);
        else if (i % 2) {
            int32_t active;
            SEVM_StepGC(w->cpu, 3, &active);
        }
        try_call(w, "gc!gc_realloc", p, 80);
        stack = SEVM_GetMemValue_uint64(w->cpu, CELL);
        try_call(w, "gc!gc_handle_get", h, 0);
        try_call(w, i % 2 ? "gc!gc_handle_free" : "gc!gc_free", i % 2 ? h : p, 0);
        try_call(w, "gc!gc_info", 1, 0);
        if (i % 16 == 0)
            try_call(w, "gc!gc_free", stack, 0); /* its own shadow stack */
        if (i % 4 == 0)
            try_call(w, "gc!gc_detach", 0, 0);
    }
}

/* A guest that keeps references nowhere loses objects, but the host is safe. */
static void several_threads(void)
{
    SEVM_Config c = threaded_config();
    Gc g;
    Worker w[4];
    test_thread t[4];
    uint64_t shared;
    int i;
    CHECK_EQ(SEVM_CreateVMEx(&c, &g.vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableGC(g.vm), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(g.vm, module.p, module.n, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(g.vm, &g.cpu), SEVM_OK);
    shared = layout(&g, 8, 16, zero, zero);
    call(g.cpu, "gc_configure", 2, 2000);
    for (i = 0; i < 4; i++) {
        w[i].layout = shared;
        w[i].calls = 0;
        CHECK_EQ(SEVM_PrepareCall(g.vm, &w[i].cpu), SEVM_OK);
        t[i] = thread_create(misuse, &w[i]);
    }
    for (i = 0; i < 4; i++) {
        thread_join(t[i]);
        CHECK(w[i].calls > 2000);
        SEVM_DestroyVM_CPU(w[i].cpu);
    }
    collect(&g);
    CHECK(call(g.cpu, "gc_info", 3, 0) > 100);
    SEVM_DestroyVM(g.vm);
}

/* Waits in a blocking section until the test is over. */
typedef struct {
    test_mutex lock;
    int waiting, over;
} Pause;

static SEVM_Status host_block(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                              uint64_t* ret, void* user)
{
    Pause* p = (Pause*)user;
    int over = 0;
    (void)ns; (void)fn; (void)args; (void)argc; (void)ret;
    SEVM_EnterBlocking(cpu);
    mutex_lock(&p->lock);
    p->waiting = 1;
    mutex_unlock(&p->lock);
    while (!over) {
        thread_yield();
        mutex_lock(&p->lock);
        over = p->over;
        mutex_unlock(&p->lock);
    }
    SEVM_ExitBlocking(cpu);
    return SEVM_OK;
}

typedef struct {
    SEVM* vm;
    const char* function;
    uint64_t layout, count;
    int rounds, failed;
} Job;

/* New CPUs all the time, so that they also start and end during collections. */
static void work(void* arg)
{
    Job* j = (Job*)arg;
    int i;
    for (i = 0; i < j->rounds; i++) {
        SEVMCpu* cpu;
        if (SEVM_PrepareCall(j->vm, &cpu) != SEVM_OK) {
            j->failed++;
            return;
        }
        SEVM_SetRegValue_uint64(cpu, 0, j->layout);
        SEVM_SetRegValue_uint64(cpu, 1, j->count);
        if (SEVM_Call(cpu, j->function) != SEVM_OK) {
            fprintf(stderr, "%s\n", SEVM_GetLastErrorCPU(cpu));
            j->failed++;
        }
        SEVM_DestroyVM_CPU(cpu);
    }
}

/* Every thread has lists that only its registers know, while all others collect. */
static void stopping(void)
{
    enum { THREADS = 4 };
    int way;
    for (way = 0; way < 8; way++) { /* with hooks for waiting or not, stress mode or not, in steps or not */
        SEVM_Config c = threaded_config();
        int stress = way & 1, i, waiting = 0;
        Gc g;
        Mod m = { 0 };
        Pause pause;
        Job jobs[THREADS + 1];
        test_thread t[THREADS + 1];
        int loop, walk;
        if (way & 2)
            c.mutex_wait = NULL;
        if (way & 2) {
            CHECK_EQ(SEVM_CreateVMEx(&c, &g.vm), SEVM_ERR_INVALID_ARGUMENT); /* both or none */
            c.mutex_wake = NULL;
        }
        CHECK_EQ(SEVM_CreateVMEx(&c, &g.vm), SEVM_OK);
        CHECK_EQ(SEVM_EnableGC(g.vm), SEVM_OK);
        CHECK_EQ(SEVM_LoadModule(g.vm, module.p, module.n, NULL), SEVM_OK);
        CHECK_EQ(SEVM_PrepareCall(g.vm, &g.cpu), SEVM_OK);
        memset(&pause, 0, sizeof pause);
        mutex_init(&pause.lock);
        CHECK_EQ(SEVM_SetSyscall(g.vm, 0x100, 1, host_block, &pause), SEVM_OK);

        m.name = "threads";
        mod_func(&m, "lists"); /* layout, count */
        op(&m, SEVM_OP_MOV, 0, 20, 0, 0, 0);
        op(&m, SEVM_OP_MOV, 1, 21, 0, 0, 0);
        op_set(&m, 22, 0); /* the list */
        op_set(&m, 23, 0); /* objects so far */
        op_set(&m, 30, 1);
        op_set(&m, 31, 15);
        loop = (int)m.code.n;
        op(&m, SEVM_OP_MOV, 20, 0, 0, 0, 0);
        op_set(&m, 1, 16);
        op_sys(&m, 2, 24, SEVM_GC_NAMESPACE, SEVM_GC_ALLOC);
        op_mem(&m, SEVM_OP_STORE, SEVM_T_MEMPTR, 24, 22, 0);
        op_mem(&m, SEVM_OP_STORE, SEVM_T_UINT64, 24, 23, 8);
        op(&m, SEVM_OP_MOV, 24, 22, 0, 0, 0);
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_UINT64, 23, 30, 23);
        op(&m, SEVM_OP_MATH2, SEVM_M2_AND, SEVM_T_UINT64, 23, 31, 25);
        op_u32(&m, SEVM_OP_JMP_IF, 25, 0, 0, (uint32_t)(loop - (int)m.code.n));
        /* 16 objects: look at all of them, then forget them */
        op(&m, SEVM_OP_MOV, 23, 26, 0, 0, 0);
        walk = (int)m.code.n;
        op(&m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_UINT64, 26, 30, 26);
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT64, 22, 27, 8);
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_MEMPTR, 22, 22, 0);
        op(&m, SEVM_OP_CMP, SEVM_CMP_EQ, SEVM_T_UINT64, 26, 27, 28);
        op_u32(&m, SEVM_OP_JMP_IF, 28, 0, 0, 16);
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT64, 28, 28, 0); /* wrong: trap */
        op_u32(&m, SEVM_OP_JMP_IF, 22, 0, 0, (uint32_t)(walk - (int)m.code.n));
        op(&m, SEVM_OP_CMP, SEVM_CMP_LT, SEVM_T_UINT64, 23, 21, 28);
        op_u32(&m, SEVM_OP_JMP_IF, 28, 0, 0, (uint32_t)(loop - (int)m.code.n));
        op_ret(&m, 23);
        mod_func(&m, "wait"); /* layout */
        op_set(&m, 1, 16);
        op_sys(&m, 2, 20, SEVM_GC_NAMESPACE, SEVM_GC_ALLOC);
        op_sys(&m, 0, 21, 0x100, 1);
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_UINT64, 20, 22, 8); /* still there */
        op_ret(&m, 22);
        CHECK_EQ(mod_load(g.vm, &m, NULL), SEVM_OK);

        CHECK_EQ(call(g.cpu, "gc_configure", 6, 1), 0); /* no such option */
        CHECK_EQ(call(g.cpu, "gc_configure", 4, (uint64_t)stress), 1);
        CHECK_EQ(call(g.cpu, "gc_configure", 5, way & 4 ? 5 : 0), 1);
        CHECK_EQ(call(g.cpu, "gc_configure", 2, 3000), 1);
        for (i = 0; i <= THREADS; i++) {
            Job j = { 0 };
            j.vm = g.vm;
            j.layout = layout(&g, 16, 0, zero, none);
            j.function = i == THREADS ? "wait" : "lists";
            j.count = stress ? 100 : 1000;
            j.rounds = i == THREADS ? 1 : 10;
            jobs[i] = j;
            if (i < THREADS)
                continue;
            t[i] = thread_create(work, &jobs[i]);
            while (!waiting) { /* from now on it does not hold up anybody */
                thread_yield();
                mutex_lock(&pause.lock);
                waiting = pause.waiting;
                mutex_unlock(&pause.lock);
            }
        }
        for (i = 0; i < THREADS; i++)
            t[i] = thread_create(work, &jobs[i]);
        for (i = 0; i < 20; i++) { /* from the guest, and from the host while its CPU is idle */
            uint32_t h = SEVM_NewGCHandle(g.vm, jobs[0].layout);
            if (way & 4) {
                int k;
                for (k = 0; k < 100; k++)
                    step(&g, 10);
            } else {
                collect(&g);
                CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
            }
            CHECK_EQ(SEVM_FreeGCHandle(g.vm, h), SEVM_OK);
        }
        for (i = 0; i < THREADS; i++)
            thread_join(t[i]);
        collect(&g);
        CHECK_EQ(objects(&g), 1); /* that of the thread which still waits */
        mutex_lock(&pause.lock);
        pause.over = 1;
        mutex_unlock(&pause.lock);
        thread_join(t[THREADS]);
        for (i = 0; i <= THREADS; i++)
            CHECK_EQ(jobs[i].failed, 0);
        collect(&g);
        CHECK_EQ(objects(&g), 0);
        CHECK(call(g.cpu, "gc_info", 3, 0) > 50);
        mod_free(&m);
        SEVM_DestroyVM(g.vm);
        mutex_free(&pause.lock);
    }
}

/* ---- Collections in steps ---- */

static void small_heap(Gc* g)
{
    CHECK_EQ(SEVM_ConfigureGC(g->vm, SEVM_GC_MINIMUM, 1), SEVM_OK);
}

/* References move from objects that were not looked at to places that were. */
static void steps_and_changes(void)
{
    enum { WAYS = 7 };
    int way, before;
    for (way = 0; way < WAYS; way++)
        for (before = 1; before < 12; before++) {
            Gc g = start(0);
            uint64_t node = layout(&g, 16, 0, pair, none), array = layout(&g, 0, 8, none, zero), r[2], a, b, c, d, lost;
            int i;
            r[0] = root(&g);
            r[1] = root(&g);
            a = alloc(&g, way == 3 ? array : node, 16);
            b = alloc(&g, node, 16);
            c = alloc(&g, node, 16);
            d = alloc(&g, node, 16);
            lost = alloc(&g, node, 16);
            wr(&g, r[0], alloc(&g, node, 16)); /* the first step looks at this one, the second at the next */
            wr(&g, rd(&g, r[0]), alloc(&g, node, 16));
            wr(&g, rd(&g, rd(&g, r[0])), a);
            wr(&g, a + 8, b);
            wr(&g, b, c);
            wr(&g, c, c); /* refers to itself */
            wr(&g, c + 8, d);
            wr(&g, lost, lost);
            small_heap(&g);
            for (i = 0; i < before; i++)
                if (!step(&g, 1))
                    break;
            switch (way) {
            case 0: /* b goes from a to a root that was read already */
                wr(&g, r[1], b);
                wr(&g, a + 8, 0);
                break;
            case 1: /* a copy over it */
                wr(&g, r[1], b);
                {
                    uint8_t zeros[9] = { 0 };
                    CHECK_EQ(SEVM_WriteMemValuePtr(g.cpu, a + 7, zeros, 9), SEVM_OK);
                }
                break;
            case 2: /* through a pointer of the host */
                wr(&g, r[1], b);
                memset(SEVM_GetMemValuePtrMut(g.cpu, a, 16), 0, 16);
                break;
            case 3: /* a gets shorter */
                wr(&g, r[1], b);
                CHECK_EQ(call(g.cpu, "gc_realloc", a, 8), a);
                break;
            case 4: /* a goes */
                wr(&g, r[1], b);
                wr(&g, r[0], 0);
                call(g.cpu, "gc_free", a, 0);
                break;
            case 5: /* a gets longer, and new objects refer to b */
                CHECK_EQ(call(g.cpu, "gc_realloc", a, 4000), a);
                CHECK_EQ(call(g.cpu, "gc_realloc", a, 5000), a);
                wr(&g, r[1], alloc(&g, node, 16));
                wr(&g, rd(&g, r[1]), b);
                wr(&g, a + 8, 0);
                break;
            default: { /* only a new handle refers to b */
                uint32_t h = SEVM_NewGCHandle(g.vm, b);
                wr(&g, a + 8, 0);
                CHECK(h != 0);
            }
            }
            for (i = 0; step(&g, 1); i++)
                CHECK(i < 1000);
            CHECK(alive(&g, b) && alive(&g, c) && alive(&g, d));
            CHECK_EQ(rd(&g, rd(&g, b) + 8), d);
            CHECK_EQ(alive(&g, a), way != 4);
            collect(&g);
            CHECK(!alive(&g, lost));
            CHECK_EQ(objects(&g), way == 4 ? 3 : way == 5 ? 7 : 6);
            SEVM_DestroyVM(g.vm);
        }
}

/* A program that changes its objects at random, next to a model that knows what it can reach. */
enum { MODEL = 200, FIELDS = 6, ROOTS = 4 };
typedef struct {
    uint64_t p;
    int fields[FIELDS]; /* numbers of objects, -1: null */
    int size, reached;
} Item;

static void reach(Item* items, int i)
{
    int k;
    if (i < 0 || items[i].reached)
        return;
    items[i].reached = 1;
    for (k = 0; k < items[i].size; k++)
        reach(items, items[i].fields[k]);
}

static void random_changes(void)
{
    unsigned seed;
    for (seed = 1; seed <= 60; seed++) {
        Gc g = start(0);
        static Item items[MODEL];
        uint32_t x = seed * 2654435761u;
        uint64_t array = layout(&g, 0, 8, none, zero), r = SEVM_AllocMem(g.cpu, ROOTS * 8);
        int roots[ROOTS], round, i, k, live = 0;
        uint64_t left;
        call(g.cpu, "gc_add_roots", r, layout(&g, 32, 0, (const int[]){ 0, 8, 16, 24, -1 }, none));
        memset(items, 0, sizeof items);
        for (i = 0; i < ROOTS; i++)
            roots[i] = -1;
        small_heap(&g);
        if (seed % 3 == 0)
            CHECK_EQ(SEVM_ConfigureGC(g.vm, SEVM_GC_WORK, seed % 7 + 1), SEVM_OK);
        if (seed % 2 == 0)
            CHECK_EQ(SEVM_ConfigureGC(g.vm, SEVM_GC_STRESS, seed % 3 == 0), SEVM_OK);
#define RANDOM(n) ((x = x * 1664525u + 1013904223u, x >> 16) % (unsigned)(n))
        for (round = 0; round < 3000; round++) {
            int from = -1, *place, a, b;
            uint64_t address;
            /* everything within reach is there, with the right content */
            for (i = 0; i < MODEL; i++)
                items[i].reached = 0;
            for (i = 0; i < ROOTS; i++)
                reach(items, roots[i]);
            for (i = live = 0; i < MODEL; i++) {
                if (!items[i].reached) {
                    items[i].p = 0;
                    continue;
                }
                live++;
                if (round % 50 == 0)
                    for (k = 0; k < items[i].size; k++)
                        CHECK_EQ(rd(&g, items[i].p + (uint64_t)k * 8),
                                 items[i].fields[k] < 0 ? 0 : items[items[i].fields[k]].p);
                if (!alive(&g, items[i].p)) {
                    CHECK(alive(&g, items[i].p));
                    SEVM_DestroyVM(g.vm);
                    return;
                }
            }
            /* a random place: a root, or a field of an object within reach */
            a = (int)RANDOM(ROOTS);
            place = &roots[a];
            address = r + (uint64_t)a * 8;
            for (i = (int)RANDOM(8); i > 0 && *place >= 0 && items[*place].size; i--) {
                from = *place;
                k = (int)RANDOM(items[from].size);
                address = items[from].p + (uint64_t)k * 8;
                place = &items[from].fields[k];
            }
            switch (RANDOM(8)) {
            case 0: case 1: case 2: /* a new object, which takes over what was there */
                for (b = 0; b < MODEL && items[b].p; b++)
                    ;
                if (b == MODEL)
                    break;
                items[b].size = 1 + (int)RANDOM(FIELDS);
                items[b].p = alloc(&g, array, (uint64_t)items[b].size * 8);
                for (k = 0; k < FIELDS; k++)
                    items[b].fields[k] = -1;
                if (items[b].size) {
                    items[b].fields[0] = *place;
                    wr(&g, items[b].p, *place < 0 ? 0 : items[*place].p);
                }
                *place = b;
                wr(&g, address, items[b].p);
                break;
            case 3: case 4: /* moves a reference to a root */
                a = (int)RANDOM(ROOTS);
                b = *place;
                *place = -1;
                roots[a] = b;
                {
                    uint64_t p = rd(&g, address);
                    wr(&g, address, 0);
                    wr(&g, r + (uint64_t)a * 8, p);
                }
                break;
            case 5: /* another length */
                if (from < 0)
                    break;
                a = 1 + (int)RANDOM(FIELDS);
                for (k = a; k < FIELDS; k++)
                    items[from].fields[k] = -1;
                items[from].size = a;
                CHECK_EQ(call(g.cpu, "gc_realloc", items[from].p, (uint64_t)a * 8), items[from].p);
                break;
            case 6: /* null */
                *place = -1;
                wr(&g, address, 0);
                break;
            default:
                step(&g, RANDOM(12));
            }
        }
#undef RANDOM
        collect(&g);
        for (i = 0; i < MODEL; i++)
            items[i].reached = 0;
        for (i = 0; i < ROOTS; i++)
            reach(items, roots[i]);
        for (i = 0, left = 0; i < MODEL; i++)
            left += (uint64_t)items[i].reached;
        CHECK_EQ(objects(&g), left);
        SEVM_DestroyVM(g.vm);
    }
}

/* The work of a step is limited, also inside of a large array and while objects are released. */
static void short_steps(void)
{
    enum { COUNT = 50000 };
    Gc g = start(0);
    uint64_t array = layout(&g, 0, 8, none, zero), leaf = layout(&g, 0, 0, none, none), r = root(&g), a, before, most;
    int i, steps, large;
    int32_t active;
    a = alloc(&g, array, COUNT * 8);
    wr(&g, r, a);
    for (i = 0; i < COUNT; i++)
        wr(&g, a + (uint64_t)i * 8, alloc(&g, leaf, 8));
    small_heap(&g);
    before = SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS);
    for (steps = 1; step(&g, 1000); steps++)
        CHECK(steps < 1000);
    CHECK(steps >= 100 && steps <= 120); /* a unit for each element and each object, and one for 8 ids */
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS), before + 1);
    CHECK_EQ(objects(&g), COUNT + 1);
    CHECK_EQ(step(&g, 1000), 0); /* the heap has not grown */
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS), before + 1);
    wr(&g, r, 0);
    CHECK_EQ(SEVM_ConfigureGC(g.vm, SEVM_GC_MINIMUM, 0), SEVM_OK);
    for (steps = 1, most = 0; step(&g, 1000); steps++) {
        static uint64_t last;
        uint64_t now = objects(&g);
        if (steps > 1 && last - now > most)
            most = last - now;
        last = now;
    }
    CHECK_EQ(objects(&g), 0);
    CHECK(steps >= 90 && most <= 500);

    /* the same during allocations: the heap stays small, although no step is long */
    for (large = 0; large < 2; large++) {
        CHECK_EQ(SEVM_ConfigureGC(g.vm, SEVM_GC_WORK, 100), SEVM_OK);
        before = SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS);
        for (i = 0, most = 0; i < (large ? 2000 : 200000); i++) {
            uint64_t p = alloc(&g, leaf, large ? 200000 : 8), bytes = SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_BYTES);
            CHECK(p != 0);
            if (bytes > most)
                most = bytes;
        }
        CHECK(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS) >= before + 5);
        CHECK(most < (large ? 4000000u : 400000u));
        printf("%d %u\n", large, (unsigned)most);
    }

    CHECK_EQ(SEVM_ConfigureGC(g.vm, 99, 1), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_ConfigureGC(NULL, SEVM_GC_WORK, 1), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_StepGC(NULL, 1, &active), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_StepGC(g.cpu, 1, NULL), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(g.vm);
}

/* Bad data ends a collection in the middle. The next one starts again. */
static void steps_with_bad_data(void)
{
    static const int inside[] = { 0, -1 };
    Gc g = start(0);
    uint64_t node = layout(&g, 16, 0, pair, none), r = root(&g), a, b, bad = layout(&g, 8, 0, inside, none), lost;
    int32_t active = 1;
    int i;
    a = alloc(&g, node, 16);
    b = alloc(&g, bad, 8);
    lost = alloc(&g, node, 16);
    wr(&g, r, a);
    wr(&g, a, b);
    SEVM_SetMemValue_uint32(g.cpu, bad + 16, 100);
    small_heap(&g);
    for (i = 0; i < 100 && active; i++)
        if (SEVM_StepGC(g.cpu, 1, &active) != SEVM_OK)
            break;
    CHECK(strstr(SEVM_GetLastErrorCPU(g.cpu), "does not fit") != NULL);
    CHECK_EQ(active, 0);
    CHECK_EQ(objects(&g), 3);
    wr(&g, a, 0); /* the store and the release do not look at the object */
    call(g.cpu, "gc_free", b, 0);
    while (step(&g, 1))
        ;
    CHECK(alive(&g, a) && !alive(&g, lost));

    /* a VM that ends in the middle of a collection */
    alloc(&g, node, 16);
    small_heap(&g);
    CHECK_EQ(step(&g, 1), 1);
    SEVM_DestroyVM(g.vm);
}

/* A layout with many entries, which a store follows all at once. */
static void large_layouts(void)
{
    enum { ENTRIES = 1000 };
    Gc g = start(0);
    uint64_t wide = SEVM_AllocMem(g.cpu, 16 + ENTRIES * 4), leaf = layout(&g, 0, 0, none, none), r = root(&g), a, first, last;
    int i;
    SEVM_SetMemValue_uint32(g.cpu, wide, ENTRIES);
    SEVM_SetMemValue_uint32(g.cpu, wide + 8, ENTRIES * 8);
    for (i = 0; i < ENTRIES; i++)
        SEVM_SetMemValue_uint32(g.cpu, wide + 16 + (uint64_t)i * 4, (uint32_t)i * 8);
    a = alloc(&g, wide, ENTRIES * 8);
    first = alloc(&g, leaf, 1);
    last = alloc(&g, leaf, 1);
    wr(&g, r, a);
    wr(&g, a, first);
    wr(&g, a + (ENTRIES - 1) * 8, last);
    small_heap(&g);
    CHECK_EQ(step(&g, 0), 0); /* only asks */
    call(g.cpu, "gc_configure", 5, 1);
    alloc(&g, leaf, 1); /* begins, and looks at `a` */
    wr(&g, a, 0);
    wr(&g, a + (ENTRIES - 1) * 8, 0);
    while (step(&g, 1))
        ;
    CHECK(alive(&g, first) && alive(&g, last)); /* they were in use at the beginning */
    collect(&g);
    CHECK_EQ(objects(&g), 1);
    SEVM_DestroyVM(g.vm);
}

static void make_module(void)
{
    static const struct {
        const char* name;
        int function, arguments;
    } all[] = {
        { "gc_alloc", SEVM_GC_ALLOC, 2 }, { "gc_realloc", SEVM_GC_REALLOC, 2 }, { "gc_free", SEVM_GC_FREE, 1 },
        { "gc_collect", SEVM_GC_COLLECT, 0 }, { "gc_attach", SEVM_GC_ATTACH, 0 }, { "gc_detach", SEVM_GC_DETACH, 0 },
        { "gc_reset", SEVM_GC_RESET, 0 }, { "gc_add_roots", SEVM_GC_ADD_ROOTS, 2 },
        { "gc_handle_new", SEVM_GC_HANDLE_NEW, 1 }, { "gc_handle_get", SEVM_GC_HANDLE_GET, 1 },
        { "gc_handle_free", SEVM_GC_HANDLE_FREE, 1 }, { "gc_configure", SEVM_GC_CONFIGURE, 2 },
        { "gc_info", SEVM_GC_INFO, 1 }
    };
    Mod m = { 0 };
    size_t i;
    m.name = "gc";
    for (i = 0; i < sizeof all / sizeof *all; i++) {
        mod_func(&m, all[i].name);
        op_sys(&m, all[i].arguments, 0, SEVM_GC_NAMESPACE, all[i].function);
        op_ret(&m, 0);
    }
    module = mod_build(&m);
    mod_free(&m);
}

/* The functions of the host for the same things. */
static void from_the_host(void)
{
    static const int words[] = { 8, -1 };
    uint64_t c = 1;
    int i;
    Gc g = start(0);
    uint64_t leaf = layout(&g, 0, 0, none, none), a, b, s, r;
    uint32_t h;
    a = alloc(&g, leaf, 10);
    b = alloc(&g, leaf, 20);
    h = SEVM_NewGCHandle(g.vm, a);
    CHECK(h != 0);
    CHECK_EQ(SEVM_GetGCHandle(g.vm, h), a);
    CHECK_EQ(call(g.cpu, "gc_handle_get", h, 0), a); /* the same as that of the guest */
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
    CHECK(alive(&g, a) && !alive(&g, b));
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_OBJECTS), 1);
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_BYTES), 10);
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS), call(g.cpu, "gc_info", 3, 0));
    CHECK_EQ(SEVM_GetGCInfo(g.vm, 4), 0);
    CHECK_EQ(call(g.cpu, "gc_info", UINT64_C(0x100000001), 0), 0);
    CHECK_EQ(SEVM_FreeGCHandle(g.vm, h), SEVM_OK);
    CHECK_EQ(SEVM_FreeGCHandle(g.vm, h), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_FreeGCHandle(g.vm, 0), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_GetGCHandle(g.vm, h), 0);

    /* a frame that a function left behind */
    CHECK_EQ(SEVM_ResetGCStack(g.cpu), SEVM_OK); /* nothing to do yet */
    call(g.cpu, "gc_attach", 0, 0);
    s = rd(&g, CELL);
    wr(&g, s + 8, layout(&g, 16, 0, words, none));
    wr(&g, s + 16, a);
    wr(&g, s, s + 24);
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
    CHECK(alive(&g, a));
    CHECK_EQ(SEVM_ResetGCStack(g.cpu), SEVM_OK);
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
    CHECK(!alive(&g, a));

    /* objects of the host */
    r = root(&g);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 30, &c), SEVM_OK);
    wr(&g, r, c);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, layout(&g, 0, 8, none, zero), 16, &a), SEVM_OK);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 0, &b), SEVM_OK);
    CHECK_EQ(SEVM_GetMemSize(g.cpu, c), 30);
    h = SEVM_NewGCHandle(g.vm, a);
    wr(&g, a + 8, b);
    call(g.cpu, "gc_configure", 4, 1); /* every allocation collects */
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 8, &s), SEVM_OK);
    CHECK(alive(&g, a) && alive(&g, c));
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_OBJECTS), 4);
    call(g.cpu, "gc_configure", 4, 0);
    CHECK_EQ(SEVM_FreeGCHandle(g.vm, h), SEVM_OK);
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_OBJECTS), 1);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, 0, 8, &a), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(g.cpu), "invalid layout") != NULL);
    CHECK_EQ(a, 0);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 8, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_AllocGCObject(NULL, leaf, 8, &a), SEVM_ERR_INVALID_ARGUMENT);

    CHECK_EQ(call(g.cpu, "gc_info", 2, 0), 1); /* a call ends the trap, so that the next one has its own error */
    CHECK_EQ(SEVM_FreeMem(g.cpu, r), SEVM_OK);
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(g.cpu), "static data is gone") != NULL);
    CHECK_EQ(SEVM_CollectGarbage(NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_ResetGCStack(NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_NewGCHandle(NULL, 1), 0);
    CHECK_EQ(SEVM_GetGCHandle(NULL, 1), 0);
    CHECK_EQ(SEVM_FreeGCHandle(NULL, 1), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_GetGCInfo(NULL, 1), 0);
    SEVM_DestroyVM(g.vm);

    CHECK_EQ(SEVM_CreateVM(&g.vm), SEVM_OK); /* without the collector */
    CHECK_EQ(SEVM_PrepareCall(g.vm, &g.cpu), SEVM_OK);
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, SEVM_AllocMem(g.cpu, 16), 8, &a), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(g.vm);

    g = start(100000);
    leaf = layout(&g, 0, 0, none, none);
    for (i = 0; i < 1000; i++) /* far beyond the limit, but nothing refers to them */
        CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 1000, &a), SEVM_OK);
    /* The list of handles needs memory that only garbage has. */
    for (i = 0; i < 8; i++)
        CHECK(SEVM_NewGCHandle(g.vm, 0) != 0);
    call(g.cpu, "gc_configure", 2, 1 << 20); /* no collection before the limit */
    CHECK_EQ(SEVM_CollectGarbage(g.cpu), SEVM_OK);
    for (i = 0; i < 90; i++)
        CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 1000, &a), SEVM_OK);
    while (SEVM_NewGCHandle(g.vm, 0) != 0)
        ;
    b = SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS);
    CHECK_EQ(SEVM_NewGCHandle(g.vm, a), 0);
    CHECK_EQ(SEVM_AllocGCHandle(g.cpu, a, &h), SEVM_OK);
    CHECK_EQ(SEVM_GetGCHandle(g.vm, h), a);
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_COLLECTIONS), b + 1);
    CHECK(alive(&g, a)); /* nothing else referred to it */
    CHECK_EQ(SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_OBJECTS), 1);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 80000, &b), SEVM_OK); /* in use, so a collection does not help */
    CHECK(SEVM_NewGCHandle(g.vm, b) != 0);
    while (SEVM_AllocGCHandle(g.cpu, b, &h) == SEVM_OK)
        CHECK(h != 0);
    CHECK_EQ(SEVM_AllocGCHandle(g.cpu, b, &h), SEVM_ERR_OUT_OF_MEMORY);
    CHECK_EQ(h, 0);
    CHECK(alive(&g, a) && alive(&g, b));
    CHECK_EQ(SEVM_AllocGCHandle(g.cpu, a, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_AllocGCHandle(NULL, a, &h), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_AllocGCObject(g.cpu, leaf, 200000, &a), SEVM_ERR_OUT_OF_MEMORY);
    CHECK_EQ(a, 0);
    CHECK_EQ(call(g.cpu, "gc_info", 2, 0), SEVM_GetGCInfo(g.vm, SEVM_GC_INFO_OBJECTS)); /* the CPU did not trap */
    SEVM_DestroyVM(g.vm);
}

int main(void)
{
    make_module();
    RUN(cycles_and_trees);
    RUN(arrays_and_tagged_words);
    RUN(other_memory);
    RUN(long_list);
    RUN(shadow_stacks);
    RUN(handles);
    RUN(from_the_host);
    RUN(limits);
    RUN(steps_and_changes);
    RUN(random_changes);
    RUN(short_steps);
    RUN(steps_with_bad_data);
    RUN(large_layouts);
    RUN(bad_layouts);
    RUN(bad_addresses);
    RUN(bad_shadow_stacks);
    RUN(bad_handles);
    RUN(wrong_calls);
    RUN(registers);
    RUN(several_threads);
    RUN(stopping);
    buf_free(&module);
    return TEST_RESULT();
}
