#include "posix.h"

#include <pthread.h>
#include <signal.h>
#include <stdio.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>

extern char** environ;

struct pal_child { pid_t pid; };

int64_t pal_getpid(void) { return getpid(); }
int64_t pal_getppid(void) { return getppid(); }
int64_t pal_getuid(void) { return (int64_t)getuid(); }
int64_t pal_getgid(void) { return (int64_t)getgid(); }

/* ---- Environment and working directory --------------------------------------------- */

int pal_getenv(const char* name, pal_text* out)
{
    const char* v = getenv(name);
    return v ? pal_text_set(out, v, strlen(v)) : -U_ENOENT;
}

int pal_setenv(const char* name, const char* value)
{
    return (value ? setenv(name, value, 1) : unsetenv(name)) < 0 ? OS_ERROR() : 0;
}

char** pal_environ(void)
{
    size_t n = 0, i;
    char** list;
    while (environ && environ[n])
        n++;
    list = (char**)calloc(n + 1, sizeof *list);
    for (i = 0; list && i < n; i++) {
        pal_text t;
        if (pal_text_set(&t, environ[i], strlen(environ[i])) < 0) {
            pal_free_list(list);
            return NULL;
        }
        list[i] = t.p;
    }
    return list;
}

void pal_free_list(char** list)
{
    size_t i;
    for (i = 0; list && list[i]; i++)
        free(list[i]);
    free(list);
}

int pal_getcwd(pal_text* out)
{
    size_t n = 256;
    for (;; n *= 2) {
        char* p = (char*)malloc(n);
        if (!p)
            return -U_ENOMEM;
        if (getcwd(p, n)) {
            out->p = p;
            out->n = strlen(p);
            return 0;
        }
        free(p);
        if (errno != ERANGE)
            return OS_ERROR();
    }
}

int pal_chdir(const char* path) { return chdir(path) < 0 ? OS_ERROR() : 0; }

/* ---- Child processes -------------------------------------------------------------------- */

static int is_program(const char* path)
{
    struct stat s;
    return stat(path, &s) == 0 && S_ISREG(s.st_mode) && access(path, X_OK) == 0;
}

static char* join(const char* dir, size_t n, const char* name)
{
    char* p = (char*)malloc(n + strlen(name) + 2);
    if (p)
        sprintf(p, "%.*s/%s", (int)n, dir, name);
    return p;
}

/* The path to execute, independent of the child's working directory. */
static int find_program(const pal_spawn_args* a, char** out)
{
    pal_text cwd = { NULL, 0 };
    int e;
    if (a->search_path && !strchr(a->path, '/')) {
        const char* at = getenv("PATH");
        if (!*a->path)
            return -U_ENOENT;
        while (at && *at) {
            size_t n = strcspn(at, ":");
            char* p = n && *at == '/' ? join(at, n, a->path) : NULL;
            if (p && is_program(p)) {
                *out = p;
                return 0;
            }
            free(p);
            at += n + (at[n] == ':');
        }
        return -U_ENOENT;
    }
    if (*a->path == '/') {
        *out = strdup(a->path);
        return *out ? 0 : -U_ENOMEM;
    }
    e = pal_getcwd(&cwd);
    if (e < 0)
        return e;
    *out = join(cwd.p, cwd.n, a->path);
    free(cwd.p);
    return *out ? 0 : -U_ENOMEM;
}

/* Between fork and exec: only async-signal-safe functions. */
static void run_child(const char* program, char* const* argv, char* const* env, const char* cwd,
                      const int* std, int report)
{
    int fds[3], i, e;
    sigset_t none;
    struct sigaction a;
    if (cwd && chdir(cwd) < 0)
        goto failed;
    for (i = 0; i < 3; i++) /* first out of the way of 0 to 2 */
        if ((fds[i] = fcntl(std[i], F_DUPFD, 3)) < 0)
            goto failed;
    for (i = 0; i < 3; i++) {
        if (dup2(fds[i], i) < 0)
            goto failed;
        close(fds[i]);
    }
    memset(&a, 0, sizeof a);
    a.sa_handler = SIG_DFL;
    for (i = 1; i < 32; i++) /* also what pal_init and sig_open changed */
        sigaction(i, &a, NULL);
    sigemptyset(&none);
    sigprocmask(SIG_SETMASK, &none, NULL);
    execve(program, argv, env);
failed:
    e = errno;
    while (write(report, &e, sizeof e) < 0 && errno == EINTR) {}
    _exit(127);
}

int64_t pal_spawn(const pal_spawn_args* a, pal_child** out)
{
    char* program = NULL;
    const char** argv = NULL;
    pal_child* child = NULL;
    size_t n = 0;
    int report[2] = { -1, -1 }, std[3], error = 0, i;
    ssize_t got;
    pid_t pid = -1;
    sigset_t all, saved;
    int64_t r = find_program(a, &program);
    while (a->args[n])
        n++;
    argv = (const char**)calloc(n + 2, sizeof *argv);
    child = (pal_child*)malloc(sizeof *child);
    if (r == 0 && (!argv || !child))
        r = -U_ENOMEM;
    if (r == 0) {
        argv[0] = a->path;
        memcpy(argv + 1, a->args, n * sizeof *argv);
#ifdef __APPLE__
        if (pipe(report) < 0)
            r = OS_ERROR();
        else {
            pal_cloexec(report[0]);
            pal_cloexec(report[1]);
        }
#else
        if (pipe2(report, O_CLOEXEC) < 0)
            r = OS_ERROR();
#endif
    }
    if (r == 0) {
        for (i = 0; i < 3; i++)
            std[i] = a->std[i]->fd;
        sigfillset(&all); /* no handler of this process may run in the child */
        pthread_sigmask(SIG_SETMASK, &all, &saved);
        pid = fork();
        if (pid == 0)
            run_child(program, (char* const*)(uintptr_t)argv,
                      a->env ? (char* const*)(uintptr_t)a->env : environ, a->cwd, std, report[1]);
        if (pid < 0)
            r = OS_ERROR();
        pthread_sigmask(SIG_SETMASK, &saved, NULL);
        close(report[1]);
        RETRY(got, read(report[0], &error, sizeof error));
        close(report[0]);
        if (pid > 0 && got == (ssize_t)sizeof error) {
            pid_t w;
            RETRY(w, waitpid(pid, NULL, 0));
            r = pal_map_error(error);
        }
    }
    free(program);
    free((void*)(uintptr_t)argv);
    if (r < 0) {
        free(child);
        return r;
    }
    child->pid = pid;
    *out = child;
    return pid;
}

/* The portable number of a native signal, or the native one. */
static const struct { int portable, native; } signal_map[] = {
    { 1, SIGHUP }, { 2, SIGINT }, { 3, SIGQUIT }, { 9, SIGKILL }, { 10, SIGUSR1 }, { 12, SIGUSR2 },
    { 13, SIGPIPE }, { 14, SIGALRM }, { 15, SIGTERM }, { 17, SIGCHLD }
};
#define SIGNAL_COUNT (sizeof signal_map / sizeof signal_map[0])

static int portable_signal(int native)
{
    size_t i;
    for (i = 0; i < SIGNAL_COUNT; i++)
        if (signal_map[i].native == native)
            return signal_map[i].portable;
    return native;
}

static int native_signal(int portable)
{
    size_t i;
    for (i = 0; i < SIGNAL_COUNT; i++)
        if (signal_map[i].portable == portable)
            return signal_map[i].native;
    return -1;
}

int pal_wait(pal_child* c, int block, int32_t* status)
{
    int s;
    pid_t r;
    RETRY(r, waitpid(c->pid, &s, block ? 0 : WNOHANG));
    if (r < 0)
        return OS_ERROR();
    if (r == 0)
        return 0;
    *status = WIFSIGNALED(s) ? 256 + portable_signal(WTERMSIG(s)) : WEXITSTATUS(s);
    return 1;
}

void pal_child_free(pal_child* c)
{
    free(c);
}

int pal_kill(int64_t pid, int sig)
{
    int native = sig ? native_signal(sig) : 0;
    return native < 0 ? -U_EINVAL : kill((pid_t)pid, native) < 0 ? OS_ERROR() : 0;
}

/* ---- Signal descriptors ---------------------------------------------------------------------- */
/* Each has a pipe. The handler writes the signal number into all that want it. */

#define MAX_LISTENERS 16
static struct {
    int used;
    uint32_t mask; /* atomic: read by the handler */
    int fd;
} listeners[MAX_LISTENERS];
static int in_handler; /* atomic */
static pal_mutex* signal_lock;

static void on_signal(int native)
{
    int saved = errno, i;
    int sig = portable_signal(native);
    __atomic_add_fetch(&in_handler, 1, __ATOMIC_SEQ_CST);
    for (i = 0; i < MAX_LISTENERS; i++)
        if (__atomic_load_n(&listeners[i].mask, __ATOMIC_SEQ_CST) >> sig & 1) {
            uint8_t b = (uint8_t)sig;
            ssize_t ignored = write(listeners[i].fd, &b, 1); /* a full pipe drops the signal */
            (void)ignored;
        }
    __atomic_sub_fetch(&in_handler, 1, __ATOMIC_SEQ_CST);
    errno = saved;
}

/* Installs or removes handlers to match all masks. Lock held. */
static int update_handlers(void)
{
    uint32_t all = 0;
    size_t i;
    for (i = 0; i < MAX_LISTENERS; i++)
        all |= listeners[i].mask;
    for (i = 0; i < SIGNAL_COUNT; i++) {
        struct sigaction a, old;
        int want = all >> signal_map[i].portable & 1;
        if (signal_map[i].native == SIGKILL || sigaction(signal_map[i].native, NULL, &old) < 0)
            continue;
        if (want == (old.sa_handler == on_signal))
            continue;
        memset(&a, 0, sizeof a);
        a.sa_flags = SA_RESTART;
        sigfillset(&a.sa_mask);
        a.sa_handler = want ? on_signal : signal_map[i].native == SIGPIPE ? SIG_IGN : SIG_DFL;
        if (sigaction(signal_map[i].native, &a, NULL) < 0)
            return OS_ERROR();
    }
    return 0;
}

static pal_mutex* get_signal_lock(void)
{
    pal_mutex *m = __atomic_load_n(&signal_lock, __ATOMIC_SEQ_CST), *expected = NULL;
    if (m)
        return m;
    m = pal_mutex_new();
    if (m && !__atomic_compare_exchange_n(&signal_lock, &expected, m, 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST)) {
        pal_mutex_free(m);
        m = expected;
    }
    return m;
}

int pal_sig_open(uint32_t mask, pal_file** out)
{
    pal_mutex* lock = get_signal_lock();
    pal_file *r, *w;
    uint32_t i, known = 0;
    int e;
    for (i = 0; i < SIGNAL_COUNT; i++)
        if (signal_map[i].native != SIGKILL)
            known |= 1u << signal_map[i].portable;
    if (mask & ~known)
        return -U_EINVAL;
    if (!lock)
        return -U_ENOMEM;
    e = pal_pipe(&r, &w);
    if (e < 0)
        return e;
    pal_set_nonblock(w, 1);
    pal_mutex_lock(lock);
    for (i = 0; i < MAX_LISTENERS && listeners[i].used;)
        i++;
    if (i == MAX_LISTENERS)
        e = -U_EMFILE;
    else {
        listeners[i].used = 1;
        listeners[i].fd = w->fd;
        __atomic_store_n(&listeners[i].mask, mask, __ATOMIC_SEQ_CST);
        e = update_handlers();
    }
    pal_mutex_unlock(lock);
    if (i == MAX_LISTENERS) {
        pal_close(r);
        pal_close(w);
        return e;
    }
    free(w); /* the descriptor now belongs to the listener */
    r->kind = PAL_SIGNAL;
    r->signals = i;
    if (e < 0)
        pal_close(r);
    else
        *out = r;
    return e;
}

/* The read end is closed by the caller. */
void pal_signal_close(pal_file* f)
{
    pal_mutex_lock(signal_lock);
    __atomic_store_n(&listeners[f->signals].mask, 0, __ATOMIC_SEQ_CST);
    update_handlers();
    while (__atomic_load_n(&in_handler, __ATOMIC_SEQ_CST)) /* it may have seen the old mask */
        pal_yield();
    close(listeners[f->signals].fd);
    listeners[f->signals].used = 0;
    pal_mutex_unlock(signal_lock);
}
