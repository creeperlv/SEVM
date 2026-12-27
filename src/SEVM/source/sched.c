#include "internal.h"

#include <string.h>

/* Threads of the guest without threads of the system. Each is a CPU, and one host thread runs a slice
 * of each in turn. A syscall that has to wait notes in its CPU what it waits for, and yields. Whoever
 * brings about the event grants it to the thread that has waited longest, so no thread is passed over.
 *
 * All of this is only used by one host thread at a time, so nothing here is locked. The numbers and
 * results of the syscalls are those of sevm-urt, see docs/Tools/URT-SYSCALLS.md. */

#ifdef SEVM_NO_SCHEDULER

SEVM_Status SEVM_EnableEmulatedThreads(SEVM* vm, const SEVM_ThreadConfig* config)
{
    (void)config;
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT, "this library was built without emulated threads");
}

SEVM_Status SEVM_RunThreads(SEVM* vm, uint64_t rounds)
{
    (void)vm;
    (void)rounds;
    return SEVM_ERR_INVALID_ARGUMENT;
}

int32_t SEVM_GetThreadId(const SEVMCpu* cpu)
{
    (void)cpu;
    return 0;
}

SEVM_Status SEVM_EndThreads(SEVMCpu* cpu, int64_t exit_code)
{
    (void)cpu;
    (void)exit_code;
    return SEVM_HALTED;
}

#else

#define DEFAULT_SLICE 1000u
#define DEFAULT_MAX_THREADS 256u
#define MAX_OBJECTS 65536u
#define MAX_THREAD_STACK (16u << 20)
#define LONGEST_SLEEP 20000000 /* nanoseconds; SEVM_RequestStop is noticed after it */
#define NEVER INT64_MAX
#define HOST_ID 1

enum { E_AGAIN = 11, E_NOMEM = 12, E_BUSY = 16, E_INVAL = 22, E_PERM = 1, E_DEADLK = 35, E_NOSYS = 38,
       E_OVERFLOW = 75, E_TIMEDOUT = 110, E_IO = 5 };

typedef enum { THREAD = 1, MUTEX, COND, RWLOCK, SEM, TLS } object_kind;
enum { WAIT_MUTEX = 1, WAIT_COND, WAIT_READ, WAIT_WRITE, WAIT_SEM, WAIT_JOIN, WAIT_SLEEP };

struct sevm_object {
    object_kind kind;
    int32_t handle;
    uint32_t waiters;
    uint64_t owner; /* serial of the CPU: mutex, writer of a rwlock */
    uint32_t count; /* mutex: how often; rwlock: readers; semaphore: its value */
    int recursive;
    SEVMCpu* cpu; /* thread: NULL after its end */
    int done, detached, joining;
    int64_t result;
};

/* ---- Handles ------------------------------------------------------------------- */

/* generation << 20 | index, so a stale one is recognised. Index 0 is never used, index 1 is kept for
 * a CPU of the host, so that the main thread has the id 1 as in sevm-urt. */
#define INDEX_BITS 20
#define INDEX_MASK ((1u << INDEX_BITS) - 1)

static sevm_object* new_object(SEVM* vm, object_kind kind, uint32_t index, int32_t* error)
{
    sevm_threads* t = &vm->threads;
    sevm_object* o;
    *error = -E_NOMEM;
    if (!t->slot_count || (!index && !t->free_slot)) {
        uint32_t n = t->slot_count ? t->slot_count * 2 : 32, i;
        struct sevm_object_slot* p;
        if (n > MAX_OBJECTS) {
            *error = -E_AGAIN;
            return NULL;
        }
        p = (struct sevm_object_slot*)sevm_calloc(vm, n * sizeof *p);
        if (!p)
            return NULL;
        if (t->slot_count)
            memcpy(p, t->slots, t->slot_count * sizeof *p);
        for (i = n; i-- > (t->slot_count ? t->slot_count : HOST_ID + 1);) {
            p[i].next_free = t->free_slot;
            t->free_slot = i;
        }
        sevm_free(vm, t->slots);
        t->slots = p;
        t->slot_count = n;
    }
    o = (sevm_object*)sevm_calloc(vm, sizeof *o);
    if (!o)
        return NULL;
    if (!index) {
        index = t->free_slot;
        t->free_slot = t->slots[index].next_free;
    }
    t->slots[index].object = o;
    o->kind = kind;
    o->handle = (int32_t)(t->slots[index].generation << INDEX_BITS | index);
    return o;
}

static void free_object(SEVM* vm, sevm_object* o)
{
    sevm_threads* t = &vm->threads;
    uint32_t index = (uint32_t)o->handle & INDEX_MASK;
    t->slots[index].object = NULL;
    if (index != HOST_ID) {
        t->slots[index].generation = (t->slots[index].generation + 1) & 0x7FFu;
        t->slots[index].next_free = t->free_slot;
        t->free_slot = index;
    }
    sevm_free(vm, o);
}

static sevm_object* find(const SEVM* vm, uint64_t handle, object_kind kind)
{
    const sevm_threads* t = &vm->threads;
    uint32_t index = (uint32_t)handle & INDEX_MASK;
    sevm_object* o = handle <= INT32_MAX && index < t->slot_count ? t->slots[index].object : NULL;
    return o && (uint64_t)o->handle == handle && o->kind == kind ? o : NULL;
}

/* ---- Time ------------------------------------------------------------------------ */

static int64_t now(const SEVM* vm)
{
    return vm->threads.config.clock ? vm->threads.config.clock(vm->threads.config.user) : 0;
}

static int64_t deadline_after(const SEVM* vm, uint64_t ns)
{
    int64_t start = now(vm);
    if (ns > INT64_MAX)
        ns = 0;
    if (start < 0)
        start = 0;
    return (int64_t)ns >= NEVER - start ? NEVER : start + (int64_t)ns;
}

/* ---- Waiting ----------------------------------------------------------------------- */

/* The thread that has waited longest for `o`, NULL if there is none. */
static SEVMCpu* first_waiter(const SEVM* vm, const sevm_object* o)
{
    SEVMCpu *cpu, *first = NULL;
    if (!o->waiters)
        return NULL;
    for (cpu = vm->cpus; cpu; cpu = cpu->next)
        if (cpu->wait.kind && !cpu->wait.granted && cpu->wait.on == o &&
            (!first || cpu->wait.since < first->wait.since))
            first = cpu;
    return first;
}

/* It is not among the waiters of its object any more. The result stays in cpu->wait. */
static void leave(SEVMCpu* cpu)
{
    if (cpu->wait.on)
        cpu->wait.on->waiters--;
    if (cpu->wait.mutex)
        cpu->wait.mutex->waiters--;
    cpu->wait.on = cpu->wait.mutex = NULL;
}

static void grant(SEVMCpu* cpu)
{
    leave(cpu);
    cpu->wait.granted = 1;
}

static void give_mutex(SEVM* vm, sevm_object* m)
{
    SEVMCpu* next = first_waiter(vm, m);
    m->owner = next ? next->serial : 0;
    m->count = 0;
    if (next) {
        m->count = next->wait.count;
        grant(next);
    }
}

/* A condition has been signalled, or its time is over: the mutex comes next. */
static void wait_for_mutex(SEVMCpu* cpu, int64_t result)
{
    sevm_wait* w = &cpu->wait;
    sevm_object* m = w->mutex;
    w->on->waiters--;
    w->on = m;
    w->mutex = NULL;
    w->kind = WAIT_MUTEX;
    w->since = ++cpu->vm->threads.next_wait;
    w->deadline = NEVER;
    w->result = result;
    if (!m->owner)
        give_mutex(cpu->vm, m);
}

/* Lets those in who can enter now. */
static void give_rwlock(SEVM* vm, sevm_object* l)
{
    SEVMCpu* next;
    while (!l->owner && (next = first_waiter(vm, l)) != NULL) {
        if (next->wait.kind == WAIT_WRITE) {
            if (l->count)
                return;
            l->owner = next->serial;
        } else {
            l->count++;
        }
        grant(next);
    }
}

void sevm_stop_waiting(SEVMCpu* cpu)
{
    sevm_object* o = cpu->wait.on;
    uint8_t kind = cpu->wait.kind;
    if (!kind)
        return;
    leave(cpu);
    memset(&cpu->wait, 0, sizeof cpu->wait);
    if (kind == WAIT_JOIN && o)
        o->joining = 0;
    if (kind == WAIT_WRITE && o)
        give_rwlock(cpu->vm, o); /* readers behind it */
}

int sevm_ready(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    sevm_wait* w = &cpu->wait;
    sevm_frame* f = cpu->frame;
    int64_t result;
    uint64_t out;
    if (sevm_load_u32(&vm->stop)) { /* the first safepoint ends it */
        sevm_stop_waiting(cpu);
        return 1;
    }
    if (!w->granted) {
        if (w->deadline == NEVER || now(vm) < w->deadline)
            return 0;
        if (w->kind == WAIT_COND) {
            wait_for_mutex(cpu, -E_TIMEDOUT);
            if (!w->granted)
                return 0;
        } else {
            w->result = w->kind == WAIT_SLEEP ? 0 : -E_TIMEDOUT;
        }
    }
    result = w->result;
    out = w->out;
    sevm_stop_waiting(cpu);
    if (out && SEVM_SetMemValue_uint64(cpu, out, (uint64_t)result) != SEVM_OK) {
        cpu->error[0] = 0;
        result = -E_INVAL; /* another thread released the memory */
    } else if (out) {
        result = 0;
    }
    /* The instruction before the current one is the syscall; byte 2 is its result register. */
    f->r[f->module->code[f->pc - 8 + 2]] = (uint64_t)result;
    return 1;
}

/* Ends the handler that calls it. */
static SEVM_Status begin_wait(SEVMCpu* cpu, uint8_t kind, sevm_object* on, sevm_object* mutex, int64_t deadline)
{
    sevm_wait* w = &cpu->wait;
    if (cpu->no_yield)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "a thread cannot wait inside of a call from a host function");
    memset(w, 0, sizeof *w);
    w->kind = kind;
    w->on = on;
    w->mutex = mutex;
    w->deadline = deadline;
    w->since = ++cpu->vm->threads.next_wait;
    if (on)
        on->waiters++;
    if (mutex)
        mutex->waiters++;
    return SEVM_YIELDED;
}

/* ---- Threads ------------------------------------------------------------------------- */

/* The object of the calling thread. CPUs of the host get one when they need it. */
static sevm_object* self(SEVMCpu* cpu, int32_t* error)
{
    if (!cpu->thread) {
        const sevm_threads* t = &cpu->vm->threads;
        int taken = t->slot_count && t->slots[HOST_ID].object;
        cpu->thread = new_object(cpu->vm, THREAD, taken ? 0 : HOST_ID, error);
        if (cpu->thread)
            cpu->thread->cpu = cpu;
    }
    return cpu->thread;
}

void sevm_thread_gone(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    sevm_stop_waiting(cpu);
    if (vm->threads.cursor == cpu)
        vm->threads.cursor = cpu->next;
    if (cpu->guest_thread)
        vm->threads.count--;
    if (cpu->thread) {
        SEVMCpu* joiner;
        cpu->thread->cpu = NULL;
        while (!cpu->thread->done && (joiner = first_waiter(vm, cpu->thread)) != NULL) {
            joiner->wait.out = 0; /* it was removed, so there is no result */
            joiner->wait.result = -E_IO;
            grant(joiner);
        }
        if (!cpu->guest_thread || !cpu->thread->done)
            free_object(vm, cpu->thread);
    }
    sevm_free(vm, cpu->tls);
}

void sevm_threads_destroy(SEVM* vm)
{
    uint32_t i;
    for (i = 0; i < vm->threads.slot_count; i++)
        sevm_free(vm, vm->threads.slots[i].object);
    sevm_free(vm, vm->threads.slots);
}

/* The function of a guest thread has returned, or trapped. */
static void end_thread(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    sevm_object* o = cpu->thread;
    SEVMCpu* joiner = first_waiter(vm, o);
    o->done = 1;
    o->result = cpu->exit_code;
    SEVM_DestroyVM_CPU(cpu);
    if (joiner) {
        joiner->wait.result = o->result;
        grant(joiner);
        if (!joiner->wait.out)
            joiner->wait.result = 0;
    }
    if (joiner || o->detached)
        free_object(vm, o);
}

static void remove_threads(SEVM* vm)
{
    SEVMCpu *cpu = vm->cpus, *next;
    uint32_t i;
    for (; cpu; cpu = next) {
        next = cpu->next;
        if (cpu->guest_thread && !cpu->run_depth)
            SEVM_DestroyVM_CPU(cpu);
    }
    for (i = 0; i < vm->threads.slot_count; i++) { /* ended, but not joined */
        sevm_object* o = vm->threads.slots[i].object;
        if (o && o->kind == THREAD && !o->cpu)
            free_object(vm, o);
    }
}

/* ---- The scheduler ------------------------------------------------------------------------ */

/* After a turn of `cpu`. `primary` NULL: SEVM_RunThreads. Returns the status of a trap. */
static SEVM_Status settle(SEVM* vm, SEVMCpu* cpu, SEVMCpu* primary)
{
    sevm_threads* t = &vm->threads;
    SEVM_Status s;
    if (cpu->state == SEVM_CPU_TRAPPED) {
        s = cpu->status;
        t->ending = 0;
        if (cpu->thread)
            sevm_vm_error(vm, s, "thread %d: %.480s", (int)cpu->thread->handle, cpu->error);
        else
            sevm_vm_error(vm, s, "%.500s", cpu->error);
        if (primary && cpu != primary && primary->state == SEVM_CPU_ACTIVE) {
            /* The panic handler has been called for `cpu`. */
            sevm_stop_waiting(primary);
            sevm_cpu_error(primary, s, "%.500s", vm->error);
            primary->state = SEVM_CPU_TRAPPED;
            primary->status = s;
            if (cpu->thrown.uncaught) { /* `cpu` is about to go */
                sevm_free(vm, primary->thrown.text);
                primary->thrown = cpu->thrown;
                memset(&cpu->thrown, 0, sizeof cpu->thrown);
            }
        }
        remove_threads(vm);
        return s;
    }
    if (t->ending) {
        t->ending = 0;
        remove_threads(vm); /* `cpu` can be one */
        for (cpu = vm->cpus; cpu; cpu = cpu->next) {
            if (cpu->state == SEVM_CPU_ACTIVE && !cpu->run_depth && (!primary || cpu == primary)) {
                sevm_stop_waiting(cpu);
                sevm_finish(cpu, (uint64_t)t->end_code);
            }
        }
    } else if (cpu->guest_thread && cpu->state == SEVM_CPU_IDLE) {
        end_thread(cpu);
    }
    return SEVM_OK;
}

typedef struct round_result {
    uint32_t active, ran;
    int64_t deadline; /* the first of those that wait */
} round_result;

static int takes_part(const SEVMCpu* cpu, const SEVMCpu* primary)
{
    return cpu->state == SEVM_CPU_ACTIVE && !cpu->run_depth && (!primary || cpu == primary || cpu->guest_thread);
}

/* One slice of every CPU. New ones have their turn too, but not without end, if each of them starts
 * another. A host function can run a round inside of this one. */
static SEVM_Status run_round(SEVM* vm, SEVMCpu* primary, round_result* result)
{
    sevm_threads* t = &vm->threads;
    uint64_t last = vm->next_serial + t->config.max_threads;
    SEVMCpu* cpu;
    memset(result, 0, sizeof *result);
    result->deadline = NEVER;
    t->cursor = vm->cpus;
    while ((cpu = t->cursor) != NULL && cpu->serial <= last) {
        if (takes_part(cpu, primary)) {
            result->active++;
            if (!cpu->wait.kind || sevm_ready(cpu)) {
                SEVM_Status s;
                result->ran++;
                sevm_run(cpu, t->config.slice, 0);
                s = settle(vm, cpu, primary);
                if (s != SEVM_OK)
                    return s;
                if (primary && primary->state != SEVM_CPU_ACTIVE)
                    break;
            } else if (cpu->wait.deadline < result->deadline) {
                result->deadline = cpu->wait.deadline;
            }
        }
        if (t->cursor == cpu) /* otherwise it was destroyed, and the cursor is at the next one */
            t->cursor = cpu->next;
    }
    return SEVM_OK;
}

static void sleep_until(SEVM* vm, int64_t deadline)
{
    int64_t left = deadline - now(vm);
    if (left > 0 && vm->threads.config.sleep)
        vm->threads.config.sleep(vm->threads.config.user, left < LONGEST_SLEEP ? left : LONGEST_SLEEP);
}

SEVM_Status sevm_run_with_threads(SEVMCpu* cpu)
{
    SEVM* vm = cpu->vm;
    round_result r;
    vm->threads.loops++;
    while (cpu->state == SEVM_CPU_ACTIVE) {
        if (run_round(vm, cpu, &r) != SEVM_OK || r.ran)
            continue;
        if (r.deadline != NEVER) {
            sleep_until(vm, r.deadline);
        } else {
            sevm_trap(cpu, SEVM_ERR_TRAP, "deadlock: every thread waits for another one");
            settle(vm, cpu, cpu);
        }
    }
    vm->threads.loops--;
    return cpu->state == SEVM_CPU_TRAPPED ? cpu->status : SEVM_HALTED;
}

SEVM_Status SEVM_RunThreads(SEVM* vm, uint64_t rounds)
{
    SEVM_Status s = SEVM_OK;
    round_result r;
    uint64_t i;
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    if (!vm->threads.enabled)
        return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT, "call SEVM_EnableEmulatedThreads first");
    vm->threads.loops++;
    for (i = 0; s == SEVM_OK && (!rounds || i < rounds); i++) {
        s = run_round(vm, NULL, &r);
        if (s != SEVM_OK)
            break;
        if (!r.active)
            s = SEVM_HALTED;
        else if (!r.ran && (rounds || r.deadline == NEVER))
            s = SEVM_YIELDED;
        else if (!r.ran)
            sleep_until(vm, r.deadline);
    }
    vm->threads.loops--;
    return s;
}

int32_t SEVM_GetThreadId(const SEVMCpu* cpu)
{
    return cpu && cpu->thread ? cpu->thread->handle : 0;
}

SEVM_Status SEVM_EndThreads(SEVMCpu* cpu, int64_t exit_code)
{
    if (cpu && cpu->vm->threads.loops) {
        cpu->vm->threads.ending = 1;
        cpu->vm->threads.end_code = exit_code;
    }
    return SEVM_HALTED;
}

/* ---- Syscalls: threads ---------------------------------------------------------------------- */

static int64_t create(SEVMCpu* cpu, const uint64_t* a)
{
    SEVM* vm = cpu->vm;
    sevm_threads* t = &vm->threads;
    uint64_t stack = a[2] ? a[2] : cpu->stack_size;
    SEVM_PanicHandler panic;
    SEVM_Status s;
    SEVMCpu* c;
    int32_t error;
    if (stack > MAX_THREAD_STACK && a[2])
        return -E_INVAL;
    if (t->count >= t->config.max_threads)
        return -E_AGAIN;
    if (SEVM_PrepareCallEx(vm, (uint32_t)stack, &c) != SEVM_OK)
        return -E_NOMEM;
    c->host->r[0] = a[1];
    panic = vm->panic;
    vm->panic = NULL; /* no memory for the first frame is not a failure of a guest */
    s = SEVM_BeginCall(c, a[0]);
    vm->panic = panic;
    if (s == SEVM_ERR_OUT_OF_MEMORY) {
        SEVM_DestroyVM_CPU(c);
        return -E_NOMEM;
    }
    if (s != SEVM_OK) {
        sevm_trap(cpu, SEVM_ERR_TRAP, "cannot start a thread: %.400s", c->error);
        SEVM_DestroyVM_CPU(c);
        return 0;
    }
    c->thread = new_object(vm, THREAD, 0, &error);
    if (!c->thread) {
        SEVM_DestroyVM_CPU(c);
        return error;
    }
    c->thread->cpu = c;
    c->guest_thread = 1;
    t->count++;
    return c->thread->handle;
}

static sevm_object* joinable(const SEVM* vm, uint64_t handle)
{
    sevm_object* o = find(vm, handle, THREAD);
    return o && (o->done || (o->cpu && o->cpu->guest_thread)) && !o->detached && !o->joining ? o : NULL;
}

static SEVM_Status join(SEVMCpu* cpu, const uint64_t* a, uint64_t* ret)
{
    sevm_object* o = joinable(cpu->vm, a[0]);
    SEVM_Status s = SEVM_OK;
    if (a[1] && !sevm_access(cpu, a[1], 8, 1, &s))
        return sevm_trap(cpu, s, "thread.join: 8 bytes at 0x%08X:0x%08X are not writable",
                         (unsigned)SEVM_PTR_SLOT(a[1]), (unsigned)SEVM_PTR_OFFSET(a[1]));
    if (cpu->thread && a[0] == (uint64_t)cpu->thread->handle) {
        *ret = (uint64_t)(int64_t)-E_DEADLK;
        return SEVM_OK;
    }
    if (!o) {
        *ret = (uint64_t)(int64_t)-E_INVAL;
        return SEVM_OK;
    }
    if (!o->done) {
        s = begin_wait(cpu, WAIT_JOIN, o, NULL, NEVER);
        if (s == SEVM_YIELDED) {
            o->joining = 1;
            cpu->wait.out = a[1];
        }
        return s;
    }
    if (a[1])
        SEVM_SetMemValue_uint64(cpu, a[1], (uint64_t)o->result);
    free_object(cpu->vm, o);
    *ret = 0;
    return SEVM_OK;
}

static int64_t detach(SEVM* vm, uint64_t handle)
{
    sevm_object* o = joinable(vm, handle);
    if (!o)
        return -E_INVAL;
    if (o->done)
        free_object(vm, o);
    else
        o->detached = 1;
    return 0;
}

/* ---- Syscalls: objects that threads wait for ---------------------------------------------------- */

static int64_t create_sync(SEVM* vm, object_kind kind, uint32_t count, int recursive)
{
    int32_t error;
    sevm_object* o = new_object(vm, kind, 0, &error);
    if (!o)
        return error;
    o->count = count;
    o->recursive = recursive;
    return o->handle;
}

static int64_t destroy_sync(SEVM* vm, uint64_t handle, object_kind kind)
{
    sevm_object* o = find(vm, handle, kind);
    if (!o)
        return -E_INVAL;
    if (o->waiters || o->owner || (kind == RWLOCK && o->count))
        return -E_BUSY;
    free_object(vm, o);
    return 0;
}

/* `ns` NULL: no time limit. The result, or that of begin_wait in *s. */
static int64_t wait_for(SEVMCpu* cpu, uint8_t kind, sevm_object* on, sevm_object* mutex, const uint64_t* ns,
                        SEVM_Status* s)
{
    int64_t deadline = ns ? deadline_after(cpu->vm, *ns) : NEVER;
    if (ns && !cpu->vm->threads.config.clock)
        return -E_NOSYS;
    if (kind == WAIT_SLEEP && cpu->no_yield) { /* inside of a host function, which cannot be left */
        while (now(cpu->vm) < deadline && !sevm_load_u32(&cpu->vm->stop))
            sleep_until(cpu->vm, deadline);
        return 0;
    }
    *s = begin_wait(cpu, kind, on, mutex, deadline);
    return 0;
}

static int64_t lock_mutex(SEVMCpu* cpu, sevm_object* m, int try_only, const uint64_t* ns, SEVM_Status* s)
{
    int64_t r;
    if (!m || (ns && *ns > INT64_MAX))
        return -E_INVAL;
    if (m->owner == cpu->serial) {
        if (!m->recursive)
            return try_only ? -E_BUSY : -E_DEADLK;
        if (m->count == UINT32_MAX)
            return -E_AGAIN;
        m->count++;
        return 0;
    }
    if (!m->owner) {
        m->owner = cpu->serial;
        m->count = 1;
        return 0;
    }
    if (try_only)
        return -E_BUSY;
    r = wait_for(cpu, WAIT_MUTEX, m, NULL, ns, s);
    cpu->wait.count = 1;
    return r;
}

static int64_t unlock_mutex(SEVMCpu* cpu, sevm_object* m)
{
    if (!m)
        return -E_INVAL;
    if (m->owner != cpu->serial)
        return -E_PERM;
    if (--m->count == 0)
        give_mutex(cpu->vm, m);
    return 0;
}

static int64_t wait_cond(SEVMCpu* cpu, sevm_object* c, sevm_object* m, const uint64_t* ns, SEVM_Status* s)
{
    uint32_t count;
    int64_t r;
    if (!c || !m || (ns && *ns > INT64_MAX))
        return -E_INVAL;
    if (m->owner != cpu->serial)
        return -E_PERM;
    count = m->count;
    r = wait_for(cpu, WAIT_COND, c, m, ns, s);
    if (r == 0 && *s == SEVM_YIELDED) {
        cpu->wait.count = count;
        give_mutex(cpu->vm, m);
    }
    return r;
}

static int64_t signal_cond(SEVM* vm, sevm_object* c, int all)
{
    SEVMCpu* cpu;
    if (!c)
        return -E_INVAL;
    while ((cpu = first_waiter(vm, c)) != NULL) {
        wait_for_mutex(cpu, 0);
        if (!all)
            break;
    }
    return 0;
}

static int64_t lock_rwlock(SEVMCpu* cpu, sevm_object* l, int write, SEVM_Status* s)
{
    if (!l)
        return -E_INVAL;
    if (l->owner == cpu->serial)
        return -E_DEADLK;
    if (l->owner || (write && l->count))
        return wait_for(cpu, write ? WAIT_WRITE : WAIT_READ, l, NULL, NULL, s);
    if (write)
        l->owner = cpu->serial;
    else
        l->count++;
    return 0;
}

static int64_t unlock_rwlock(SEVMCpu* cpu, sevm_object* l)
{
    if (!l)
        return -E_INVAL;
    if (l->owner == cpu->serial)
        l->owner = 0;
    else if (!l->owner && l->count)
        l->count--;
    else
        return -E_PERM;
    give_rwlock(cpu->vm, l);
    return 0;
}

static int64_t wait_sem(SEVMCpu* cpu, sevm_object* o, const uint64_t* ns, SEVM_Status* s)
{
    if (!o || (ns && *ns > INT64_MAX))
        return -E_INVAL;
    if (o->count) {
        o->count--;
        return 0;
    }
    return ns && !*ns ? -E_TIMEDOUT : wait_for(cpu, WAIT_SEM, o, NULL, ns, s);
}

static int64_t post_sem(SEVM* vm, sevm_object* o)
{
    SEVMCpu* next;
    if (!o)
        return -E_INVAL;
    next = first_waiter(vm, o);
    if (next)
        grant(next);
    else if (o->count == INT32_MAX)
        return -E_OVERFLOW;
    else
        o->count++;
    return 0;
}

/* ---- Syscalls: values of each thread ---------------------------------------------------------------- */

static sevm_tls* find_tls(const SEVMCpu* cpu, uint64_t key)
{
    uint32_t i;
    for (i = 0; i < cpu->tls_count; i++)
        if ((uint64_t)cpu->tls[i].key == key)
            return &cpu->tls[i];
    return NULL;
}

static SEVM_Status get_tls(SEVMCpu* cpu, const uint64_t* a, uint64_t* ret)
{
    const sevm_tls* v = find_tls(cpu, a[0]);
    SEVM_Status s = SEVM_OK;
    uint8_t* out = sevm_access(cpu, a[1], 8, 1, &s);
    if (!out)
        return sevm_trap(cpu, s, "thread.tls_get: 8 bytes at 0x%08X:0x%08X are not writable",
                         (unsigned)SEVM_PTR_SLOT(a[1]), (unsigned)SEVM_PTR_OFFSET(a[1]));
    if (!find(cpu->vm, a[0], TLS)) {
        *ret = (uint64_t)(int64_t)-E_INVAL;
        return SEVM_OK;
    }
    sevm_wr64(out, v ? v->value : 0);
    return SEVM_OK;
}

static int64_t set_tls(SEVMCpu* cpu, uint64_t key, uint64_t value)
{
    SEVM* vm = cpu->vm;
    sevm_tls* v = find_tls(cpu, key);
    if (!find(vm, key, TLS))
        return -E_INVAL;
    if (!v) { /* take over the entry of a deleted key */
        uint32_t i = 0;
        while (i < cpu->tls_count && find(vm, (uint64_t)cpu->tls[i].key, TLS))
            i++;
        if (i == cpu->tls_count) {
            sevm_tls* p = (sevm_tls*)sevm_alloc(vm, (i + 1) * sizeof *p);
            if (!p)
                return -E_NOMEM;
            if (i)
                memcpy(p, cpu->tls, i * sizeof *p);
            sevm_free(vm, cpu->tls);
            cpu->tls = p;
            cpu->tls_count++;
        }
        v = &cpu->tls[i];
        v->key = (int32_t)key;
    }
    v->value = value;
    return 0;
}

static const struct {
    uint8_t fn, argc;
    const char* name;
} thread_calls[] = {
    { 0x01, 3, "create" }, { 0x02, 2, "join" }, { 0x03, 1, "detach" }, { 0x04, 0, "self" },
    { 0x05, 0, "yield" }, { 0x06, 1, "exit" }, { 0x10, 1, "mutex_create" }, { 0x11, 1, "mutex_lock" },
    { 0x12, 1, "mutex_trylock" }, { 0x13, 2, "mutex_timedlock" }, { 0x14, 1, "mutex_unlock" },
    { 0x15, 1, "mutex_destroy" }, { 0x20, 0, "cond_create" }, { 0x21, 2, "cond_wait" },
    { 0x22, 3, "cond_timedwait" }, { 0x23, 1, "cond_signal" }, { 0x24, 1, "cond_broadcast" },
    { 0x25, 1, "cond_destroy" }, { 0x30, 0, "rwlock_create" }, { 0x31, 1, "rwlock_rdlock" },
    { 0x32, 1, "rwlock_wrlock" }, { 0x33, 1, "rwlock_unlock" }, { 0x34, 1, "rwlock_destroy" },
    { 0x40, 1, "sem_create" }, { 0x41, 1, "sem_wait" }, { 0x42, 2, "sem_timedwait" }, { 0x43, 1, "sem_post" },
    { 0x44, 1, "sem_destroy" }, { 0x50, 0, "tls_create" }, { 0x51, 2, "tls_get" }, { 0x52, 2, "tls_set" },
    { 0x53, 1, "tls_delete" }
};
#define THREAD_CALLS (sizeof thread_calls / sizeof thread_calls[0])

static SEVM_Status thread_call(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn, const uint64_t* a, uint8_t argc,
                               uint64_t* ret, void* user)
{
    SEVM* vm = cpu->vm;
    SEVM_Status s = SEVM_OK;
    int64_t r = 0;
    int32_t error = 0;
    size_t i = 0;
    (void)ns_id;
    (void)user;
    while (i < THREAD_CALLS - 1 && thread_calls[i].fn != fn)
        i++;
    if (argc != thread_calls[i].argc)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "thread.%s takes %u arguments, not %u", thread_calls[i].name,
                         (unsigned)thread_calls[i].argc, (unsigned)argc);
    switch (fn) {
    case 0x01: r = create(cpu, a); break;
    case 0x02: return join(cpu, a, ret);
    case 0x03: r = detach(vm, a[0]); break;
    case 0x04: r = self(cpu, &error) ? cpu->thread->handle : error; break;
    case 0x05: s = cpu->no_yield ? SEVM_OK : SEVM_YIELDED; break;
    case 0x06:
        if (cpu->run_depth > 1)
            return sevm_trap(cpu, SEVM_ERR_TRAP, "a thread cannot end inside of a call from a host function");
        if (!cpu->guest_thread)
            SEVM_EndThreads(cpu, (int64_t)a[0]);
        r = (int64_t)a[0];
        s = SEVM_HALTED;
        break;
    case 0x10: r = a[0] > 1 ? -E_INVAL : create_sync(vm, MUTEX, 0, (int)a[0]); break;
    case 0x11: r = lock_mutex(cpu, find(vm, a[0], MUTEX), 0, NULL, &s); break;
    case 0x12: r = lock_mutex(cpu, find(vm, a[0], MUTEX), 1, NULL, &s); break;
    case 0x13: r = lock_mutex(cpu, find(vm, a[0], MUTEX), 0, a + 1, &s); break;
    case 0x14: r = unlock_mutex(cpu, find(vm, a[0], MUTEX)); break;
    case 0x15: r = destroy_sync(vm, a[0], MUTEX); break;
    case 0x20: r = create_sync(vm, COND, 0, 0); break;
    case 0x21: r = wait_cond(cpu, find(vm, a[0], COND), find(vm, a[1], MUTEX), NULL, &s); break;
    case 0x22: r = wait_cond(cpu, find(vm, a[0], COND), find(vm, a[1], MUTEX), a + 2, &s); break;
    case 0x23: r = signal_cond(vm, find(vm, a[0], COND), 0); break;
    case 0x24: r = signal_cond(vm, find(vm, a[0], COND), 1); break;
    case 0x25: r = destroy_sync(vm, a[0], COND); break;
    case 0x30: r = create_sync(vm, RWLOCK, 0, 0); break;
    case 0x31: r = lock_rwlock(cpu, find(vm, a[0], RWLOCK), 0, &s); break;
    case 0x32: r = lock_rwlock(cpu, find(vm, a[0], RWLOCK), 1, &s); break;
    case 0x33: r = unlock_rwlock(cpu, find(vm, a[0], RWLOCK)); break;
    case 0x34: r = destroy_sync(vm, a[0], RWLOCK); break;
    case 0x40: r = a[0] > INT32_MAX ? -E_INVAL : create_sync(vm, SEM, (uint32_t)a[0], 0); break;
    case 0x41: r = wait_sem(cpu, find(vm, a[0], SEM), NULL, &s); break;
    case 0x42: r = wait_sem(cpu, find(vm, a[0], SEM), a + 1, &s); break;
    case 0x43: r = post_sem(vm, find(vm, a[0], SEM)); break;
    case 0x44: r = destroy_sync(vm, a[0], SEM); break;
    case 0x50: r = create_sync(vm, TLS, 0, 0); break;
    case 0x51: return get_tls(cpu, a, ret);
    case 0x52: r = set_tls(cpu, a[0], a[1]); break;
    default: r = destroy_sync(vm, a[0], TLS); break;
    }
    *ret = (uint64_t)r;
    return s;
}

static SEVM_Status sleep_call(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn, const uint64_t* a, uint8_t argc,
                              uint64_t* ret, void* user)
{
    SEVM_Status s = SEVM_OK;
    (void)ns_id;
    (void)fn;
    (void)user;
    if (argc != 1)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "time.nanosleep takes 1 arguments, not %u", (unsigned)argc);
    *ret = (uint64_t)(a[0] > INT64_MAX ? -E_INVAL : wait_for(cpu, WAIT_SLEEP, NULL, NULL, a, &s));
    return s;
}

/* ---- Syscalls: atomic operations ------------------------------------------------------------------------ */

/* No other thread runs during a syscall. */
static SEVM_Status atomic_call(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn, const uint64_t* a, uint8_t argc,
                               uint64_t* ret, void* user)
{
    static const uint8_t counts[] = { 0, 2, 3, 3, 4, 3, 3, 3, 3, 0 };
    SEVM_Status s = SEVM_OK;
    uint8_t dtype;
    uint32_t size;
    uint64_t old, v;
    uint8_t* p;
    (void)ns_id;
    (void)user;
    if (argc != counts[fn])
        return sevm_trap(cpu, SEVM_ERR_TRAP, "this atomic operation takes %u arguments, not %u",
                         (unsigned)counts[fn], (unsigned)argc);
    if (fn == 0x09)
        return SEVM_OK;
    dtype = a[1] <= 0xFF ? (uint8_t)a[1] : 0;
    size = sevm_dtype_size(dtype);
    if ((size != 4 && size != 8) || dtype == SEVM_T_SINGLE || dtype == SEVM_T_DOUBLE)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "atomic operation with data type 0x%02llX", (unsigned long long)a[1]);
    p = sevm_access(cpu, a[0], size, 1, &s);
    if (!p)
        return sevm_trap(cpu, s, "atomic operation at 0x%08X:0x%08X", (unsigned)SEVM_PTR_SLOT(a[0]),
                         (unsigned)SEVM_PTR_OFFSET(a[0]));
    if ((uintptr_t)p % size)
        return sevm_trap(cpu, SEVM_ERR_TRAP, "atomic operation on a misaligned address");
    old = sevm_canonical(dtype, size == 4 ? sevm_rd32(p) : sevm_rd64(p));
    v = fn == 0x01 ? old : a[2];
    switch (fn) {
    case 0x04: v = old == sevm_canonical(dtype, a[2]) ? a[3] : old; break;
    case 0x05: v = old + v; break;
    case 0x06: v = old & v; break;
    case 0x07: v = old | v; break;
    case 0x08: v = old ^ v; break;
    default: break;
    }
    if (size == 4)
        sevm_wr32(p, (uint32_t)v);
    else
        sevm_wr64(p, v);
    *ret = fn == 0x02 ? 0 : old;
    return SEVM_OK;
}

/* ---- Turning it on --------------------------------------------------------------------------------------------- */

SEVM_Status SEVM_EnableEmulatedThreads(SEVM* vm, const SEVM_ThreadConfig* config)
{
    SEVM_ThreadConfig c;
    SEVM_Status s = SEVM_OK;
    size_t i;
    uint16_t fn;
    if (!vm)
        return SEVM_ERR_INVALID_ARGUMENT;
    memset(&c, 0, sizeof c);
    if (config) {
        if (config->struct_size < offsetof(SEVM_ThreadConfig, user))
            return sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT, "struct_size is not set");
        memcpy(&c, config, config->struct_size < sizeof c ? config->struct_size : sizeof c);
    }
    if (!c.slice)
        c.slice = DEFAULT_SLICE;
    if (!c.max_threads)
        c.max_threads = DEFAULT_MAX_THREADS;
    for (i = 0; s == SEVM_OK && i < THREAD_CALLS; i++)
        s = SEVM_SetSyscall(vm, 0x0006, thread_calls[i].fn, thread_call, NULL);
    for (fn = 1; s == SEVM_OK && fn <= 0x09; fn++)
        s = SEVM_SetSyscall(vm, 0x0007, fn, atomic_call, NULL);
    if (s == SEVM_OK && c.clock)
        s = SEVM_SetSyscall(vm, 0x0005, 0x03, sleep_call, NULL);
    if (s != SEVM_OK)
        return s;
    vm->threads.config = c;
    vm->threads.enabled = 1;
    return SEVM_OK;
}

#endif
