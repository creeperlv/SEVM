/* Start, end, clocks, system information, dynamic libraries. */
#include "posix.h"

#include <dlfcn.h>
#include <signal.h>
#include <stdio.h>
#include <sys/utsname.h>
#include <time.h>
#ifdef __APPLE__
#include <sys/sysctl.h>
#endif

int pal_init(void)
{
    struct sigaction a;
    memset(&a, 0, sizeof a);
    a.sa_handler = SIG_IGN; /* writing to a closed pipe gives EPIPE */
    return sigaction(SIGPIPE, &a, NULL);
}

int pal_init_shared(int net)
{
    struct sigaction a;
    (void)net;
    /* A guest must not end the process by writing to a closed pipe. Handlers of the host stay. */
    if (sigaction(SIGPIPE, NULL, &a) < 0)
        return OS_ERROR();
    return (a.sa_flags & SA_SIGINFO) || a.sa_handler != SIG_DFL ? 0 : pal_init();
}

void pal_restore(void)
{
}

char** pal_arguments(int* argc, char** argv)
{
    (void)argc;
    return argv;
}

int pal_exit_code(int64_t code)
{
    return (int)(code & 0xFF);
}

void pal_exit(int64_t code)
{
    _exit(pal_exit_code(code));
}

static int clock_value(int (*get)(clockid_t, struct timespec*), int monotonic, int64_t* ns)
{
    struct timespec t;
    if (get(monotonic ? CLOCK_MONOTONIC : CLOCK_REALTIME, &t) < 0)
        return OS_ERROR();
    *ns = (int64_t)t.tv_sec * 1000000000 + t.tv_nsec;
    return 0;
}

int pal_clock(int monotonic, int64_t* ns) { return clock_value(clock_gettime, monotonic, ns); }
int pal_clock_resolution(int monotonic, int64_t* ns) { return clock_value(clock_getres, monotonic, ns); }

void pal_sleep(int64_t ns)
{
    struct timespec t;
    t.tv_sec = (time_t)(ns / 1000000000);
    t.tv_nsec = (long)(ns % 1000000000);
    while (nanosleep(&t, &t) < 0 && errno == EINTR) {}
}

int pal_utc_offset(int64_t unix_seconds, int32_t* out)
{
    time_t t = (time_t)unix_seconds;
    struct tm local;
    tzset();
    if (!localtime_r(&t, &local))
        return -U_EOVERFLOW;
    *out = (int32_t)local.tm_gmtoff;
    return 0;
}

int pal_os(void)
{
#if defined(__linux__)
    return 2;
#elif defined(__APPLE__)
    return 3;
#else
    return 255;
#endif
}

int pal_arch(void)
{
#if defined(__x86_64__)
    return 1;
#elif defined(__i386__)
    return 2;
#elif defined(__aarch64__)
    return 3;
#elif defined(__arm__)
    return 4;
#else
    return 255;
#endif
}

int64_t pal_cpu_count(void)
{
    long n = sysconf(_SC_NPROCESSORS_ONLN);
    return n > 0 ? n : 1;
}

int64_t pal_page_size(void)
{
    return sysconf(_SC_PAGESIZE);
}

int64_t pal_total_memory(void)
{
#ifdef __APPLE__
    int64_t n = 0;
    size_t size = sizeof n;
    return sysctlbyname("hw.memsize", &n, &size, NULL, 0) < 0 ? OS_ERROR() : n;
#else
    return (int64_t)sysconf(_SC_PHYS_PAGES) * sysconf(_SC_PAGESIZE);
#endif
}

int pal_os_version(pal_text* out)
{
    struct utsname u;
    if (uname(&u) < 0)
        return OS_ERROR();
    return pal_text_set(out, u.release, strlen(u.release));
}

#ifdef __APPLE__
#  define LIBRARY_SUFFIX ".dylib"
#else
#  define LIBRARY_SUFFIX ".so"
#endif

void* pal_dlopen(const char* path)
{
    char name[256];
    void* library = dlopen(path, RTLD_NOW | RTLD_LOCAL);
    int length;
    if (library || strchr(path, '/'))
        return library;
    length = snprintf(name, sizeof name, "lib%s" LIBRARY_SUFFIX, path);
    if (length < 0 || (size_t)length >= sizeof name)
        return NULL;
    return dlopen(name, RTLD_NOW | RTLD_LOCAL);
}

void* pal_dlsym(void* library, const char* name)
{
    return dlsym(library, name);
}

void pal_dlclose(void* library)
{
    dlclose(library);
}
