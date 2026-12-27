#include "internal.h"

#include <string.h>

/* Slot table: a three-level tree whose nodes never move, so readers need no
 * lock. An entry points to a descriptor that does not change while published.
 * FREE and REALLOC unpublish a descriptor and retire it; it is released once
 * no other running CPU can still hold a pointer derived from it. */

#define LEAF_INDEX(slot) ((slot) & (SEVM_LEAF_SIZE - 1u))
#define MID_INDEX(slot) (((slot) >> SEVM_LEAF_BITS) & (SEVM_MID_SIZE - 1u))
#define ROOT_INDEX(slot) ((slot) >> (SEVM_LEAF_BITS + SEVM_MID_BITS))

static sevm_leaf* find_leaf(const SEVM* vm, uint32_t slot)
{
    const sevm_mid* mid = (const sevm_mid*)sevm_load_ptr(&vm->root[ROOT_INDEX(slot)]);
    return mid ? (sevm_leaf*)sevm_load_ptr(&mid->leaves[MID_INDEX(slot)]) : NULL;
}

sevm_block* sevm_lookup(const SEVM* vm, uint32_t slot)
{
    const sevm_leaf* leaf = find_leaf(vm, slot);
    return leaf ? (sevm_block*)sevm_load_ptr(&leaf->blocks[LEAF_INDEX(slot)]) : NULL;
}

static int overlaps_readonly(const SEVMModule* m, uint64_t start, uint64_t end)
{
    uint32_t lo = 0, hi = m->readonly_count;
    while (lo < hi) { /* first range that ends after `start` */
        uint32_t mid = lo + (hi - lo) / 2;
        if (m->readonly[mid].end <= start)
            lo = mid + 1;
        else
            hi = mid;
    }
    return lo < m->readonly_count && m->readonly[lo].start < end;
}

#ifndef SEVM_NO_GC
/* Not for the fast path of every store. */
static void overwrite(SEVM* vm, sevm_block* b, uint32_t offset, uint64_t length, int locked)
{
    if (!locked)
        sevm_lock(vm);
    sevm_gc_overwrite(vm, b, offset, length);
    if (!locked)
        sevm_unlock(vm);
}
#endif

/* `locked`: the caller holds the VM lock. */
static uint8_t* access_block(SEVMCpu* cpu, uint64_t ptr, uint64_t length, int write, SEVM_Status* status,
                             int locked)
{
    uint32_t slot = SEVM_PTR_SLOT(ptr), offset = SEVM_PTR_OFFSET(ptr);
    sevm_block* block;

    if (slot == SEVM_SLOT_STACK) {
        if (!cpu->stack || offset > cpu->stack_size || length > cpu->stack_size - offset)
            goto bounds;
        return cpu->stack + offset;
    }
    block = sevm_lookup(cpu->vm, slot);
    if (!block || offset > block->size || length > block->size - offset)
        goto bounds;
    if (write && block->kind != SEVM_KIND_HEAP && length != 0) {
        if (block->kind == SEVM_KIND_CODE ||
            (block->kind == SEVM_KIND_DATA && block->module->readonly_count &&
             overlaps_readonly(block->module, offset, offset + length))) {
            *status = SEVM_ERR_READONLY_WRITE;
            return NULL;
        }
    }
#ifndef SEVM_NO_GC
    if (write && sevm_load_u32(&cpu->vm->gc.marking) && block->kind == SEVM_KIND_HEAP && block->u.layout)
        overwrite(cpu->vm, block, offset, length, locked);
#else
    (void)locked;
#endif
    return block->base + offset;
bounds:
    *status = SEVM_ERR_OUT_OF_BOUNDS;
    return NULL;
}

uint8_t* sevm_access(SEVMCpu* cpu, uint64_t ptr, uint64_t length, int write, SEVM_Status* status)
{
    return access_block(cpu, ptr, length, write, status, 0);
}

/* ---- Slot ids (lock held) ------------------------------------------------- */

static sevm_leaf* make_leaf(SEVM* vm, uint32_t slot)
{
    sevm_mid* mid = vm->root[ROOT_INDEX(slot)];
    sevm_leaf* leaf;
    if (!mid) {
        mid = (sevm_mid*)sevm_calloc(vm, sizeof *mid);
        if (!mid)
            return NULL;
        sevm_store_ptr(&vm->root[ROOT_INDEX(slot)], mid);
    }
    leaf = mid->leaves[MID_INDEX(slot)];
    if (!leaf) {
        leaf = (sevm_leaf*)sevm_calloc(vm, sizeof *leaf);
        if (!leaf)
            return NULL;
        sevm_store_ptr(&mid->leaves[MID_INDEX(slot)], leaf);
    }
    return leaf;
}

#define MIN_FREE_BEFORE_REUSE 1024u

static uint32_t take_slot(SEVM* vm)
{
    uint32_t slot;
    if (vm->free_count <= MIN_FREE_BEFORE_REUSE && vm->next_slot < vm->module_slot_floor)
        return make_leaf(vm, vm->next_slot) ? vm->next_slot++ : 0;
    slot = vm->free_head;
    if (slot) {
        vm->free_head = find_leaf(vm, slot)->next_free[LEAF_INDEX(slot)];
        if (!vm->free_head)
            vm->free_tail = 0;
        vm->free_count--;
    }
    return slot;
}

static void give_slot(SEVM* vm, uint32_t slot)
{
    find_leaf(vm, slot)->next_free[LEAF_INDEX(slot)] = 0;
    if (vm->free_tail)
        find_leaf(vm, vm->free_tail)->next_free[LEAF_INDEX(vm->free_tail)] = slot;
    else
        vm->free_head = slot;
    vm->free_tail = slot;
    vm->free_count++;
}

/* ---- Memory limit (lock held) ----------------------------------------------- */

/* The bookkeeping counts too, so that empty blocks are not free. */
static size_t cost(const sevm_block* b)
{
    return (size_t)b->size + sizeof *b;
}

/* Returns 0 if the block would exceed the limit. */
static int charge(SEVM* vm, uint64_t size)
{
    size_t limit = vm->config.memory_limit, total;
    if (size > SIZE_MAX - sizeof(sevm_block))
        return 0;
    total = (size_t)size + sizeof(sevm_block);
    if (vm->memory_used > SIZE_MAX - total ||
        (limit && (total > limit || vm->memory_used > limit - total)))
        return 0;
    vm->memory_used += total;
    return 1;
}

/* Lock held. Whether a CPU can hold raw guest pointers and change guest memory. */
static int is_active(const SEVMCpu* cpu)
{
#ifndef SEVM_NO_GC
    if (cpu->parked)
        return 0;
#endif
    return cpu->running && !cpu->blocking;
}

/* ---- Retirement ------------------------------------------------------------ */

/* Lock held. Unlinks every retired block that can be released now. */
static sevm_block* collect(SEVM* vm)
{
    uint32_t safe = vm->epoch;
    sevm_block **link = &vm->retired, *ready = NULL;
    if (!vm->retired)
        return NULL;
    if (vm->mutex) {
        const SEVMCpu* cpu;
        for (cpu = vm->cpus; cpu; cpu = cpu->next)
            if (is_active(cpu) && (int32_t)(cpu->observed_epoch - safe) < 0)
                safe = cpu->observed_epoch;
    }
    while (*link) {
        sevm_block* b = *link;
        if (b->pins == 0 && (int32_t)(safe - b->epoch) >= 0) {
            *link = b->next_retired;
            if (b->kind == SEVM_KIND_HEAP)
                vm->memory_used -= cost(b);
            if (b->release_slot)
                give_slot(vm, b->slot);
            b->next_retired = ready;
            ready = b;
        } else {
            link = &b->next_retired;
        }
    }
    return ready;
}

/* Lock not held, because handlers may call back into the API. */
static void release(SEVM* vm, sevm_block* list)
{
    while (list) {
        sevm_block* next = list->next_retired;
        if (list->kind == SEVM_KIND_MAPPED) {
            if (list->u.handler)
                list->u.handler(list->base, list->size);
        } else {
            sevm_free(vm, list->base);
        }
        sevm_free(vm, list);
        list = next;
    }
}

static void retire(SEVM* vm, SEVMCpu* cpu, sevm_block* block, int release_slot)
{
    uint32_t epoch = vm->epoch + 1;
    sevm_store_u32(&vm->epoch, epoch);
    block->epoch = epoch;
    block->retired = 1;
    block->release_slot = release_slot;
    block->next_retired = vm->retired;
    vm->retired = block;
    if (cpu)
        cpu->observed_epoch = epoch;
}

/* ---- Stopping all CPUs ---------------------------------------------------------- */

#ifndef SEVM_NO_GC

/* Lock held, but free for a while. */
static void wait_a_moment(SEVM* vm)
{
    int i;
    if (vm->config.mutex_wait) {
        vm->config.mutex_wait(vm->config.user, vm->mutex);
        return;
    }
    sevm_unlock(vm);
    for (i = 0; i < 100; i++) /* others need the lock too */
        sevm_load_u32(&vm->gc.stopping);
    sevm_lock(vm);
}

/* Lock held. After a CPU has stopped, or at the end of a collection. */
static void wake(SEVM* vm)
{
    if (vm->config.mutex_wake)
        vm->config.mutex_wake(vm->config.user, vm->mutex);
}

void sevm_await_collection(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    if (!vm->gc.stopping)
        return;
    cpu->parked = 1;
    wake(vm);
    while (vm->gc.stopping)
        wait_a_moment(vm);
    cpu->parked = 0;
    cpu->observed_epoch = vm->epoch;
}

static int others_active(const SEVMCpu* self)
{
    const SEVMCpu* cpu;
    for (cpu = self->vm->cpus; cpu; cpu = cpu->next)
        if (cpu != self && is_active(cpu))
            return 1;
    return 0;
}

void sevm_stop_others(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    if (!vm->mutex)
        return; /* only one CPU runs, but others can wait for it in a host function */
    sevm_await_collection(cpu);
    sevm_store_u32(&vm->gc.stopping, 1);
    while (others_active(cpu))
        wait_a_moment(vm);
}

void sevm_continue_others(SEVM* vm)
{
    if (!vm->mutex)
        return;
    sevm_store_u32(&vm->gc.stopping, 0);
    wake(vm);
}

#define AWAIT_COLLECTION(cpu) sevm_await_collection(cpu)
#define WAKE(vm) wake(vm)
#else
#define AWAIT_COLLECTION(cpu) ((void)0)
#define WAKE(vm) ((void)0)
#endif

void sevm_safepoint(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    sevm_block* list;
    if (sevm_load_u32(&vm->epoch) == cpu->observed_epoch && !SEVM_STOPPING(vm))
        return;
    sevm_lock(vm);
    AWAIT_COLLECTION(cpu);
    cpu->observed_epoch = vm->epoch;
    list = collect(vm);
    sevm_unlock(vm);
    release(vm, list);
}

void sevm_set_running(SEVMCpu* cpu, int running)
{
    SEVM* vm = cpu->vm;
    sevm_block* list;
    sevm_lock(vm);
#ifndef SEVM_NO_GC
    if (running) {
        sevm_await_collection(cpu);
    } else {
        cpu->in_call = cpu->state == SEVM_CPU_ACTIVE;
        wake(vm);
    }
#endif
    cpu->running = running;
    cpu->observed_epoch = vm->epoch;
    list = collect(vm);
    sevm_unlock(vm);
    release(vm, list);
}

void SEVM_EnterBlocking(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    sevm_block* list;
    sevm_lock(vm);
    cpu->blocking = 1;
    WAKE(vm);
    list = collect(vm);
    sevm_unlock(vm);
    release(vm, list);
}

void SEVM_ExitBlocking(SEVMCpu* cpu)
{
    sevm_lock(cpu->vm);
    AWAIT_COLLECTION(cpu);
    cpu->blocking = 0;
    cpu->observed_epoch = cpu->vm->epoch;
    sevm_unlock(cpu->vm);
}

/* ---- Publishing -------------------------------------------------------------- */

static sevm_block* make_block(SEVM* vm, uint32_t slot, sevm_kind kind, uint8_t* base,
                              uint32_t size, SEVMModule* module, SEVM_FreeMemHandler handler)
{
    sevm_block* b = (sevm_block*)sevm_calloc(vm, sizeof *b);
    if (b) {
        b->base = base;
        b->size = size;
        b->slot = slot;
        b->kind = kind;
        b->module = module;
        b->u.handler = handler;
    }
    return b;
}

static void set_entry(SEVM* vm, uint32_t slot, sevm_block* block)
{
    sevm_store_ptr(&find_leaf(vm, slot)->blocks[LEAF_INDEX(slot)], block);
}

/* Lock held. `slot` 0 picks a heap slot. Returns the slot, 0 on failure. */
static uint32_t publish_locked(SEVM* vm, uint32_t slot, sevm_block* block)
{
    if (!slot) {
        slot = take_slot(vm);
        if (!slot)
            return 0;
        vm->slot_count++;
    } else if (!make_leaf(vm, slot)) {
        return 0;
    }
    block->slot = slot;
    set_entry(vm, slot, block);
    return slot;
}

SEVM_Status sevm_publish(SEVM* vm, uint32_t slot, sevm_kind kind, uint8_t* base, uint32_t size,
                         SEVMModule* module, SEVM_FreeMemHandler handler)
{
    sevm_block* b = make_block(vm, slot, kind, base, size, module, handler);
    if (!b)
        return SEVM_ERR_OUT_OF_MEMORY;
    sevm_lock(vm);
    slot = publish_locked(vm, slot, b);
    sevm_unlock(vm);
    if (!slot) {
        sevm_free(vm, b);
        return SEVM_ERR_OUT_OF_MEMORY;
    }
    return SEVM_OK;
}

/* Only for module slots of a load that failed: nothing can refer to them. */
void sevm_withdraw_now(SEVM* vm, uint32_t slot)
{
    sevm_block* b;
    sevm_lock(vm);
    b = sevm_lookup(vm, slot);
    if (b)
        set_entry(vm, slot, NULL);
    sevm_unlock(vm);
    sevm_free(vm, b);
}

/* `size` is charged already. `layout` 0: not for the collector. */
static uint64_t alloc_charged(SEVM* vm, uint64_t size, uint64_t layout)
{
    uint8_t* base;
    sevm_block* b;
    uint32_t slot;
    base = (uint8_t*)sevm_calloc(vm, size ? (size_t)size : 1);
    b = base ? make_block(vm, 0, SEVM_KIND_HEAP, base, (uint32_t)size, NULL, NULL) : NULL;
    sevm_lock(vm);
#ifndef SEVM_NO_GC
    if (b && layout) {
        b->u.layout = layout;
        b->mark = vm->gc.mark;
    }
#endif
    slot = b ? publish_locked(vm, 0, b) : 0;
    if (!slot)
        vm->memory_used -= (size_t)size + sizeof *b;
#ifndef SEVM_NO_GC
    else if (layout) {
        vm->gc.bytes += size + SEVM_GC_OVERHEAD;
        vm->gc.fresh += size + SEVM_GC_OVERHEAD;
        vm->gc.objects++;
    }
#else
    (void)layout;
#endif
    sevm_unlock(vm);
    if (!slot) {
        sevm_free(vm, base);
        sevm_free(vm, b);
        return 0;
    }
    return SEVM_MAKE_PTR(slot, 0);
}

uint64_t sevm_mem_alloc(SEVM* vm, uint64_t size)
{
    int charged;
    if (size > UINT32_MAX)
        return 0;
    sevm_lock(vm);
    charged = charge(vm, size);
    sevm_unlock(vm);
    return charged ? alloc_charged(vm, size, 0) : 0;
}

SEVM_Status sevm_mem_free(SEVM* vm, SEVMCpu* cpu, uint64_t ptr)
{
    uint32_t slot = SEVM_PTR_SLOT(ptr);
    sevm_block *b, *list;
    if (ptr == 0)
        return SEVM_OK;
    sevm_lock(vm);
    b = sevm_lookup(vm, slot);
    if (!b || SEVM_PTR_OFFSET(ptr) != 0 ||
        (b->kind != SEVM_KIND_HEAP && b->kind != SEVM_KIND_MAPPED)) {
        sevm_unlock(vm);
        return SEVM_ERR_OUT_OF_BOUNDS;
    }
    set_entry(vm, slot, NULL);
    vm->slot_count--;
#ifndef SEVM_NO_GC
    if (b->mark) {
        sevm_gc_forget(vm, b);
        vm->gc.bytes -= (uint64_t)b->size + SEVM_GC_OVERHEAD;
        vm->gc.objects--;
    }
#endif
    retire(vm, cpu, b, 1);
    list = collect(vm);
    sevm_unlock(vm);
    release(vm, list);
    return SEVM_OK;
}

SEVM_Status sevm_mem_realloc(SEVM* vm, SEVMCpu* cpu, uint64_t ptr, uint64_t size, uint64_t* out)
{
    uint32_t slot = SEVM_PTR_SLOT(ptr);
    sevm_block *old, *b, *list;
    uint8_t* base;
    *out = 0;
    if (ptr == 0) {
        *out = sevm_mem_alloc(vm, size);
        return SEVM_OK;
    }
    sevm_lock(vm);
    old = sevm_lookup(vm, slot);
    if (!old || SEVM_PTR_OFFSET(ptr) != 0 || old->kind != SEVM_KIND_HEAP) {
        sevm_unlock(vm);
        return SEVM_ERR_OUT_OF_BOUNDS;
    }
    if (size > UINT32_MAX || !charge(vm, size)) { /* the old block counts until it is released */
        sevm_unlock(vm);
        return SEVM_OK;
    }
    /* The lock stays held so that two REALLOCs of one slot cannot interleave. */
    base = (uint8_t*)sevm_calloc(vm, size ? (size_t)size : 1);
    b = base ? make_block(vm, slot, SEVM_KIND_HEAP, base, (uint32_t)size, NULL, NULL) : NULL;
    if (!b) {
        vm->memory_used -= (size_t)size + sizeof *b;
        sevm_unlock(vm);
        sevm_free(vm, base);
        return SEVM_OK;
    }
#ifndef SEVM_NO_GC
    if (old->mark) {
        b->mark = old->mark;
        b->u.layout = old->u.layout;
        vm->gc.bytes = vm->gc.bytes - old->size + size;
        sevm_gc_replace(vm, old, b);
    }
#endif
    memcpy(base, old->base, old->size < size ? old->size : (size_t)size);
    set_entry(vm, slot, b);
    retire(vm, cpu, old, 0);
    list = collect(vm);
    sevm_unlock(vm);
    release(vm, list);
    *out = ptr;
    return SEVM_OK;
}

#ifndef SEVM_NO_GC

int sevm_charge(SEVM* vm, uint64_t size)
{
    return charge(vm, size);
}

uint64_t sevm_mem_alloc_charged(SEVM* vm, uint64_t size, uint64_t layout)
{
    return alloc_charged(vm, size, layout);
}

void sevm_release(SEVM* vm, sevm_block* list)
{
    release(vm, list);
}

/* A unit of work is eight ids, or half of an object that goes. */
sevm_block* sevm_sweep(SEVM* vm, SEVMCpu* cpu, uint64_t* work)
{
    uint32_t epoch = vm->epoch + 1, mark = vm->gc.mark, slot = vm->gc.sweep_slot;
    uint64_t released = 0, done = 0, limit = *work > UINT64_MAX / 8 ? UINT64_MAX : *work * 8;
    while (slot < vm->next_slot && done < limit) {
        sevm_leaf* leaf = find_leaf(vm, slot);
        uint32_t end = (slot | (SEVM_LEAF_SIZE - 1u)) + 1;
        if (end > vm->next_slot || end == 0)
            end = vm->next_slot;
        for (; leaf && slot < end && done < limit; slot++) {
            sevm_block* b = leaf->blocks[LEAF_INDEX(slot)];
            done++;
            if (!b || b->mark == 0 || b->mark == mark)
                continue;
            sevm_store_ptr(&leaf->blocks[LEAF_INDEX(slot)], NULL);
            vm->gc.bytes -= (uint64_t)b->size + SEVM_GC_OVERHEAD;
            b->epoch = epoch;
            b->retired = 1;
            b->release_slot = 1;
            b->next_retired = vm->retired;
            vm->retired = b;
            released++;
            done += 16;
        }
        if (!leaf)
            slot = end;
    }
    vm->gc.sweep_slot = slot;
    *work -= done / 8 < *work ? done / 8 : *work;
    if (!released)
        return NULL;
    vm->gc.objects -= released;
    vm->slot_count -= (uint32_t)released;
    sevm_store_u32(&vm->epoch, epoch);
    cpu->observed_epoch = epoch;
    return collect(vm);
}

#endif

void sevm_memory_destroy(SEVM* vm)
{
    uint32_t i, j, k;
    sevm_block* list = vm->retired;
    vm->retired = NULL;
    release(vm, list);
    for (i = 0; i < SEVM_ROOT_SIZE; i++) {
        sevm_mid* mid = vm->root[i];
        if (!mid)
            continue;
        for (j = 0; j < SEVM_MID_SIZE; j++) {
            sevm_leaf* leaf = mid->leaves[j];
            if (!leaf)
                continue;
            for (k = 0; k < SEVM_LEAF_SIZE; k++) {
                sevm_block* b = leaf->blocks[k];
                if (!b)
                    continue;
                if (b->kind == SEVM_KIND_CODE || b->kind == SEVM_KIND_DATA) {
                    sevm_free(vm, b); /* the module owns the memory */
                } else {
                    b->next_retired = NULL;
                    release(vm, b);
                }
            }
            sevm_free(vm, leaf);
        }
        sevm_free(vm, mid);
        vm->root[i] = NULL;
    }
}

/* ---- Public API ---------------------------------------------------------------- */

/* A CPU that is not running is invisible to the reclaimer, so host access
 * through it must hold the lock while it touches the memory. */
static int guard(SEVMCpu* cpu)
{
    if (cpu->running && !cpu->blocking)
        return 0;
    sevm_lock(cpu->vm);
    return 1;
}

static void unguard(SEVMCpu* cpu, int locked)
{
    if (locked)
        sevm_unlock(cpu->vm);
}

static SEVM_Status access_error(SEVMCpu* cpu, uint64_t ptr, uint64_t length, SEVM_Status status)
{
    return sevm_cpu_error(cpu, status, "cannot access %llu bytes at 0x%08X:0x%08X",
                          (unsigned long long)length, (unsigned)SEVM_PTR_SLOT(ptr),
                          (unsigned)SEVM_PTR_OFFSET(ptr));
}

uint64_t SEVM_AllocMem(SEVMCpu* cpu, uint32_t size)
{
    return sevm_mem_alloc(cpu->vm, size);
}

uint64_t SEVM_ReAllocMem(SEVMCpu* cpu, uint64_t ptr, uint32_t size)
{
    uint64_t out;
    SEVM_Status s = sevm_mem_realloc(cpu->vm, NULL, ptr, size, &out);
    if (s != SEVM_OK)
        access_error(cpu, ptr, 0, s);
    return out;
}

SEVM_Status SEVM_FreeMem(SEVMCpu* cpu, uint64_t ptr)
{
    SEVM_Status s = sevm_mem_free(cpu->vm, NULL, ptr);
    return s == SEVM_OK ? s : access_error(cpu, ptr, 0, s);
}

uint32_t SEVM_GetMemSize(SEVMCpu* cpu, uint64_t ptr)
{
    uint32_t slot = SEVM_PTR_SLOT(ptr), size = 0;
    int locked;
    const sevm_block* b;
    if (slot == SEVM_SLOT_STACK)
        return cpu->stack_size;
    locked = guard(cpu);
    b = sevm_lookup(cpu->vm, slot);
    if (b)
        size = b->size;
    unguard(cpu, locked);
    return size;
}

uint32_t SEVM_MemMap(SEVM* vm, void* ptr, uint32_t length, SEVM_FreeMemHandler handler)
{
    sevm_block* b;
    uint32_t slot;
    if (!vm || !ptr)
        return 0;
    b = make_block(vm, 0, SEVM_KIND_MAPPED, (uint8_t*)ptr, length, NULL, handler);
    if (!b)
        return 0;
    sevm_lock(vm);
    slot = publish_locked(vm, 0, b);
    sevm_unlock(vm);
    if (!slot)
        sevm_free(vm, b);
    return slot;
}

uint32_t SEVM_GetMemSlotCount(SEVMCpu* cpu)
{
    uint32_t n;
    sevm_lock(cpu->vm);
    n = cpu->vm->slot_count;
    sevm_unlock(cpu->vm);
    return n;
}

uint32_t SEVM_GetMemNextSlotID(SEVMCpu* cpu, uint32_t current_id)
{
    SEVM* vm = cpu->vm;
    uint32_t id = current_id, found = 0;
    sevm_lock(vm);
    while (id != UINT32_MAX) {
        id++;
        if (id < SEVM_SLOT_FIRST_HEAP)
            id = SEVM_SLOT_FIRST_HEAP;
        if (id >= vm->next_slot && id < vm->module_slot_floor)
            id = vm->module_slot_floor;
        if (sevm_lookup(vm, id)) {
            found = id;
            break;
        }
    }
    sevm_unlock(vm);
    return found;
}

const void* SEVM_GetMemValuePtr(SEVMCpu* cpu, uint64_t ptr)
{
    SEVM_Status s = SEVM_OK;
    int locked = guard(cpu);
    const void* p = access_block(cpu, ptr, 0, 0, &s, locked);
    unguard(cpu, locked);
    if (!p)
        access_error(cpu, ptr, 0, s);
    return p;
}

void* SEVM_GetMemValuePtrMut(SEVMCpu* cpu, uint64_t ptr, uint32_t length)
{
    SEVM_Status s = SEVM_OK;
    int locked = guard(cpu);
    void* p = access_block(cpu, ptr, length, 1, &s, locked);
    unguard(cpu, locked);
    if (!p)
        access_error(cpu, ptr, length, s);
    return p;
}

SEVM_Status SEVM_GetMemValuePtrWrite(SEVMCpu* cpu, uint64_t ptr, uint32_t length, uint8_t* rec_ptr)
{
    SEVM_Status s = SEVM_OK;
    int locked = guard(cpu);
    const uint8_t* p = access_block(cpu, ptr, length, 0, &s, locked);
    if (p && length)
        memcpy(rec_ptr, p, length);
    unguard(cpu, locked);
    return p ? SEVM_OK : access_error(cpu, ptr, length, s);
}

SEVM_Status SEVM_WriteMemValuePtr(SEVMCpu* cpu, uint64_t vmptr, const void* ptr, uint32_t length)
{
    SEVM_Status s = SEVM_OK;
    int locked = guard(cpu);
    uint8_t* p = access_block(cpu, vmptr, length, 1, &s, locked);
    if (p && length)
        memcpy(p, ptr, length);
    unguard(cpu, locked);
    return p ? SEVM_OK : access_error(cpu, vmptr, length, s);
}

SEVM_Status SEVM_PinMem(SEVMCpu* cpu, uint64_t ptr, uint32_t length, int32_t writable,
                        void** out_host, SEVMPin** out_pin)
{
    SEVM_Status s = SEVM_OK;
    uint8_t* p;
    *out_host = NULL;
    *out_pin = NULL;
    sevm_lock(cpu->vm);
    p = access_block(cpu, ptr, length, writable, &s, 1);
    if (p && SEVM_PTR_SLOT(ptr) != SEVM_SLOT_STACK) { /* the stack lives as long as the CPU */
        *out_pin = sevm_lookup(cpu->vm, SEVM_PTR_SLOT(ptr));
        (*out_pin)->pins++;
    }
    sevm_unlock(cpu->vm);
    *out_host = p;
    return p ? SEVM_OK : access_error(cpu, ptr, length, s);
}

void SEVM_UnpinMem(SEVMCpu* cpu, SEVMPin* pin)
{
    sevm_block* list;
    if (!pin)
        return;
    sevm_lock(cpu->vm);
    pin->pins--;
    list = pin->retired && pin->pins == 0 ? collect(cpu->vm) : NULL;
    sevm_unlock(cpu->vm);
    release(cpu->vm, list);
}
