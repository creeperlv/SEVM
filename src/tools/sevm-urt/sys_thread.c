/* 0x0006 thread. One guest thread is one SEVMCpu on one OS thread. All rules about
 * owners, recursion and destruction are implemented here, on top of plain
 * mutexes and condition variables. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

typedef struct sync_base {
    urt_object object;
    pal_mutex* lock;
    pal_cond* cond;
} sync_base;

typedef struct guest_mutex {
    sync_base base;
    urt_thread* owner;
    uint32_t count;
    int recursive;
} guest_mutex;

typedef struct guest_rwlock {
    sync_base base;
    urt_thread* writer;
    uint32_t readers;
} guest_rwlock;

typedef struct guest_sem {
    sync_base base;
    uint32_t count;
} guest_sem;

/* ---- Threads ----------------------------------------------------------------------- */

urt_thread* urt_thread_new(urt* u, SEVMCpu* cpu, int* error)
{
    urt_thread* t = (urt_thread*)calloc(1, sizeof *t);
    *error = -U_ENOMEM;
    if (!t)
        return NULL;
    t->u = u;
    t->cpu = cpu;
    *error = urt_object_add(u, &t->object, OBJ_THREAD);
    if (*error < 0) {
        free(t);
        return NULL;
    }
    SEVM_SetUserData(cpu, t);
    return t;
}

void urt_thread_free(urt_thread* t)
{
    free(t->tls);
    free(t);
}

/* Other calls use a thread object only for a moment. */
static void remove_thread(urt_thread* t)
{
    urt_object* o;
    while (urt_object_remove(t->u, (uint64_t)t->object.handle, OBJ_THREAD, &o) == -U_EBUSY)
        pal_yield();
    urt_thread_free(t);
}

static void thread_main(void* arg)
{
    urt_thread* t = (urt_thread*)arg;
    urt* u = t->u;
    int detached;
    SEVM_Run(t->cpu, 0); /* a trap ends the process and does not return */
    t->result = SEVM_GetExitCode(t->cpu);
    SEVM_DestroyVM_CPU(t->cpu);
    pal_mutex_lock(u->threads_lock);
    t->cpu = NULL;
    t->done = 1;
    detached = t->detached;
    pal_cond_broadcast(u->threads_changed);
    pal_mutex_unlock(u->threads_lock);
    /* From here on a joining thread may free t. */
    if (detached)
        remove_thread(t);
    pal_mutex_lock(u->threads_lock);
    u->running_threads--;
    pal_mutex_unlock(u->threads_lock);
}

static int64_t sys_create(urt_call* c)
{
    uint64_t stack = c->a[2] ? c->a[2] : c->u->options.stack_size;
    SEVMCpu* cpu;
    urt_thread* t;
    int32_t handle;
    int e;
    if (stack > UINT32_MAX)
        return -U_EINVAL;
    if (SEVM_PrepareCallEx(c->u->vm, (uint32_t)stack, &cpu) != SEVM_OK)
        return -U_ENOMEM;
    SEVM_SetRegValue_uint64(cpu, 0, c->a[1]);
    if (SEVM_BeginCall(cpu, c->a[0]) != SEVM_OK) {
        char message[160];
        strncpy(message, SEVM_GetLastErrorCPU(cpu), sizeof message - 1);
        message[sizeof message - 1] = 0;
        SEVM_DestroyVM_CPU(cpu);
        return urt_trap(c, "cannot start a thread: %s", message);
    }
    t = urt_thread_new(c->u, cpu, &e);
    if (!t) {
        SEVM_DestroyVM_CPU(cpu);
        return e;
    }
    handle = t->object.handle;
    pal_mutex_lock(c->u->threads_lock);
    c->u->running_threads++;
    pal_mutex_unlock(c->u->threads_lock);
    e = pal_thread_start(thread_main, t);
    if (e < 0) {
        pal_mutex_lock(c->u->threads_lock);
        c->u->running_threads--;
        pal_mutex_unlock(c->u->threads_lock);
        remove_thread(t);
        SEVM_DestroyVM_CPU(cpu);
        return e;
    }
    return handle;
}

/* The thread with handle a[0], if it can be joined or detached. Lock held. */
static urt_thread* joinable(urt_call* c)
{
    urt_thread* t = (urt_thread*)urt_object_use(c->u, c->a[0], OBJ_THREAD);
    int ok;
    if (!t)
        return NULL;
    ok = t != c->u->main_thread && !t->detached && !t->joining;
    urt_object_done(c->u, &t->object);
    return ok ? t : NULL;
}

static int64_t sys_join(urt_call* c)
{
    uint8_t* out = NULL;
    urt_thread* t;
    int64_t result;
    if (c->a[0] == (uint64_t)c->self->object.handle)
        return -U_EDEADLK;
    if (c->a[1] && !(out = (uint8_t*)urt_out(c, c->a[1], 8)))
        return c->err;
    urt_block(c);
    pal_mutex_lock(c->u->threads_lock);
    t = joinable(c);
    if (t) {
        t->joining = 1;
        while (!t->done)
            pal_cond_wait(c->u->threads_changed, c->u->threads_lock);
    }
    pal_mutex_unlock(c->u->threads_lock);
    urt_unblock(c);
    if (!t)
        return -U_EINVAL;
    result = t->result;
    remove_thread(t);
    if (out)
        urt_wr64(out, (uint64_t)result);
    return 0;
}

static int64_t sys_detach(urt_call* c)
{
    urt_thread* t;
    int done = 0;
    pal_mutex_lock(c->u->threads_lock);
    t = joinable(c);
    if (t) {
        t->detached = 1;
        done = t->done;
    }
    pal_mutex_unlock(c->u->threads_lock);
    if (done)
        remove_thread(t);
    return t ? 0 : -U_EINVAL;
}

static int64_t sys_self(urt_call* c)
{
    return c->self->object.handle;
}

static int64_t sys_yield(urt_call* c)
{
    (void)c;
    pal_yield();
    return 0;
}

static int64_t sys_thread_exit(urt_call* c)
{
    if (c->self == c->u->main_thread)
        return urt_core_calls[2].func(c); /* core.exit */
    if (c->self->native_calls)
        return urt_trap(c, "a thread cannot end inside of a callback from native code");
    c->halt = 1;
    return (int64_t)c->a[0];
}

/* ---- Common parts of the objects ------------------------------------------------------ */

static void free_sync(sync_base* s)
{
    if (s->cond)
        pal_cond_free(s->cond);
    if (s->lock)
        pal_mutex_free(s->lock);
    free(s);
}

static sync_base* new_sync(size_t size)
{
    sync_base* s = (sync_base*)calloc(1, size);
    if (s && (!(s->lock = pal_mutex_new()) || !(s->cond = pal_cond_new()))) {
        free_sync(s);
        s = NULL;
    }
    return s;
}

static int64_t add_sync(urt_call* c, sync_base* s, obj_kind kind)
{
    int32_t handle;
    if (!s)
        return -U_ENOMEM;
    handle = urt_object_add(c->u, &s->object, kind);
    if (handle < 0)
        free_sync(s);
    return handle;
}

static int64_t destroy_sync(urt_call* c, obj_kind kind)
{
    urt_object* o;
    int r = urt_object_remove(c->u, c->a[0], kind, &o);
    if (r == 0)
        free_sync((sync_base*)o);
    return r;
}

void urt_objects_free(urt* u)
{
    urt_object* o;
    while ((o = urt_object_any(u)) != NULL) {
        urt_object_remove(u, (uint64_t)o->handle, OBJ_ANY, &o);
        if (o->kind == OBJ_THREAD)
            urt_thread_free((urt_thread*)o);
        else if (o->kind == OBJ_TLS)
            free(o);
        else if (o->kind == OBJ_SECURE)
            urt_secure_free(o);
        else if (o->kind == OBJ_LIBRARY || o->kind == OBJ_FUNCTION)
            urt_library_free(o);
        else
            free_sync((sync_base*)o);
    }
    free(u->slots);
}

#define NO_TIMEOUT INT64_MAX

static int64_t deadline_after(uint64_t ns)
{
    int64_t now = 0, t = (int64_t)ns;
    if (t < 0)
        t = 0;
    pal_clock(1, &now);
    return t >= NO_TIMEOUT - now ? NO_TIMEOUT : now + t;
}

/* Waits for a change. 0: the deadline has passed. */
static int wait_until(sync_base* s, int64_t deadline)
{
    if (deadline != NO_TIMEOUT)
        return pal_cond_wait_until(s->cond, s->lock, deadline);
    pal_cond_wait(s->cond, s->lock);
    return 1;
}

/* ---- Mutexes ------------------------------------------------------------------------------ */

static int64_t sys_mutex_create(urt_call* c)
{
    guest_mutex* m;
    if (c->a[0] > 1)
        return -U_EINVAL;
    m = (guest_mutex*)new_sync(sizeof *m);
    if (m)
        m->recursive = (int)c->a[0];
    return add_sync(c, &m->base, OBJ_MUTEX);
}

/* Takes the mutex `count` times. `deadline` 0: do not wait. */
static int acquire(urt_call* c, guest_mutex* m, int64_t deadline, uint32_t count)
{
    int r = 0;
    pal_mutex_lock(m->base.lock);
    if (m->owner == c->self) {
        if (!m->recursive)
            r = deadline ? -U_EDEADLK : -U_EBUSY;
        else if (m->count == UINT32_MAX)
            r = -U_EAGAIN;
        else
            m->count++;
        pal_mutex_unlock(m->base.lock);
        return r;
    }
    if (m->owner && deadline) {
        pal_mutex_unlock(m->base.lock); /* urt_block may take the VM's lock */
        urt_block(c);
        pal_mutex_lock(m->base.lock);
        while (m->owner && r == 0)
            if (!wait_until(&m->base, deadline))
                r = -U_ETIMEDOUT;
    }
    if (!m->owner) {
        m->owner = c->self;
        m->count = count;
        r = 0;
    } else if (!deadline) {
        r = -U_EBUSY;
    }
    pal_mutex_unlock(m->base.lock);
    urt_unblock(c);
    return r;
}

static int64_t lock_mutex(urt_call* c, int64_t deadline)
{
    guest_mutex* m = (guest_mutex*)urt_object_use(c->u, c->a[0], OBJ_MUTEX);
    int r;
    if (!m)
        return -U_EINVAL;
    r = acquire(c, m, deadline, 1);
    urt_object_done(c->u, &m->base.object);
    return r;
}

static int64_t sys_mutex_lock(urt_call* c) { return lock_mutex(c, NO_TIMEOUT); }
static int64_t sys_mutex_trylock(urt_call* c) { return lock_mutex(c, 0); }
static int64_t sys_mutex_timedlock(urt_call* c) { return lock_mutex(c, deadline_after(c->a[1])); }

static int64_t sys_mutex_unlock(urt_call* c)
{
    guest_mutex* m = (guest_mutex*)urt_object_use(c->u, c->a[0], OBJ_MUTEX);
    int r = 0;
    if (!m)
        return -U_EINVAL;
    pal_mutex_lock(m->base.lock);
    if (m->owner != c->self)
        r = -U_EPERM;
    else if (--m->count == 0) {
        m->owner = NULL;
        pal_cond_signal(m->base.cond);
    }
    pal_mutex_unlock(m->base.lock);
    urt_object_done(c->u, &m->base.object);
    return r;
}

static int64_t sys_mutex_destroy(urt_call* c)
{
    guest_mutex* m = (guest_mutex*)urt_object_use(c->u, c->a[0], OBJ_MUTEX);
    int owned;
    if (!m)
        return -U_EINVAL;
    pal_mutex_lock(m->base.lock);
    owned = m->owner != NULL;
    pal_mutex_unlock(m->base.lock);
    urt_object_done(c->u, &m->base.object);
    return owned ? -U_EBUSY : destroy_sync(c, OBJ_MUTEX);
}

/* ---- Condition variables ------------------------------------------------------------------- */

static int64_t sys_cond_create(urt_call* c)
{
    return add_sync(c, new_sync(sizeof(sync_base)), OBJ_COND);
}

static int64_t wait_cond(urt_call* c, int64_t deadline)
{
    sync_base* s = (sync_base*)urt_object_use(c->u, c->a[0], OBJ_COND);
    guest_mutex* m = (guest_mutex*)urt_object_use(c->u, c->a[1], OBJ_MUTEX);
    int r = s && m ? 0 : -U_EINVAL, again = 0;
    uint32_t count = 0;
    if (r == 0) {
        urt_block(c);
        pal_mutex_lock(s->lock); /* before the mutex is free, so no signal is missed */
        pal_mutex_lock(m->base.lock);
        if (m->owner == c->self) {
            count = m->count;
            m->owner = NULL;
            pal_cond_signal(m->base.cond);
        } else {
            r = -U_EPERM;
        }
        pal_mutex_unlock(m->base.lock);
        if (r == 0 && !wait_until(s, deadline))
            r = -U_ETIMEDOUT;
        pal_mutex_unlock(s->lock);
        urt_unblock(c);
        if (count)
            again = acquire(c, m, NO_TIMEOUT, count);
    }
    if (s)
        urt_object_done(c->u, &s->object);
    if (m)
        urt_object_done(c->u, &m->base.object);
    return again < 0 ? again : r;
}

static int64_t sys_cond_wait(urt_call* c) { return wait_cond(c, NO_TIMEOUT); }
static int64_t sys_cond_timedwait(urt_call* c) { return wait_cond(c, deadline_after(c->a[2])); }

static int64_t wake(urt_call* c, void (*how)(pal_cond*))
{
    sync_base* s = (sync_base*)urt_object_use(c->u, c->a[0], OBJ_COND);
    if (!s)
        return -U_EINVAL;
    pal_mutex_lock(s->lock);
    how(s->cond);
    pal_mutex_unlock(s->lock);
    urt_object_done(c->u, &s->object);
    return 0;
}

static int64_t sys_cond_signal(urt_call* c) { return wake(c, pal_cond_signal); }
static int64_t sys_cond_broadcast(urt_call* c) { return wake(c, pal_cond_broadcast); }
static int64_t sys_cond_destroy(urt_call* c) { return destroy_sync(c, OBJ_COND); }

/* ---- Reader-writer locks ------------------------------------------------------------------------ */

static int64_t sys_rwlock_create(urt_call* c)
{
    return add_sync(c, new_sync(sizeof(guest_rwlock)), OBJ_RWLOCK);
}

static int64_t lock_rwlock(urt_call* c, int write)
{
    guest_rwlock* l = (guest_rwlock*)urt_object_use(c->u, c->a[0], OBJ_RWLOCK);
    int r = 0;
    if (!l)
        return -U_EINVAL;
    urt_block(c);
    pal_mutex_lock(l->base.lock);
    if (l->writer == c->self)
        r = -U_EDEADLK;
    else {
        while (l->writer || (write && l->readers))
            pal_cond_wait(l->base.cond, l->base.lock);
        if (write)
            l->writer = c->self;
        else
            l->readers++;
    }
    pal_mutex_unlock(l->base.lock);
    urt_unblock(c);
    urt_object_done(c->u, &l->base.object);
    return r;
}

static int64_t sys_rwlock_rdlock(urt_call* c) { return lock_rwlock(c, 0); }
static int64_t sys_rwlock_wrlock(urt_call* c) { return lock_rwlock(c, 1); }

static int64_t sys_rwlock_unlock(urt_call* c)
{
    guest_rwlock* l = (guest_rwlock*)urt_object_use(c->u, c->a[0], OBJ_RWLOCK);
    int r = 0;
    if (!l)
        return -U_EINVAL;
    pal_mutex_lock(l->base.lock);
    if (l->writer == c->self)
        l->writer = NULL;
    else if (!l->writer && l->readers)
        l->readers--;
    else
        r = -U_EPERM;
    if (!l->writer && !l->readers)
        pal_cond_broadcast(l->base.cond);
    pal_mutex_unlock(l->base.lock);
    urt_object_done(c->u, &l->base.object);
    return r;
}

static int64_t sys_rwlock_destroy(urt_call* c)
{
    guest_rwlock* l = (guest_rwlock*)urt_object_use(c->u, c->a[0], OBJ_RWLOCK);
    int used;
    if (!l)
        return -U_EINVAL;
    pal_mutex_lock(l->base.lock);
    used = l->writer || l->readers;
    pal_mutex_unlock(l->base.lock);
    urt_object_done(c->u, &l->base.object);
    return used ? -U_EBUSY : destroy_sync(c, OBJ_RWLOCK);
}

/* ---- Semaphores ------------------------------------------------------------------------------------- */

static int64_t sys_sem_create(urt_call* c)
{
    guest_sem* s;
    if (c->a[0] > INT32_MAX)
        return -U_EINVAL;
    s = (guest_sem*)new_sync(sizeof *s);
    if (s)
        s->count = (uint32_t)c->a[0];
    return add_sync(c, &s->base, OBJ_SEM);
}

static int64_t wait_sem(urt_call* c, int64_t deadline)
{
    guest_sem* s = (guest_sem*)urt_object_use(c->u, c->a[0], OBJ_SEM);
    int r = 0;
    if (!s)
        return -U_EINVAL;
    urt_block(c);
    pal_mutex_lock(s->base.lock);
    while (!s->count && r == 0)
        if (!wait_until(&s->base, deadline))
            r = -U_ETIMEDOUT;
    if (s->count) {
        s->count--;
        r = 0;
    }
    pal_mutex_unlock(s->base.lock);
    urt_unblock(c);
    urt_object_done(c->u, &s->base.object);
    return r;
}

static int64_t sys_sem_wait(urt_call* c) { return wait_sem(c, NO_TIMEOUT); }
static int64_t sys_sem_timedwait(urt_call* c) { return wait_sem(c, deadline_after(c->a[1])); }

static int64_t sys_sem_post(urt_call* c)
{
    guest_sem* s = (guest_sem*)urt_object_use(c->u, c->a[0], OBJ_SEM);
    int r = 0;
    if (!s)
        return -U_EINVAL;
    pal_mutex_lock(s->base.lock);
    if (s->count == INT32_MAX)
        r = -U_EOVERFLOW;
    else {
        s->count++;
        pal_cond_signal(s->base.cond);
    }
    pal_mutex_unlock(s->base.lock);
    urt_object_done(c->u, &s->base.object);
    return r;
}

static int64_t sys_sem_destroy(urt_call* c) { return destroy_sync(c, OBJ_SEM); }

/* ---- Thread-local values --------------------------------------------------------------------------------- */

static int64_t sys_tls_create(urt_call* c)
{
    urt_object* o = (urt_object*)calloc(1, sizeof *o);
    int32_t handle;
    if (!o)
        return -U_ENOMEM;
    handle = urt_object_add(c->u, o, OBJ_TLS);
    if (handle < 0)
        free(o);
    return handle;
}

static int tls_key_exists(urt_call* c, uint64_t key)
{
    urt_object* o = urt_object_use(c->u, key, OBJ_TLS);
    if (o)
        urt_object_done(c->u, o);
    return o != NULL;
}

static urt_tls_value* tls_find(urt_thread* t, int32_t key)
{
    uint32_t i;
    for (i = 0; i < t->tls_count; i++)
        if (t->tls[i].key == key)
            return &t->tls[i];
    return NULL;
}

static int64_t sys_tls_get(urt_call* c)
{
    const urt_tls_value* v;
    uint8_t* out = (uint8_t*)urt_out(c, c->a[1], 8);
    if (!out)
        return c->err;
    if (!tls_key_exists(c, c->a[0]))
        return -U_EINVAL;
    v = tls_find(c->self, (int32_t)c->a[0]);
    urt_wr64(out, v ? v->value : 0);
    return 0;
}

static int64_t sys_tls_set(urt_call* c)
{
    urt_thread* t = c->self;
    urt_tls_value* v;
    if (!tls_key_exists(c, c->a[0]))
        return -U_EINVAL;
    v = tls_find(t, (int32_t)c->a[0]);
    if (!v) { /* take over the entry of a deleted key */
        uint32_t i;
        for (i = 0; i < t->tls_count && tls_key_exists(c, (uint64_t)t->tls[i].key); i++) {}
        if (i == t->tls_count) {
            urt_tls_value* p = (urt_tls_value*)realloc(t->tls, (i + 1) * sizeof *p);
            if (!p)
                return -U_ENOMEM;
            t->tls = p;
            t->tls_count++;
        }
        v = &t->tls[i];
        v->key = (int32_t)c->a[0];
    }
    v->value = c->a[1];
    return 0;
}

static int64_t sys_tls_delete(urt_call* c)
{
    urt_object* o;
    int r;
    while ((r = urt_object_remove(c->u, c->a[0], OBJ_TLS, &o)) == -U_EBUSY)
        pal_yield(); /* another thread checks the key right now */
    if (r == 0)
        free(o);
    return r;
}

const urt_syscall urt_thread_calls[] = {
    { 6, 0x01, 3, "thread.create", sys_create },
    { 6, 0x02, 2, "thread.join", sys_join },
    { 6, 0x03, 1, "thread.detach", sys_detach },
    { 6, 0x04, 0, "thread.self", sys_self },
    { 6, 0x05, 0, "thread.yield", sys_yield },
    { 6, 0x06, 1, "thread.exit", sys_thread_exit },
    { 6, 0x10, 1, "thread.mutex_create", sys_mutex_create },
    { 6, 0x11, 1, "thread.mutex_lock", sys_mutex_lock },
    { 6, 0x12, 1, "thread.mutex_trylock", sys_mutex_trylock },
    { 6, 0x13, 2, "thread.mutex_timedlock", sys_mutex_timedlock },
    { 6, 0x14, 1, "thread.mutex_unlock", sys_mutex_unlock },
    { 6, 0x15, 1, "thread.mutex_destroy", sys_mutex_destroy },
    { 6, 0x20, 0, "thread.cond_create", sys_cond_create },
    { 6, 0x21, 2, "thread.cond_wait", sys_cond_wait },
    { 6, 0x22, 3, "thread.cond_timedwait", sys_cond_timedwait },
    { 6, 0x23, 1, "thread.cond_signal", sys_cond_signal },
    { 6, 0x24, 1, "thread.cond_broadcast", sys_cond_broadcast },
    { 6, 0x25, 1, "thread.cond_destroy", sys_cond_destroy },
    { 6, 0x30, 0, "thread.rwlock_create", sys_rwlock_create },
    { 6, 0x31, 1, "thread.rwlock_rdlock", sys_rwlock_rdlock },
    { 6, 0x32, 1, "thread.rwlock_wrlock", sys_rwlock_wrlock },
    { 6, 0x33, 1, "thread.rwlock_unlock", sys_rwlock_unlock },
    { 6, 0x34, 1, "thread.rwlock_destroy", sys_rwlock_destroy },
    { 6, 0x40, 1, "thread.sem_create", sys_sem_create },
    { 6, 0x41, 1, "thread.sem_wait", sys_sem_wait },
    { 6, 0x42, 2, "thread.sem_timedwait", sys_sem_timedwait },
    { 6, 0x43, 1, "thread.sem_post", sys_sem_post },
    { 6, 0x44, 1, "thread.sem_destroy", sys_sem_destroy },
    { 6, 0x50, 0, "thread.tls_create", sys_tls_create },
    { 6, 0x51, 2, "thread.tls_get", sys_tls_get },
    { 6, 0x52, 2, "thread.tls_set", sys_tls_set },
    { 6, 0x53, 1, "thread.tls_delete", sys_tls_delete },
    { 0, 0, 0, NULL, NULL }
};
