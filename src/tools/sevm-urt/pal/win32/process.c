#include "win32.h"

#include <stdio.h>
#include <tlhelp32.h>

struct pal_child { HANDLE h; };

int64_t pal_getpid(void) { return GetCurrentProcessId(); }
int64_t pal_getuid(void) { return -U_ENOSYS; }
int64_t pal_getgid(void) { return -U_ENOSYS; }

int64_t pal_getppid(void)
{
    PROCESSENTRY32W e;
    DWORD self = GetCurrentProcessId();
    HANDLE list = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    int64_t parent = -U_EIO;
    BOOL more;
    if (list == INVALID_HANDLE_VALUE)
        return OS_ERROR();
    e.dwSize = sizeof e;
    for (more = Process32FirstW(list, &e); more; more = Process32NextW(list, &e))
        if (e.th32ProcessID == self)
            parent = e.th32ParentProcessID;
    CloseHandle(list);
    return parent;
}

/* ---- Environment and working directory --------------------------------------------- */

int pal_getenv(const char* name, pal_text* out)
{
    int e = 0;
    DWORD n;
    wchar_t *w = pal_wide(name, &e), *v = NULL;
    if (!w)
        return e;
    n = GetEnvironmentVariableW(w, NULL, 0);
    if (!n && GetLastError() == ERROR_ENVVAR_NOT_FOUND)
        e = -U_ENOENT;
    else if (!(v = (wchar_t*)calloc((size_t)n + 1, sizeof *v)))
        e = -U_ENOMEM;
    else {
        n = GetEnvironmentVariableW(w, v, n + 1);
        e = pal_text_wide(out, v, n);
    }
    free(v);
    free(w);
    return e;
}

int pal_setenv(const char* name, const char* value)
{
    int e = 0;
    wchar_t *w = pal_wide(name, &e), *v = NULL;
    if (w && value)
        v = pal_wide(value, &e);
    if (e == 0 && !SetEnvironmentVariableW(w, v)) {
        e = OS_ERROR();
        if (!value && e == -U_ENOENT)
            e = 0;
    }
    free(v);
    free(w);
    return e;
}

char** pal_environ(void)
{
    wchar_t *block = GetEnvironmentStringsW(), *at;
    size_t n = 0;
    char** list;
    for (at = block; at && *at; at += wcslen(at) + 1)
        n += *at != L'='; /* hidden entries with the directory of each drive */
    list = block ? (char**)calloc(n + 1, sizeof *list) : NULL;
    n = 0;
    for (at = block; list && *at; at += wcslen(at) + 1) {
        pal_text t;
        if (*at == L'=')
            continue;
        if (pal_text_wide(&t, at, wcslen(at)) < 0) {
            pal_free_list(list);
            list = NULL;
            break;
        }
        list[n++] = t.p;
    }
    if (block)
        FreeEnvironmentStringsW(block);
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
    DWORD n = GetCurrentDirectoryW(0, NULL);
    wchar_t* w = (wchar_t*)malloc(((size_t)n + 1) * sizeof *w);
    int e;
    if (!w)
        return -U_ENOMEM;
    n = GetCurrentDirectoryW(n + 1, w);
    e = n ? pal_text_wide(out, w, n) : OS_ERROR();
    free(w);
    return e;
}

int pal_chdir(const char* path)
{
    int e = 0;
    wchar_t* w = pal_wide_path(path, &e);
    if (w && !SetCurrentDirectoryW(w))
        e = OS_ERROR();
    free(w);
    return e;
}

/* ---- Child processes -------------------------------------------------------------------- */

typedef struct wide_buffer {
    wchar_t* p;
    size_t n, capacity;
    int failed;
} wide_buffer;

static void put(wide_buffer* b, const wchar_t* s, size_t n)
{
    if (b->n + n > b->capacity) {
        size_t c = (b->n + n) * 2 + 64;
        wchar_t* p = b->failed ? NULL : (wchar_t*)realloc(b->p, c * sizeof *p);
        if (!p) {
            b->failed = 1;
            return;
        }
        b->p = p;
        b->capacity = c;
    }
    memcpy(b->p + b->n, s, n * sizeof *s);
    b->n += n;
}

/* Quotes an argument so that CommandLineToArgvW and the C runtime read it back.
 * Simple ones stay as they are, since cmd.exe does not know a quoted "/c". */
static void put_argument(wide_buffer* b, const wchar_t* s)
{
    size_t slashes = 0;
    if (b->n)
        put(b, L" ", 1);
    if (*s && !wcspbrk(s, L" \t\n\v\"")) {
        put(b, s, wcslen(s));
        return;
    }
    put(b, L"\"", 1);
    for (;; s++) {
        if (*s == L'\\') {
            slashes++;
            continue;
        }
        if (*s == L'"' || !*s) /* doubled before a quote */
            slashes = slashes * 2 + (*s != 0);
        for (; slashes; slashes--)
            put(b, L"\\", 1);
        if (!*s)
            break;
        put(b, s, 1);
    }
    put(b, L"\"", 1);
}

static int is_file(const wchar_t* path)
{
    DWORD a = GetFileAttributesW(path);
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

/* Tries <dir>\<name> and the same with .exe. */
static wchar_t* try_program(const wchar_t* dir, size_t n, const wchar_t* name)
{
    wide_buffer b = { NULL, 0, 0, 0 };
    if (n) {
        put(&b, dir, n);
        put(&b, L"\\", 1);
    }
    put(&b, name, wcslen(name) + 1);
    if (!b.failed && is_file(b.p))
        return b.p;
    b.n--;
    put(&b, L".exe", 5);
    if (!b.failed && is_file(b.p))
        return b.p;
    free(b.p);
    return NULL;
}

static wchar_t* find_program(const pal_spawn_args* a, int* error)
{
    wchar_t *w, *found = NULL;
    if (a->search_path && !strpbrk(a->path, "/\\:")) {
        DWORD n = GetEnvironmentVariableW(L"PATH", NULL, 0);
        wchar_t *path = (wchar_t*)calloc((size_t)n + 1, sizeof *path), *at = path;
        w = *a->path ? pal_wide(a->path, error) : NULL;
        if (path)
            GetEnvironmentVariableW(L"PATH", path, n + 1);
        while (w && at && *at && !found) {
            size_t length = wcscspn(at, L";");
            if (length > 1 && at[0] != L'"')
                found = try_program(at, length, w);
            at += length + (at[length] == L';');
        }
        free(path);
    } else {
        w = pal_wide_path(a->path, error);
        if (w)
            found = try_program(NULL, 0, w);
    }
    if (!found && !*error)
        *error = -U_ENOENT;
    free(w);
    if (found) {
        const wchar_t* dot = wcsrchr(found, L'.');
        if (dot && (!_wcsicmp(dot, L".bat") || !_wcsicmp(dot, L".cmd"))) {
            free(found); /* cmd.exe reads arguments by other rules, so they cannot be passed safely */
            found = NULL;
            *error = -U_ENOEXEC;
        }
    }
    return found;
}

int64_t pal_spawn(const pal_spawn_args* a, pal_child** out)
{
    wide_buffer line = { NULL, 0, 0, 0 }, env = { NULL, 0, 0, 0 };
    int e = 0, i, count = 0;
    wchar_t *program = find_program(a, &e), *cwd = NULL, *w;
    HANDLE std[3] = { NULL, NULL, NULL };
    STARTUPINFOEXW si;
    PROCESS_INFORMATION pi;
    SIZE_T size = 0;
    const char* const* s;
    pal_child* child = (pal_child*)malloc(sizeof *child);
    memset(&si, 0, sizeof si);
    memset(&pi, 0, sizeof pi);
    if (!child && !e)
        e = -U_ENOMEM;
    if (!e && (w = pal_wide(a->path, &e)) != NULL) {
        put_argument(&line, w);
        free(w);
    }
    for (s = a->args; !e && *s; s++)
        if ((w = pal_wide(*s, &e)) != NULL) {
            put_argument(&line, w);
            free(w);
        }
    put(&line, L"", 1);
    for (s = a->env; !e && s && *s; s++)
        if ((w = pal_wide(*s, &e)) != NULL) {
            put(&env, w, wcslen(w) + 1);
            free(w);
        }
    put(&env, L"\0", 2); /* also if it is empty */
    if (!e && a->cwd)
        cwd = pal_wide_path(a->cwd, &e);
    if (!e && (line.failed || env.failed))
        e = -U_ENOMEM;
    for (i = 0; !e && i < 3; i++) {
        HANDLE h = a->std[i]->kind == PAL_SOCKET ? (HANDLE)a->std[i]->s : a->std[i]->h;
        if (DuplicateHandle(GetCurrentProcess(), h, GetCurrentProcess(), &std[i], 0, TRUE, DUPLICATE_SAME_ACCESS))
            count++;
        else
            e = OS_ERROR();
    }
    if (!e) {
        /* Only these three handles are inherited, whatever other threads do. */
        InitializeProcThreadAttributeList(NULL, 1, 0, &size);
        si.lpAttributeList = (LPPROC_THREAD_ATTRIBUTE_LIST)malloc(size);
        if (!si.lpAttributeList)
            e = -U_ENOMEM;
        else if (!InitializeProcThreadAttributeList(si.lpAttributeList, 1, 0, &size) ||
                 !UpdateProcThreadAttribute(si.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, std, sizeof std, NULL, NULL))
            e = OS_ERROR();
    }
    if (!e) {
        si.StartupInfo.cb = sizeof si;
        si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
        si.StartupInfo.hStdInput = std[0];
        si.StartupInfo.hStdOutput = std[1];
        si.StartupInfo.hStdError = std[2];
        if (!CreateProcessW(program, line.p, NULL, NULL, TRUE, EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
                            a->env ? env.p : NULL, cwd, &si.StartupInfo, &pi))
            e = OS_ERROR();
        DeleteProcThreadAttributeList(si.lpAttributeList);
    }
    free(si.lpAttributeList);
    for (i = 0; i < count; i++)
        CloseHandle(std[i]);
    free(line.p);
    free(env.p);
    free(program);
    free(cwd);
    if (e) {
        free(child);
        return e;
    }
    CloseHandle(pi.hThread);
    child->h = pi.hProcess;
    *out = child;
    return pi.dwProcessId;
}

int pal_wait(pal_child* c, int block, int32_t* status)
{
    DWORD code;
    if (WaitForSingleObject(c->h, block ? INFINITE : 0) == WAIT_TIMEOUT)
        return 0;
    if (!GetExitCodeProcess(c->h, &code))
        return OS_ERROR();
    *status = (int32_t)code; /* pal_kill uses 256 + signal as the code */
    return 1;
}

void pal_child_free(pal_child* c)
{
    CloseHandle(c->h);
    free(c);
}

int pal_kill(int64_t pid, int sig)
{
    HANDLE h;
    int e = 0;
    if (sig != 0 && sig != 2 && sig != 9 && sig != 15)
        return -U_EINVAL;
    if (pid == (int64_t)GetCurrentProcessId() && (sig == 2 || sig == 15) && pal_signal_raise(sig))
        return 0;
    if (sig == 2 && pid != (int64_t)GetCurrentProcessId())
        return -U_EINVAL;
    h = OpenProcess(sig ? PROCESS_TERMINATE | SYNCHRONIZE : SYNCHRONIZE, FALSE, (DWORD)pid);
    if (!h)
        return GetLastError() == ERROR_INVALID_PARAMETER ? -U_ESRCH : OS_ERROR();
    if (WaitForSingleObject(h, 0) == WAIT_OBJECT_0)
        e = -U_ESRCH;
    else if (sig && !TerminateProcess(h, (UINT)(256 + sig)))
        e = OS_ERROR();
    CloseHandle(h);
    return e;
}

/* ---- Signal descriptors ---------------------------------------------------------------------- */

static SRWLOCK signal_lock = SRWLOCK_INIT;
static pal_file* listeners;
static int handler_installed;

int pal_signal_raise(int sig)
{
    pal_file* f;
    int taken = 0;
    AcquireSRWLockExclusive(&signal_lock);
    for (f = listeners; f; f = f->next_listener)
        if (f->signal_mask >> sig & 1) {
            taken = 1;
            if (f->signal_count < (int)sizeof f->signals)
                f->signals[f->signal_count++] = (uint8_t)sig;
            SetEvent(f->h);
        }
    ReleaseSRWLockExclusive(&signal_lock);
    return taken;
}

/* Runs on a thread of the system. */
static BOOL WINAPI on_console_event(DWORD event)
{
    if (event == CTRL_C_EVENT)
        return pal_signal_raise(2);
    if (!pal_signal_raise(15))
        return FALSE;
    if (event != CTRL_BREAK_EVENT)
        Sleep(INFINITE); /* the process is ended when this returns, or after some seconds */
    return TRUE;
}

int pal_sig_open(uint32_t mask, pal_file** out)
{
    HANDLE h;
    int e;
    if (mask & ~(1u << 2 | 1u << 15))
        return -U_EINVAL;
    h = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!h)
        return OS_ERROR();
    e = pal_file_new(PAL_SIGNAL, h, out);
    if (e < 0)
        return e;
    (*out)->signal_mask = mask;
    AcquireSRWLockExclusive(&signal_lock);
    (*out)->next_listener = listeners;
    listeners = *out;
    if (!handler_installed)
        handler_installed = SetConsoleCtrlHandler(on_console_event, TRUE);
    ReleaseSRWLockExclusive(&signal_lock);
    return 0;
}

void pal_signal_close(pal_file* f)
{
    pal_file** link = &listeners;
    AcquireSRWLockExclusive(&signal_lock);
    while (*link != f)
        link = &(*link)->next_listener;
    *link = f->next_listener;
    ReleaseSRWLockExclusive(&signal_lock);
}

int64_t pal_signal_read(pal_file* f, void* p, size_t n)
{
    uint8_t* out = (uint8_t*)p;
    int count = 0, i;
    if (n < 4)
        return -U_EINVAL;
    while (!count) {
        if (!f->nonblocking)
            WaitForSingleObject(f->h, INFINITE);
        AcquireSRWLockExclusive(&signal_lock);
        count = f->signal_count < (int)(n / 4 > 64 ? 64 : n / 4) ? f->signal_count : (int)(n / 4);
        memset(out, 0, (size_t)count * 4);
        for (i = 0; i < count; i++)
            out[i * 4] = f->signals[i];
        f->signal_count -= count;
        memmove(f->signals, f->signals + count, (size_t)f->signal_count);
        if (!f->signal_count)
            ResetEvent(f->h);
        ReleaseSRWLockExclusive(&signal_lock);
        if (!count && f->nonblocking)
            return -U_EAGAIN;
    }
    return count * 4;
}
