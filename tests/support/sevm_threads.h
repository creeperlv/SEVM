/* Threads and mutexes of the operating system for tests, and a SEVM_Config that
 * uses them. */
#ifndef SEVM_THREADS_H
#define SEVM_THREADS_H
#include "sevm.h"

#include <stdlib.h>
#include <string.h>

typedef void (*thread_func)(void*);
typedef struct {
    thread_func fn;
    void* arg;
} thread_start;

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
typedef HANDLE test_thread;
typedef CRITICAL_SECTION test_mutex;
static DWORD WINAPI thread_main(LPVOID p)
{
    thread_start s = *(thread_start*)p;
    free(p);
    s.fn(s.arg);
    return 0;
}
static inline void mutex_init(test_mutex* m) { InitializeCriticalSection(m); }
static inline void mutex_free(test_mutex* m) { DeleteCriticalSection(m); }
static inline void mutex_lock(test_mutex* m) { EnterCriticalSection(m); }
static inline void mutex_unlock(test_mutex* m) { LeaveCriticalSection(m); }
static inline void thread_yield(void) { SwitchToThread(); }
typedef CONDITION_VARIABLE test_cond;
static inline void cond_init(test_cond* c) { InitializeConditionVariable(c); }
static inline void cond_free(test_cond* c) { (void)c; }
static inline void cond_wait(test_cond* c, test_mutex* m) { SleepConditionVariableCS(c, m, INFINITE); }
static inline void cond_wake(test_cond* c) { WakeAllConditionVariable(c); }
static inline test_thread thread_create(thread_func fn, void* arg)
{
    thread_start* s = (thread_start*)malloc(sizeof *s);
    HANDLE h;
    if (!s)
        abort();
    s->fn = fn;
    s->arg = arg;
    h = CreateThread(NULL, 0, thread_main, s, 0, NULL);
    if (!h)
        abort();
    return h;
}
static inline void thread_join(test_thread t)
{
    WaitForSingleObject(t, INFINITE);
    CloseHandle(t);
}
#else
#include <pthread.h>
#include <sched.h>
typedef pthread_t test_thread;
typedef pthread_mutex_t test_mutex;
static void* thread_main(void* p)
{
    thread_start s = *(thread_start*)p;
    free(p);
    s.fn(s.arg);
    return NULL;
}
static inline void mutex_init(test_mutex* m) { pthread_mutex_init(m, NULL); }
static inline void mutex_free(test_mutex* m) { pthread_mutex_destroy(m); }
static inline void mutex_lock(test_mutex* m) { pthread_mutex_lock(m); }
static inline void mutex_unlock(test_mutex* m) { pthread_mutex_unlock(m); }
static inline void thread_yield(void) { sched_yield(); }
typedef pthread_cond_t test_cond;
static inline void cond_init(test_cond* c) { pthread_cond_init(c, NULL); }
static inline void cond_free(test_cond* c) { pthread_cond_destroy(c); }
static inline void cond_wait(test_cond* c, test_mutex* m) { pthread_cond_wait(c, m); }
static inline void cond_wake(test_cond* c) { pthread_cond_broadcast(c); }
static inline test_thread thread_create(thread_func fn, void* arg)
{
    thread_start* s = (thread_start*)malloc(sizeof *s);
    pthread_t t;
    if (!s)
        abort();
    s->fn = fn;
    s->arg = arg;
    if (pthread_create(&t, NULL, thread_main, s))
        abort();
    return t;
}
static inline void thread_join(test_thread t) { pthread_join(t, NULL); }
#endif

typedef struct {
    test_mutex mutex; /* first, so that a pointer to it is one to this struct */
    test_cond changed;
} hook_mutex;
static void* hook_mutex_create(void* user)
{
    hook_mutex* m = (hook_mutex*)malloc(sizeof *m);
    (void)user;
    if (m) {
        mutex_init(&m->mutex);
        cond_init(&m->changed);
    }
    return m;
}
static void hook_mutex_destroy(void* user, void* m)
{
    (void)user;
    mutex_free(&((hook_mutex*)m)->mutex);
    cond_free(&((hook_mutex*)m)->changed);
    free(m);
}
static void hook_mutex_wait(void* user, void* m)
{
    (void)user;
    cond_wait(&((hook_mutex*)m)->changed, &((hook_mutex*)m)->mutex);
}
static void hook_mutex_wake(void* user, void* m)
{
    (void)user;
    cond_wake(&((hook_mutex*)m)->changed);
}
static void hook_mutex_lock(void* user, void* m)
{
    (void)user;
    mutex_lock((test_mutex*)m);
}
static void hook_mutex_unlock(void* user, void* m)
{
    (void)user;
    mutex_unlock((test_mutex*)m);
}
static inline SEVM_Config threaded_config(void)
{
    SEVM_Config c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.mutex_create = hook_mutex_create;
    c.mutex_destroy = hook_mutex_destroy;
    c.mutex_lock = hook_mutex_lock;
    c.mutex_unlock = hook_mutex_unlock;
    c.mutex_wait = hook_mutex_wait;
    c.mutex_wake = hook_mutex_wake;
    return c;
}
#endif
