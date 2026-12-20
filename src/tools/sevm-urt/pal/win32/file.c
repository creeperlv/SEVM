#include "win32.h"

#define MAX_TRANSFER 0x7FFFF000u

pal_kind pal_file_kind(const pal_file* f)
{
    return f->kind;
}

int pal_file_new(pal_kind kind, HANDLE h, pal_file** out)
{
    pal_file* f = (pal_file*)calloc(1, sizeof *f);
    if (!f) {
        CloseHandle(h);
        return -U_ENOMEM;
    }
    f->kind = kind;
    f->h = h;
    f->s = INVALID_SOCKET;
    f->writable = 1;
    InitializeSRWLock(&f->position);
    *out = f;
    return 0;
}

int pal_std(int index, pal_file** out)
{
    static const DWORD names[] = { STD_INPUT_HANDLE, STD_OUTPUT_HANDLE, STD_ERROR_HANDLE };
    HANDLE h = GetStdHandle(names[index]), copy;
    DWORD type;
    int e;
    if (!h || h == INVALID_HANDLE_VALUE ||
        !DuplicateHandle(GetCurrentProcess(), h, GetCurrentProcess(), &copy, 0, FALSE, DUPLICATE_SAME_ACCESS))
        return -U_EBADF;
    type = GetFileType(copy);
    e = pal_file_new(type == FILE_TYPE_PIPE ? PAL_PIPE : type == FILE_TYPE_CHAR ? PAL_CHAR : PAL_FILE, copy, out);
    if (e == 0 && type == FILE_TYPE_PIPE) { /* a socket is reported as a pipe */
        int kind, size = sizeof kind;
        if (getsockopt((SOCKET)copy, SOL_SOCKET, SO_TYPE, (char*)&kind, &size) == 0) {
            (*out)->kind = PAL_SOCKET;
            (*out)->s = (SOCKET)copy;
            (*out)->h = NULL;
            (*out)->socket_type = kind;
        }
    }
    return e;
}

int pal_null(pal_file** out)
{
    HANDLE h = CreateFileW(L"NUL", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                           OPEN_EXISTING, 0, NULL);
    return h == INVALID_HANDLE_VALUE ? OS_ERROR() : pal_file_new(PAL_CHAR, h, out);
}

void pal_close(pal_file* f)
{
    if (f->kind == PAL_SIGNAL)
        pal_signal_close(f);
    if (f->kind == PAL_SOCKET)
        closesocket(f->s);
    else if (f->kind == PAL_DIR) {
        if (f->h != INVALID_HANDLE_VALUE)
            FindClose(f->h);
    } else
        CloseHandle(f->h);
    free(f);
}

/* ReadFile does not convert what is typed into a console to UTF-8. */
static int64_t read_console(pal_file* f, char* p, size_t n)
{
    size_t done = 0;
    if (!n)
        return 0;
    AcquireSRWLockExclusive(&f->position);
    if (!f->rest_count) {
        wchar_t w[2048];
        DWORD got, want = (DWORD)(n < 2000 ? (n + 2) / 3 : 660), start = 0;
        char bytes[2048 * 3 + 8];
        int count;
        if (f->high_surrogate) {
            w[0] = f->high_surrogate;
            start = 1;
            f->high_surrogate = 0;
        }
        if (!ReadConsoleW(f->h, w + start, want, &got, NULL)) {
            int e = OS_ERROR();
            ReleaseSRWLockExclusive(&f->position);
            return e;
        }
        if (!start && got && w[0] == 26) /* Ctrl+Z at the start of a line */
            got = 0;
        got += start;
        if (got && w[got - 1] >= 0xD800 && w[got - 1] < 0xDC00)
            f->high_surrogate = w[--got];
        count = got ? WideCharToMultiByte(CP_UTF8, 0, w, (int)got, bytes, sizeof bytes, NULL, NULL) : 0;
        done = (size_t)count < n ? (size_t)count : n;
        memcpy(p, bytes, done);
        f->rest_count = count - (int)done; /* at most 3 * want - n, so less than 8 */
        if (f->rest_count > (int)sizeof f->rest)
            f->rest_count = (int)sizeof f->rest;
        memcpy(f->rest, bytes + done, (size_t)f->rest_count);
    } else {
        done = (size_t)f->rest_count < n ? (size_t)f->rest_count : n;
        memcpy(p, f->rest, done);
        f->rest_count -= (int)done;
        memmove(f->rest, f->rest + done, (size_t)f->rest_count);
    }
    ReleaseSRWLockExclusive(&f->position);
    return (int64_t)done;
}

static int is_console(const pal_file* f)
{
    DWORD mode;
    return f->kind == PAL_CHAR && GetConsoleMode(f->h, &mode);
}

int64_t pal_read(pal_file* f, void* p, size_t n)
{
    DWORD got = 0, e = 0;
    if (f->kind == PAL_SOCKET)
        return pal_recv(f, p, n, 0, NULL);
    if (f->kind == PAL_SIGNAL)
        return pal_signal_read(f, p, n);
    if (is_console(f))
        return read_console(f, (char*)p, n);
    if (f->kind == PAL_FILE)
        AcquireSRWLockExclusive(&f->position);
    if (!ReadFile(f->h, p, n > MAX_TRANSFER ? MAX_TRANSFER : (DWORD)n, &got, NULL))
        e = GetLastError();
    if (f->kind == PAL_FILE)
        ReleaseSRWLockExclusive(&f->position);
    if (e == ERROR_BROKEN_PIPE || e == ERROR_HANDLE_EOF)
        return 0;
    if (e == ERROR_NO_DATA) /* a pipe that does not block */
        return -U_EAGAIN;
    if (e == ERROR_ACCESS_DENIED)
        return -U_EBADF; /* not open for reading */
    return e ? pal_map_error((int)e) : (int64_t)got;
}

static int64_t write_result(DWORD e, DWORD done)
{
    return e == ERROR_ACCESS_DENIED ? -U_EBADF : e ? pal_map_error((int)e) : (int64_t)done;
}

int64_t pal_write(pal_file* f, const void* p, size_t n)
{
    DWORD done = 0, e = 0, size = n > MAX_TRANSFER ? MAX_TRANSFER : (DWORD)n;
    OVERLAPPED end;
    if (f->kind == PAL_SOCKET)
        return pal_send(f, p, n, 0, NULL);
    if (f->kind == PAL_SIGNAL)
        return -U_EBADF;
    if (f->kind == PAL_FILE)
        AcquireSRWLockExclusive(&f->position);
    memset(&end, 0, sizeof end);
    end.Offset = end.OffsetHigh = 0xFFFFFFFF; /* atomically at the end */
    if (!WriteFile(f->h, p, size, &done, f->append ? &end : NULL))
        e = GetLastError();
    if (f->kind == PAL_FILE)
        ReleaseSRWLockExclusive(&f->position);
    if (!e && !done && n && f->kind == PAL_PIPE && f->nonblocking)
        return -U_EAGAIN;
    return write_result(e, done);
}

static int64_t positioned(pal_file* f, void* p, size_t n, int64_t offset, int write)
{
    LARGE_INTEGER zero, old;
    OVERLAPPED at;
    DWORD done = 0, e = 0, size = n > MAX_TRANSFER ? MAX_TRANSFER : (DWORD)n;
    if (f->kind != PAL_FILE)
        return -U_ESPIPE;
    memset(&at, 0, sizeof at);
    at.Offset = (DWORD)offset;
    at.OffsetHigh = (DWORD)(offset >> 32);
    if (write && f->append)
        at.Offset = at.OffsetHigh = 0xFFFFFFFF;
    zero.QuadPart = 0;
    AcquireSRWLockExclusive(&f->position);
    if (!SetFilePointerEx(f->h, zero, &old, FILE_CURRENT) ||
        !(write ? WriteFile(f->h, p, size, &done, &at) : ReadFile(f->h, p, size, &done, &at)))
        e = GetLastError();
    SetFilePointerEx(f->h, old, NULL, FILE_BEGIN);
    ReleaseSRWLockExclusive(&f->position);
    return e == ERROR_HANDLE_EOF ? 0 : write_result(e, done);
}

int64_t pal_pread(pal_file* f, void* p, size_t n, int64_t offset) { return positioned(f, p, n, offset, 0); }
int64_t pal_pwrite(pal_file* f, const void* p, size_t n, int64_t offset)
{
    return positioned(f, (void*)(uintptr_t)p, n, offset, 1);
}

int64_t pal_seek(pal_file* f, int64_t offset, int whence)
{
    LARGE_INTEGER move, at;
    BOOL ok;
    if (f->kind != PAL_FILE)
        return -U_ESPIPE;
    move.QuadPart = offset;
    AcquireSRWLockExclusive(&f->position);
    ok = SetFilePointerEx(f->h, move, &at, whence == 0 ? FILE_BEGIN : whence == 1 ? FILE_CURRENT : FILE_END);
    ReleaseSRWLockExclusive(&f->position);
    return ok ? at.QuadPart : OS_ERROR();
}

int pal_sync(pal_file* f)
{
    if (f->kind != PAL_FILE)
        return -U_EINVAL;
    return FlushFileBuffers(f->h) || !f->writable ? 0 : OS_ERROR();
}

int pal_truncate(pal_file* f, int64_t n)
{
    FILE_END_OF_FILE_INFO end;
    if (f->kind != PAL_FILE || !f->writable)
        return -U_EINVAL;
    end.EndOfFile.QuadPart = n;
    return SetFileInformationByHandle(f->h, FileEndOfFileInfo, &end, sizeof end) ? 0 : OS_ERROR();
}

int pal_isatty(pal_file* f)
{
    return is_console(f);
}

int pal_pipe(pal_file** read_end, pal_file** write_end)
{
    HANDLE r, w;
    int e;
    if (!CreatePipe(&r, &w, NULL, 65536))
        return OS_ERROR();
    e = pal_file_new(PAL_PIPE, r, read_end);
    if (e < 0) {
        CloseHandle(w);
        return e;
    }
    e = pal_file_new(PAL_PIPE, w, write_end);
    if (e < 0)
        pal_close(*read_end);
    return e;
}

int pal_set_nonblock(pal_file* f, int on)
{
    if (f->kind == PAL_SOCKET) {
        u_long v = (u_long)on;
        if (ioctlsocket(f->s, (long)FIONBIO, &v) != 0)
            return NET_ERROR();
    } else if (f->kind == PAL_PIPE) {
        DWORD mode = on ? PIPE_NOWAIT : PIPE_WAIT;
        if (!SetNamedPipeHandleState(f->h, &mode, NULL, NULL))
            return OS_ERROR();
    } else if (f->kind != PAL_SIGNAL && f->kind != PAL_FILE) {
        return -U_EOPNOTSUPP;
    }
    f->nonblocking = on;
    return 0;
}

/* ---- poll -------------------------------------------------------------------------------- */

static int16_t state_of(const pal_pollfd* p)
{
    pal_file* f = p->file;
    DWORD n;
    switch (f->kind) {
    case PAL_PIPE: {
        int16_t r = 0;
        if (p->events & U_POLLIN) {
            if (PeekNamedPipe(f->h, NULL, 0, NULL, &n, NULL))
                r |= n ? U_POLLIN : 0;
            else /* the other end is closed, or this is the write end */
                r |= GetLastError() == ERROR_BROKEN_PIPE ? U_POLLHUP : 0;
        }
        /* Windows cannot tell whether a write would block. */
        return (int16_t)(r | (p->events & U_POLLOUT));
    }
    case PAL_SIGNAL:
        return WaitForSingleObject(f->h, 0) == WAIT_OBJECT_0 ? p->events & U_POLLIN : 0;
    case PAL_CHAR:
        if (is_console(f) && (p->events & U_POLLIN) && WaitForSingleObject(f->h, 0) != WAIT_OBJECT_0 && !f->rest_count)
            return p->events & U_POLLOUT;
        return p->events;
    default:
        return p->events;
    }
}

int pal_poll(pal_pollfd* fds, size_t count, int64_t timeout_ms)
{
    WSAPOLLFD* sockets = (WSAPOLLFD*)calloc(count + 1, sizeof *sockets);
    size_t i, socket_count = 0, others = 0;
    ULONGLONG start = GetTickCount64();
    DWORD pause = 1;
    int ready = 0;
    if (!sockets)
        return -U_ENOMEM;
    for (i = 0; i < count; i++) {
        if (!fds[i].file)
            continue;
        if (fds[i].file->kind != PAL_SOCKET) {
            others++;
            continue;
        }
        sockets[socket_count].fd = fds[i].file->s;
        sockets[socket_count++].events =
            (SHORT)((fds[i].events & U_POLLIN ? POLLRDNORM : 0) | (fds[i].events & U_POLLOUT ? POLLWRNORM : 0));
    }
    for (;;) {
        ULONGLONG used = GetTickCount64() - start;
        int64_t left = timeout_ms < 0 ? -1 : used >= (ULONGLONG)timeout_ms ? 0 : timeout_ms - (int64_t)used;
        DWORD wait;
        size_t s = 0;
        ready = 0;
        for (i = 0; i < count; i++)
            if (fds[i].file && fds[i].file->kind != PAL_SOCKET)
                ready += (fds[i].revents = state_of(&fds[i])) != 0;
        /* Only sockets: one long wait. Otherwise short ones, since pipes cannot be waited for. */
        wait = ready || !left ? 0 : others ? pause : left < 0 || left > 60000 ? 60000 : (DWORD)left;
        if (left > 0 && wait > (DWORD)(left > 60000 ? 60000 : left))
            wait = (DWORD)left;
        if (socket_count) {
            if (WSAPoll(sockets, (ULONG)socket_count, (INT)wait) < 0) {
                ready = NET_ERROR();
                break;
            }
            for (i = 0; i < count; i++) {
                SHORT e;
                if (!fds[i].file || fds[i].file->kind != PAL_SOCKET)
                    continue;
                e = sockets[s++].revents;
                fds[i].revents = (int16_t)((e & POLLRDNORM ? U_POLLIN : 0) | (e & POLLWRNORM ? U_POLLOUT : 0) |
                                           (e & POLLERR ? U_POLLERR : 0) | (e & POLLHUP ? U_POLLHUP : 0) |
                                           (e & POLLNVAL ? U_POLLNVAL : 0));
                if ((fds[i].events & U_POLLIN) && (e & POLLHUP))
                    fds[i].revents |= U_POLLIN; /* a read gives the end, as on POSIX */
                ready += fds[i].revents != 0;
            }
        } else if (wait) {
            Sleep(wait);
        }
        if (ready || !left)
            break;
        pause = pause < 8 ? pause * 2 : 10;
    }
    free(sockets);
    return ready;
}
