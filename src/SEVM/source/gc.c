#include "internal.h"

#include <string.h>

/* Optional mark-and-sweep collector for blocks of the guest. See the section
 * "Syscalls" of docs/Tools/GarbageCollector.md.
 *
 * Layouts, shadow stacks and static data are guest memory, so nothing in them
 * is trusted: every read is checked, and every count is limited by the size of
 * the data that it describes. Each value is read once, because other threads
 * and the owner of mapped memory can change it at any time.
 *
 * Every operation holds the VM lock while it uses blocks or the state of the
 * collector. A block that can be found under the lock is not released there.
 *
 * During a collection, no other CPU runs, except for host functions in a
 * blocking section. See "Stopping threads" there and the functions in memory.c. */

#ifdef SEVM_NO_GC

SEVM_Status SEVM_EnableGC(SEVM* vm)
{
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT,
                         "this library was built without the garbage collector");
}

uint64_t SEVM_GetGCInfo(SEVM* vm, uint32_t what)
{
    (void)vm;
    (void)what;
    return 0;
}

uint32_t SEVM_NewGCHandle(SEVM* vm, uint64_t ptr)
{
    (void)vm;
    (void)ptr;
    return 0;
}

SEVM_Status SEVM_AllocGCHandle(SEVMCpu* cpu, uint64_t ptr, uint32_t* out)
{
    (void)cpu;
    (void)ptr;
    if (out)
        *out = 0;
    return SEVM_ERR_INVALID_ARGUMENT;
}

uint64_t SEVM_GetGCHandle(SEVM* vm, uint32_t handle)
{
    (void)vm;
    (void)handle;
    return 0;
}

SEVM_Status SEVM_FreeGCHandle(SEVM* vm, uint32_t handle)
{
    (void)vm;
    (void)handle;
    return SEVM_ERR_INVALID_ARGUMENT;
}

SEVM_Status SEVM_AllocGCObject(SEVMCpu* cpu, uint64_t layout, size_t size, uint64_t* out)
{
    (void)cpu;
    (void)layout;
    (void)size;
    if (out)
        *out = 0;
    return SEVM_ERR_INVALID_ARGUMENT;
}

SEVM_Status SEVM_CollectGarbage(SEVMCpu* cpu)
{
    (void)cpu;
    return SEVM_ERR_INVALID_ARGUMENT;
}

SEVM_Status SEVM_ResetGCStack(SEVMCpu* cpu)
{
    (void)cpu;
    return SEVM_ERR_INVALID_ARGUMENT;
}

#else

#define TAGGED UINT32_C(0x80000000)
#define FIRST_REFERENCE UINT64_C(0xFFFC000000000000)
#define LAYOUT_HEADER 16u
#define DEFAULT_MINIMUM UINT64_C(1048576)
#define DEFAULT_GROWTH UINT64_C(100)
#define DEFAULT_STACK UINT64_C(262144)

typedef struct {
    uint64_t address;
    const uint8_t* entries;
    uint32_t fixed_count, repeat_count, fixed_size, stride;
} layout;

typedef struct {
    SEVM* vm;
    sevm_block* marked; /* found, but not looked at; linked by next_retired */
    layout last;        /* most objects have the layout of the one before */
    const char* problem;
    uint64_t where;
} collection;

/* ---- Guest data (lock held) ------------------------------------------------- */

static int fail(collection* c, const char* problem, uint64_t where)
{
    c->problem = problem;
    c->where = where;
    return 0;
}

/* Reads a layout into c->last. */
static int read_layout(collection* c, uint64_t address)
{
    const sevm_block* b;
    const uint8_t* p;
    layout* l = &c->last;
    uint32_t offset = SEVM_PTR_OFFSET(address);
    if (l->address == address && address)
        return 1;
    l->address = 0;
    b = sevm_lookup(c->vm, SEVM_PTR_SLOT(address)); /* never the stack of a CPU */
    if (!b || offset > b->size || b->size - offset < LAYOUT_HEADER)
        return fail(c, "invalid layout", address);
    p = b->base + offset;
    l->fixed_count = sevm_rd32(p);
    l->repeat_count = sevm_rd32(p + 4);
    l->fixed_size = sevm_rd32(p + 8);
    l->stride = sevm_rd32(p + 12);
    /* An element has room for its references, so the work for an object is
     * limited by its size. */
    if ((uint64_t)l->fixed_count + l->repeat_count > (b->size - offset - LAYOUT_HEADER) / 4 ||
        l->repeat_count > l->stride)
        return fail(c, "invalid layout", address);
    l->entries = p + LAYOUT_HEADER;
    l->address = address;
    return 1;
}

static void mark(collection* c, uint32_t slot)
{
    sevm_block* b = sevm_lookup(c->vm, slot);
    if (!b || b->mark == 0 || b->mark == c->vm->gc.mark)
        return;
    b->mark = c->vm->gc.mark;
    b->next_retired = c->marked;
    c->marked = b;
}

/* `size` is the number of bytes at `at`. */
static int scan(collection* c, const uint8_t* at, uint64_t size, const uint8_t* entries,
                uint32_t count)
{
    for (; count; count--, entries += 4) {
        uint32_t entry = sevm_rd32(entries), offset = entry & ~TAGGED;
        uint64_t word;
        if (size < 8 || offset > size - 8)
            return fail(c, "a layout does not fit its data", c->last.address);
        word = sevm_rd64(at + offset);
        if (!(entry & TAGGED))
            mark(c, SEVM_PTR_SLOT(word));
        else if (word >= FIRST_REFERENCE)
            mark(c, (uint32_t)word);
    }
    return 1;
}

static int scan_fixed(collection* c, const uint8_t* at, uint64_t size)
{
    if (c->last.fixed_count > size)
        return fail(c, "a layout does not fit its data", c->last.address);
    return scan(c, at, size, c->last.entries, c->last.fixed_count);
}

static int scan_object(collection* c, const sevm_block* b)
{
    const layout* l = &c->last;
    uint64_t at;
    if (!read_layout(c, b->u.layout) || !scan_fixed(c, b->base, b->size))
        return 0;
    if (l->repeat_count) /* then stride is not 0 */
        for (at = l->fixed_size; at + l->stride <= b->size; at += l->stride)
            if (!scan(c, b->base + at, b->size - at, l->entries + (size_t)l->fixed_count * 4,
                      l->repeat_count))
                return 0;
    return 1;
}

static int scan_stack(collection* c, uint64_t stack)
{
    const sevm_block* b = sevm_lookup(c->vm, SEVM_PTR_SLOT(stack));
    uint64_t top;
    uint32_t end, at = 8;
    if (!b || b->size < 8)
        return fail(c, "the shadow stack is gone", stack);
    top = sevm_rd64(b->base);
    end = SEVM_PTR_OFFSET(top);
    if (SEVM_PTR_SLOT(top) != SEVM_PTR_SLOT(stack) || end < 8 || end > b->size)
        return fail(c, "invalid top of the shadow stack", stack);
    while (at < end) {
        if (end - at < 8 || !read_layout(c, sevm_rd64(b->base + at)) || c->last.fixed_size < 8 ||
            c->last.fixed_size > end - at || !scan_fixed(c, b->base + at, c->last.fixed_size))
            return fail(c, "invalid frame on the shadow stack", stack + at);
        at += c->last.fixed_size;
    }
    return 1;
}

/* A register has no type, so everything that can be a reference counts as one. The host frame is
 * left out: a reference that only the host has needs a handle. */
static void scan_registers(collection* c, const SEVMCpu* cpu)
{
    const sevm_frame* f;
    uint32_t end = c->vm->next_slot, modules = c->vm->module_slot_floor;
    int i;
    if (!cpu->in_call)
        return;
    for (f = cpu->frame; f != cpu->host; f = f->prev) {
        for (i = 0; i < 256; i++) {
            uint64_t word = f->r[i];
            uint32_t slot = SEVM_PTR_SLOT(word);
            if (slot >= modules) /* the address of a constant, or code */
                continue;
            if (word >= FIRST_REFERENCE)
                slot = (uint32_t)word;
            if (slot >= SEVM_SLOT_FIRST_HEAP && slot < end)
                mark(c, slot);
        }
    }
}

static int scan_roots(collection* c)
{
    const sevm_gc* gc = &c->vm->gc;
    const SEVMCpu* cpu;
    uint32_t i;
    for (cpu = c->vm->cpus; cpu; cpu = cpu->next) {
        if (cpu->gc_stack && !scan_stack(c, cpu->gc_stack))
            return 0;
        scan_registers(c, cpu);
    }
    for (i = 0; i < gc->root_count; i++) {
        const sevm_root* r = &gc->roots[i];
        const sevm_block* b = sevm_lookup(c->vm, SEVM_PTR_SLOT(r->address));
        uint32_t offset = SEVM_PTR_OFFSET(r->address);
        if (!read_layout(c, r->layout))
            return 0;
        if (!b || offset > b->size)
            return fail(c, "static data is gone", r->address);
        if (!scan_fixed(c, b->base + offset, b->size - offset))
            return 0;
    }
    for (i = 0; i < gc->handle_count; i++)
        if (gc->handles[i].used)
            mark(c, SEVM_PTR_SLOT(gc->handles[i].value));
    return 1;
}

/* ---- Collection ---------------------------------------------------------------- */

static void set_threshold(sevm_gc* gc)
{
    uint64_t growth = gc->growth ? gc->growth : DEFAULT_GROWTH;
    uint64_t minimum = gc->minimum ? gc->minimum : DEFAULT_MINIMUM, part = gc->bytes / 100;
    if (part > (UINT64_MAX - gc->bytes) / growth)
        gc->threshold = UINT64_MAX;
    else
        gc->threshold = gc->bytes + part * growth;
    if (gc->threshold < minimum)
        gc->threshold = minimum;
    if (gc->stress)
        gc->threshold = 0;
}

static int is_full(const sevm_gc* gc, uint64_t size)
{
    return gc->bytes + size + SEVM_GC_OVERHEAD > gc->threshold;
}

/* The mark of an object is the number of the last collection that found it, so
 * a collection that stops because of bad data needs no cleaning up.
 * With `size`, only collects if there is no room for an object of this size. `kept` stays alive. */
static SEVM_Status collect_except(SEVMCpu* cpu, const uint64_t* size, uint64_t kept)
{
    SEVM* vm = cpu->vm;
    sevm_block* released;
    collection c;
    memset(&c, 0, sizeof c);
    c.vm = vm;
    sevm_lock(vm);
    if (size) {
        sevm_await_collection(cpu);
        if (!is_full(&vm->gc, *size)) { /* another thread has just collected */
            sevm_unlock(vm);
            return SEVM_OK;
        }
    }
    sevm_stop_others(cpu);
    vm->gc.collections++;
    if (++vm->gc.mark == 0)
        vm->gc.mark = 1;
    mark(&c, SEVM_PTR_SLOT(kept));
    if (scan_roots(&c)) {
        while (c.marked) {
            const sevm_block* b = c.marked;
            c.marked = b->next_retired;
            if (!scan_object(&c, b))
                break;
        }
    }
    if (c.problem) {
        sevm_continue_others(vm);
        sevm_unlock(vm);
        return sevm_trap(cpu, SEVM_ERR_TRAP, "garbage collector: %s (0x%08X:0x%08X)", c.problem,
                         (unsigned)SEVM_PTR_SLOT(c.where), (unsigned)SEVM_PTR_OFFSET(c.where));
    }
    released = sevm_sweep(vm, cpu);
    set_threshold(&vm->gc);
    sevm_continue_others(vm);
    sevm_unlock(vm);
    sevm_release(vm, released);
    return SEVM_OK;
}

static SEVM_Status collect(SEVMCpu* cpu, const uint64_t* size)
{
    return collect_except(cpu, size, 0);
}

/* ---- Functions of the guest ------------------------------------------------------- */

static SEVM_Status out_of_memory(SEVMCpu* cpu)
{
    return sevm_trap(cpu, SEVM_ERR_OUT_OF_MEMORY, "garbage collector: out of memory");
}

static SEVM_Status alloc(SEVMCpu* cpu, uint64_t address, uint64_t size, uint64_t* ret)
{
    SEVM* vm = cpu->vm;
    collection c;
    int tries, full, charged = 0;
    *ret = 0;
    if (size > UINT32_MAX)
        return SEVM_OK;
    memset(&c, 0, sizeof c);
    c.vm = vm;
    sevm_lock(vm);
    if (!read_layout(&c, address)) {
        sevm_unlock(vm);
        return sevm_trap(cpu, SEVM_ERR_TRAP, "garbage collector: invalid layout (0x%08X:0x%08X)",
                         (unsigned)SEVM_PTR_SLOT(address), (unsigned)SEVM_PTR_OFFSET(address));
    }
    full = is_full(&vm->gc, size);
    if (!full)
        charged = sevm_charge(vm, size);
    sevm_unlock(vm);
    for (tries = 0; tries < 2; tries++) {
        if (full || tries) {
            SEVM_Status s = collect(cpu, tries ? NULL : &size);
            if (s != SEVM_OK)
                return s;
            sevm_lock(vm);
            charged = sevm_charge(vm, size);
            sevm_unlock(vm);
        }
        if (charged)
            *ret = sevm_mem_alloc_charged(vm, size, address);
        if (*ret)
            break;
    }
    return SEVM_OK;
}

static SEVM_Status resize(SEVMCpu* cpu, uint64_t ptr, uint64_t size, uint64_t* ret)
{
    int tries;
    for (tries = 0; tries < 2; tries++) {
        SEVM_Status s = sevm_mem_realloc(cpu->vm, cpu, ptr, size, ret);
        if (s != SEVM_OK)
            return sevm_trap(cpu, s, "garbage collector: 0x%08X:0x%08X is not a block",
                             (unsigned)SEVM_PTR_SLOT(ptr), (unsigned)SEVM_PTR_OFFSET(ptr));
        if (*ret || size > UINT32_MAX || tries)
            break;
        s = collect(cpu, NULL);
        if (s != SEVM_OK)
            return s;
    }
    return SEVM_OK;
}

static SEVM_Status release(SEVMCpu* cpu, uint64_t ptr)
{
    SEVM_Status s = sevm_mem_free(cpu->vm, cpu, ptr);
    return s == SEVM_OK ? s
                        : sevm_trap(cpu, s, "garbage collector: 0x%08X:0x%08X is not a block",
                                    (unsigned)SEVM_PTR_SLOT(ptr), (unsigned)SEVM_PTR_OFFSET(ptr));
}

/* The first 8 bytes of the CPU's own stack hold the address of its shadow stack. */
static SEVM_Status attach(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    if (cpu->stack_size < 8)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "garbage collector: the CPU has no stack");
    if (!cpu->gc_stack) {
        uint64_t size, stack;
        sevm_block* b;
        sevm_lock(vm);
        size = vm->gc.stack_size ? vm->gc.stack_size : DEFAULT_STACK;
        sevm_unlock(vm);
        stack = sevm_mem_alloc(vm, size);
        if (!stack)
            return out_of_memory(cpu);
        sevm_lock(vm);
        b = sevm_lookup(vm, SEVM_PTR_SLOT(stack));
        if (b && b->size >= 8) /* another thread may have guessed the address */
            sevm_wr64(b->base, stack + 8);
        cpu->gc_stack = stack;
        sevm_unlock(vm);
    }
    sevm_wr64(cpu->stack, cpu->gc_stack);
    return SEVM_OK;
}

static SEVM_Status detach(SEVMCpu* cpu)
{
    uint64_t stack = cpu->gc_stack;
    if (!stack)
        return SEVM_OK;
    sevm_lock(cpu->vm);
    cpu->gc_stack = 0;
    sevm_unlock(cpu->vm);
    sevm_wr64(cpu->stack, 0);
    return release(cpu, stack);
}

static SEVM_Status reset(SEVMCpu* cpu)
{
    sevm_block* b;
    if (!cpu->gc_stack)
        return SEVM_OK;
    sevm_lock(cpu->vm);
    b = sevm_lookup(cpu->vm, SEVM_PTR_SLOT(cpu->gc_stack));
    if (b && b->size >= 8 && b->kind == SEVM_KIND_HEAP)
        sevm_wr64(b->base, cpu->gc_stack + 8);
    sevm_unlock(cpu->vm);
    return SEVM_OK;
}

/* Lock held. The lists count as memory of the guest. Returns 0 if there is none. */
static int grow(SEVM* vm, void** list, uint32_t count, uint32_t* capacity, size_t size)
{
    uint32_t more = *capacity ? *capacity * 2 : 8;
    size_t added = (size_t)(more - *capacity) * size, limit = vm->config.memory_limit;
    void* p;
    if (count < *capacity)
        return 1;
    if (*capacity > UINT32_MAX / 2 || more > SIZE_MAX / size || added > SIZE_MAX - vm->memory_used ||
        (limit && (added > limit || vm->memory_used > limit - added)))
        return 0;
    p = sevm_calloc(vm, more * size);
    if (!p)
        return 0;
    if (count)
        memcpy(p, *list, count * size);
    sevm_free(vm, *list);
    *list = p;
    *capacity = more;
    vm->memory_used += added;
    return 1;
}

static SEVM_Status add_roots(SEVMCpu* cpu, uint64_t address, uint64_t described_by)
{
    sevm_gc* gc = &cpu->vm->gc;
    void* list;
    int ok;
    sevm_lock(cpu->vm);
    list = gc->roots;
    ok = grow(cpu->vm, &list, gc->root_count, &gc->root_capacity, sizeof *gc->roots);
    gc->roots = (sevm_root*)list;
    if (ok) {
        gc->roots[gc->root_count].address = address;
        gc->roots[gc->root_count++].layout = described_by;
    }
    sevm_unlock(cpu->vm);
    return ok ? SEVM_OK : out_of_memory(cpu);
}

/* A handle is its index plus 1. Free ones are linked by `next`, which is a handle too. */
uint32_t SEVM_NewGCHandle(SEVM* vm, uint64_t ptr)
{
    sevm_gc* gc;
    uint32_t handle;
    if (!vm)
        return 0;
    gc = &vm->gc;
    sevm_lock(vm);
    handle = gc->free_handle;
    if (handle) {
        gc->free_handle = gc->handles[handle - 1].next;
    } else {
        void* list = gc->handles;
        if (grow(vm, &list, gc->handle_count, &gc->handle_capacity, sizeof *gc->handles))
            handle = ++gc->handle_count;
        gc->handles = (sevm_handle*)list;
    }
    if (handle) {
        gc->handles[handle - 1].value = ptr;
        gc->handles[handle - 1].used = 1;
    }
    sevm_unlock(vm);
    return handle;
}

/* Returns 0 if this is not a handle. */
static int use_handle(SEVM* vm, uint64_t handle, int give_back, uint64_t* value)
{
    sevm_gc* gc = &vm->gc;
    int ok;
    sevm_lock(vm);
    ok = handle && handle <= gc->handle_count && gc->handles[handle - 1].used;
    if (ok) {
        sevm_handle* h = &gc->handles[handle - 1];
        *value = h->value;
        if (give_back) {
            h->used = 0;
            h->value = 0;
            h->next = gc->free_handle;
            gc->free_handle = (uint32_t)handle;
        }
    }
    sevm_unlock(vm);
    return ok;
}

uint64_t SEVM_GetGCHandle(SEVM* vm, uint32_t handle)
{
    uint64_t value = 0;
    return vm && use_handle(vm, handle, 0, &value) ? value : 0;
}

SEVM_Status SEVM_FreeGCHandle(SEVM* vm, uint32_t handle)
{
    uint64_t value;
    return vm && use_handle(vm, handle, 1, &value) ? SEVM_OK : SEVM_ERR_INVALID_ARGUMENT;
}

/* The handle is 0 if there is no memory even after a collection. */
static SEVM_Status new_handle(SEVMCpu* cpu, uint64_t ptr, uint32_t* handle)
{
    SEVM_Status s;
    *handle = SEVM_NewGCHandle(cpu->vm, ptr);
    if (*handle)
        return SEVM_OK;
    s = collect_except(cpu, NULL, ptr);
    if (s == SEVM_OK)
        *handle = SEVM_NewGCHandle(cpu->vm, ptr);
    return s;
}

static SEVM_Status handle_call(SEVMCpu* cpu, uint16_t fn, uint64_t argument, uint64_t* ret)
{
    uint64_t value;
    if (fn == SEVM_GC_HANDLE_NEW) {
        uint32_t handle;
        SEVM_Status s = new_handle(cpu, argument, &handle);
        *ret = handle;
        return s != SEVM_OK || handle ? s : out_of_memory(cpu);
    }
    if (!use_handle(cpu->vm, argument, fn == SEVM_GC_HANDLE_FREE, &value))
        return sevm_trap(cpu, SEVM_ERR_TRAP, "garbage collector: %llu is not a handle",
                         (unsigned long long)argument);
    if (fn == SEVM_GC_HANDLE_GET)
        *ret = value;
    return SEVM_OK;
}

static uint64_t configure(SEVM* vm, uint64_t option, uint64_t value)
{
    sevm_gc* gc = &vm->gc;
    uint64_t known = 1;
    sevm_lock(vm);
    switch (option) {
    case 1: gc->stack_size = value != 0 && value < 64 ? 64 : value; break;
    case 2:
        gc->minimum = value;
        gc->threshold = 0; /* the next allocation collects and decides again */
        break;
    case 3: gc->growth = value; break;
    case 4:
        gc->stress = value != 0;
        gc->threshold = 0;
        break;
    default: known = 0;
    }
    sevm_unlock(vm);
    return known;
}

uint64_t SEVM_GetGCInfo(SEVM* vm, uint32_t what)
{
    const sevm_gc* gc;
    uint64_t value = 0;
    if (!vm)
        return 0;
    gc = &vm->gc;
    sevm_lock(vm);
    switch (what) {
    case SEVM_GC_INFO_BYTES: value = gc->bytes - gc->objects * SEVM_GC_OVERHEAD; break;
    case SEVM_GC_INFO_OBJECTS: value = gc->objects; break;
    case SEVM_GC_INFO_COLLECTIONS: value = gc->collections; break;
    default: break;
    }
    sevm_unlock(vm);
    return value;
}

/* ---- For the host -------------------------------------------------------------------- */

SEVM_Status SEVM_AllocGCObject(SEVMCpu* cpu, uint64_t address, size_t size, uint64_t* out)
{
    SEVM_Status s;
    if (out)
        *out = 0;
    if (!cpu || !out || !cpu->vm->gc.enabled)
        return SEVM_ERR_INVALID_ARGUMENT;
    s = alloc(cpu, address, size, out);
    return s == SEVM_OK && !*out ? SEVM_ERR_OUT_OF_MEMORY : s;
}

SEVM_Status SEVM_AllocGCHandle(SEVMCpu* cpu, uint64_t ptr, uint32_t* out)
{
    SEVM_Status s;
    if (out)
        *out = 0;
    if (!cpu || !out || !cpu->vm->gc.enabled)
        return SEVM_ERR_INVALID_ARGUMENT;
    s = new_handle(cpu, ptr, out);
    return s == SEVM_OK && !*out ? SEVM_ERR_OUT_OF_MEMORY : s;
}

SEVM_Status SEVM_CollectGarbage(SEVMCpu* cpu)
{
    return cpu && cpu->vm->gc.enabled ? collect(cpu, NULL) : SEVM_ERR_INVALID_ARGUMENT;
}

SEVM_Status SEVM_ResetGCStack(SEVMCpu* cpu)
{
    return cpu ? reset(cpu) : SEVM_ERR_INVALID_ARGUMENT;
}

/* ---- Syscalls ------------------------------------------------------------------------ */

static const uint8_t argument_count[] = {
    0, /* no function 0 */
    2, 2, 1, 0, 0, 0, 0, 2, 1, 1, 1, 2, 1
};

static SEVM_Status call(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args,
                        uint8_t arg_count, uint64_t* ret, void* user)
{
    (void)ns_id;
    (void)user;
    if (arg_count != argument_count[fn_id])
        return sevm_trap(cpu, SEVM_ERR_TRAP, "garbage collector: function %u needs %u arguments",
                         (unsigned)fn_id, (unsigned)argument_count[fn_id]);
    switch (fn_id) {
    case SEVM_GC_ALLOC: return alloc(cpu, args[0], args[1], ret);
    case SEVM_GC_REALLOC: return resize(cpu, args[0], args[1], ret);
    case SEVM_GC_FREE: return release(cpu, args[0]);
    case SEVM_GC_COLLECT: return collect(cpu, NULL);
    case SEVM_GC_ATTACH: return attach(cpu);
    case SEVM_GC_DETACH: return detach(cpu);
    case SEVM_GC_RESET: return reset(cpu);
    case SEVM_GC_ADD_ROOTS: return add_roots(cpu, args[0], args[1]);
    case SEVM_GC_HANDLE_NEW:
    case SEVM_GC_HANDLE_GET:
    case SEVM_GC_HANDLE_FREE: return handle_call(cpu, fn_id, args[0], ret);
    case SEVM_GC_CONFIGURE: *ret = configure(cpu->vm, args[0], args[1]); return SEVM_OK;
    default: *ret = args[0] > 3 ? 0 : SEVM_GetGCInfo(cpu->vm, (uint32_t)args[0]); return SEVM_OK; /* SEVM_GC_INFO */
    }
}

SEVM_Status SEVM_EnableGC(SEVM* vm)
{
    uint16_t fn;
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!vm->gc.mark)
        vm->gc.mark = 1;
    for (fn = 1; fn < sizeof argument_count; fn++) {
        SEVM_Status s = SEVM_SetSyscall(vm, SEVM_GC_NAMESPACE, fn, call, NULL);
        if (s != SEVM_OK)
            return s;
    }
    vm->gc.enabled = 1;
    return SEVM_OK;
}

#endif
