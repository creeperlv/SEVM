#include "posix.h"

#include <pthread.h>
#include <sched.h>
#include <time.h>

struct pal_mutex { pthread_mutex_t m; };
struct pal_cond { pthread_cond_t c; };

typedef struct start {
    pal_thread_func fn;
    void* arg;
} start;

/* None of these can fail when used correctly. */
static void must(int error)
{
    if (error)
        abort();
}

pal_mutex* pal_mutex_new(void)
{
    pal_mutex* m = (pal_mutex*)malloc(sizeof *m);
    if (m && pthread_mutex_init(&m->m, NULL)) {
        free(m);
        m = NULL;
    }
    return m;
}

void pal_mutex_free(pal_mutex* m)
{
    must(pthread_mutex_destroy(&m->m));
    free(m);
}

void pal_mutex_lock(pal_mutex* m) { must(pthread_mutex_lock(&m->m)); }
void pal_mutex_unlock(pal_mutex* m) { must(pthread_mutex_unlock(&m->m)); }

pal_cond* pal_cond_new(void)
{
    pal_cond* c = (pal_cond*)malloc(sizeof *c);
    pthread_condattr_t a;
    int e;
    if (!c)
        return NULL;
    e = pthread_condattr_init(&a);
    if (!e) {
#ifndef __APPLE__
        must(pthread_condattr_setclock(&a, CLOCK_MONOTONIC));
#endif
        e = pthread_cond_init(&c->c, &a);
        pthread_condattr_destroy(&a);
    }
    if (e) {
        free(c);
        c = NULL;
    }
    return c;
}

void pal_cond_free(pal_cond* c)
{
    must(pthread_cond_destroy(&c->c));
    free(c);
}

void pal_cond_wait(pal_cond* c, pal_mutex* m) { must(pthread_cond_wait(&c->c, &m->m)); }
void pal_cond_signal(pal_cond* c) { must(pthread_cond_signal(&c->c)); }
void pal_cond_broadcast(pal_cond* c) { must(pthread_cond_broadcast(&c->c)); }

int pal_cond_wait_until(pal_cond* c, pal_mutex* m, int64_t deadline)
{
    struct timespec t;
    int e;
#ifdef __APPLE__
    int64_t now = 0;
    pal_clock(1, &now);
    deadline = deadline > now ? deadline - now : 0;
    t.tv_sec = (time_t)(deadline / 1000000000);
    t.tv_nsec = (long)(deadline % 1000000000);
    e = pthread_cond_timedwait_relative_np(&c->c, &m->m, &t);
#else
    t.tv_sec = (time_t)(deadline / 1000000000);
    t.tv_nsec = (long)(deadline % 1000000000);
    e = pthread_cond_timedwait(&c->c, &m->m, &t);
#endif
    if (e == ETIMEDOUT)
        return 0;
    must(e);
    return 1;
}

static void* run(void* p)
{
    start s = *(start*)p;
    free(p);
    s.fn(s.arg);
    return NULL;
}

int pal_thread_start(pal_thread_func fn, void* arg)
{
    start* s = (start*)malloc(sizeof *s);
    pthread_attr_t a;
    pthread_t t;
    int e;
    if (!s)
        return -U_ENOMEM;
    s->fn = fn;
    s->arg = arg;
    e = pthread_attr_init(&a);
    if (!e) {
        must(pthread_attr_setdetachstate(&a, PTHREAD_CREATE_DETACHED));
        e = pthread_create(&t, &a, run, s);
        pthread_attr_destroy(&a);
    }
    if (e)
        free(s);
    return e ? pal_map_error(e) : 0;
}

void pal_yield(void)
{
    sched_yield();
}

static __thread void* current;

void* pal_current(void) { return current; }
void pal_set_current(void* p) { current = p; }
