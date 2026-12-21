#include "win32.h"

struct pal_mutex { SRWLOCK m; };
struct pal_cond { CONDITION_VARIABLE c; };

typedef struct start {
    pal_thread_func fn;
    void* arg;
} start;

pal_mutex* pal_mutex_new(void)
{
    pal_mutex* m = (pal_mutex*)malloc(sizeof *m);
    if (m)
        InitializeSRWLock(&m->m);
    return m;
}

void pal_mutex_free(pal_mutex* m) { free(m); }
void pal_mutex_lock(pal_mutex* m) { AcquireSRWLockExclusive(&m->m); }
void pal_mutex_unlock(pal_mutex* m) { ReleaseSRWLockExclusive(&m->m); }

pal_cond* pal_cond_new(void)
{
    pal_cond* c = (pal_cond*)malloc(sizeof *c);
    if (c)
        InitializeConditionVariable(&c->c);
    return c;
}

void pal_cond_free(pal_cond* c) { free(c); }
void pal_cond_wait(pal_cond* c, pal_mutex* m) { SleepConditionVariableSRW(&c->c, &m->m, INFINITE, 0); }
void pal_cond_signal(pal_cond* c) { WakeConditionVariable(&c->c); }
void pal_cond_broadcast(pal_cond* c) { WakeAllConditionVariable(&c->c); }

int pal_cond_wait_until(pal_cond* c, pal_mutex* m, int64_t deadline)
{
    int64_t now, ms;
    BOOL woken = FALSE;
    pal_clock(1, &now);
    while (!woken && now < deadline) { /* the time can be over a little too early */
        ms = (deadline - now - 1) / 1000000 + 1;
        woken = SleepConditionVariableSRW(&c->c, &m->m, ms > 1000000 ? 1000000 : (DWORD)ms, 0);
        pal_clock(1, &now);
    }
    return now < deadline;
}

static DWORD WINAPI run(LPVOID p)
{
    start s = *(start*)p;
    free(p);
    s.fn(s.arg);
    return 0;
}

int pal_thread_start(pal_thread_func fn, void* arg)
{
    start* s = (start*)malloc(sizeof *s);
    HANDLE h;
    if (!s)
        return -U_ENOMEM;
    s->fn = fn;
    s->arg = arg;
    h = CreateThread(NULL, 0, run, s, 0, NULL);
    if (!h) {
        free(s);
        return -U_EAGAIN;
    }
    CloseHandle(h);
    return 0;
}

void pal_yield(void)
{
    SwitchToThread();
}

static __declspec(thread) void* current;

void* pal_current(void) { return current; }
void pal_set_current(void* p) { current = p; }
