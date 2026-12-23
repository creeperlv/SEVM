/* Start, end, clocks, system information, dynamic libraries. */
#include "win32.h"

#include <shellapi.h>

static UINT old_output_cp;

int pal_init(void)
{
    WSADATA data;
    UINT cp = GetConsoleOutputCP();
    if (cp && cp != CP_UTF8 && SetConsoleOutputCP(CP_UTF8))
        old_output_cp = cp;
    return WSAStartup(MAKEWORD(2, 2), &data) == 0 ? 0 : -U_EIO;
}

int pal_init_shared(int net)
{
    WSADATA data;
    return !net || WSAStartup(MAKEWORD(2, 2), &data) == 0 ? 0 : -U_EIO;
}

void pal_restore(void)
{
    if (old_output_cp)
        SetConsoleOutputCP(old_output_cp);
}

char** pal_arguments(int* argc, char** argv)
{
    int n, i;
    wchar_t** w = CommandLineToArgvW(GetCommandLineW(), &n);
    char** list = w ? (char**)calloc((size_t)n + 1, sizeof *list) : NULL;
    (void)argv;
    for (i = 0; list && i < n; i++) {
        pal_text t;
        if (pal_text_wide(&t, w[i], wcslen(w[i])) < 0) {
            pal_free_list(list);
            list = NULL;
            break;
        }
        list[i] = t.p;
    }
    LocalFree(w);
    *argc = n;
    return list;
}

int pal_exit_code(int64_t code)
{
    return (int)code;
}

/* Not ExitProcess: it runs DLL code after killing threads that may hold locks. */
void pal_exit(int64_t code)
{
    TerminateProcess(GetCurrentProcess(), (UINT)pal_exit_code(code));
}

int pal_clock(int monotonic, int64_t* ns)
{
    if (monotonic) {
        LARGE_INTEGER f, t;
        QueryPerformanceFrequency(&f);
        QueryPerformanceCounter(&t);
        *ns = t.QuadPart / f.QuadPart * 1000000000 + t.QuadPart % f.QuadPart * 1000000000 / f.QuadPart;
    } else {
        FILETIME t;
        GetSystemTimePreciseAsFileTime(&t);
        *ns = ((int64_t)((uint64_t)t.dwHighDateTime << 32 | t.dwLowDateTime) - INT64_C(116444736000000000)) * 100;
    }
    return 0;
}

int pal_clock_resolution(int monotonic, int64_t* ns)
{
    LARGE_INTEGER f;
    QueryPerformanceFrequency(&f);
    *ns = monotonic ? (1000000000 + f.QuadPart - 1) / f.QuadPart : 100;
    return 0;
}

void pal_sleep(int64_t ns)
{
    LARGE_INTEGER due;
    HANDLE timer;
    if (ns == 0) {
        SwitchToThread();
        return;
    }
    timer = CreateWaitableTimerExW(NULL, NULL, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
    if (!timer)
        timer = CreateWaitableTimerExW(NULL, NULL, 0, TIMER_ALL_ACCESS);
    due.QuadPart = -((ns - 1) / 100 + 1);
    if (timer && SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE))
        WaitForSingleObject(timer, INFINITE);
    else
        Sleep((DWORD)(ns / 1000000 + 1));
    if (timer)
        CloseHandle(timer);
}

int pal_utc_offset(int64_t unix_seconds, int32_t* out)
{
    ULARGE_INTEGER t, l;
    FILETIME utc, local;
    SYSTEMTIME s, ls;
    if (unix_seconds < INT64_C(-11644473600) || unix_seconds > INT64_C(253402300799))
        return -U_EOVERFLOW;
    t.QuadPart = (uint64_t)(unix_seconds + INT64_C(11644473600)) * 10000000;
    utc.dwLowDateTime = t.LowPart;
    utc.dwHighDateTime = t.HighPart;
    if (!FileTimeToSystemTime(&utc, &s) || !SystemTimeToTzSpecificLocalTimeEx(NULL, &s, &ls) ||
        !SystemTimeToFileTime(&ls, &local))
        return OS_ERROR();
    l.LowPart = local.dwLowDateTime;
    l.HighPart = local.dwHighDateTime;
    *out = (int32_t)((int64_t)(l.QuadPart - t.QuadPart) / 10000000);
    return 0;
}

int pal_os(void) { return 1; }

int pal_arch(void)
{
#if defined(_M_X64)
    return 1;
#elif defined(_M_IX86)
    return 2;
#elif defined(_M_ARM64)
    return 3;
#else
    return 255;
#endif
}

int64_t pal_cpu_count(void)
{
    return GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
}

int64_t pal_page_size(void)
{
    SYSTEM_INFO info;
    GetSystemInfo(&info);
    return info.dwPageSize;
}

int64_t pal_total_memory(void)
{
    MEMORYSTATUSEX m;
    m.dwLength = sizeof m;
    return GlobalMemoryStatusEx(&m) ? (int64_t)m.ullTotalPhys : OS_ERROR();
}

int pal_os_version(pal_text* out)
{
    /* GetVersionEx reports an old version without a manifest. */
    typedef LONG(WINAPI * get_version)(OSVERSIONINFOW*);
    OSVERSIONINFOW v;
    wchar_t text[64];
    get_version f = (get_version)(void (*)(void))GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion");
    memset(&v, 0, sizeof v);
    v.dwOSVersionInfoSize = sizeof v;
    if (!f || f(&v) != 0)
        return -U_EIO;
    wsprintfW(text, L"%lu.%lu.%lu", v.dwMajorVersion, v.dwMinorVersion, v.dwBuildNumber);
    return pal_text_wide(out, text, wcslen(text));
}

void* pal_dlopen(const char* path)
{
    int e;
    wchar_t *w = pal_wide(path, &e), *at;
    HMODULE h;
    if (!w)
        return NULL;
    for (at = w; *at; at++)
        if (*at == L'/')
            *at = L'\\';
    h = LoadLibraryW(w);
    free(w);
    return h;
}

void* pal_dlsym(void* library, const char* name)
{
    return (void*)(uintptr_t)GetProcAddress((HMODULE)library, name);
}

void pal_dlclose(void* library)
{
    FreeLibrary((HMODULE)library);
}
