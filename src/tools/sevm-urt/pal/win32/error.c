#include "win32.h"

#include <stdio.h>

int pal_trace;

/* Win32 and Winsock codes do not overlap. */
int pal_map_error(int e)
{
    switch (e) {
    case ERROR_FILE_NOT_FOUND: case ERROR_PATH_NOT_FOUND: case ERROR_INVALID_DRIVE:
    case ERROR_BAD_NETPATH: case ERROR_BAD_NET_NAME: case ERROR_BAD_PATHNAME:
    case ERROR_ENVVAR_NOT_FOUND: case ERROR_MOD_NOT_FOUND: case ERROR_PROC_NOT_FOUND:
        return -U_ENOENT;
    case ERROR_ACCESS_DENIED: case ERROR_CANNOT_MAKE: case ERROR_NETWORK_ACCESS_DENIED:
    case ERROR_DELETE_PENDING: case ERROR_CANT_ACCESS_FILE:
        return -U_EACCES;
    case ERROR_PRIVILEGE_NOT_HELD: return -U_EPERM;
    case ERROR_SHARING_VIOLATION: case ERROR_LOCK_VIOLATION: case ERROR_BUSY:
    case ERROR_CURRENT_DIRECTORY: case ERROR_PIPE_BUSY: case ERROR_USER_MAPPED_FILE:
        return -U_EBUSY;
    case ERROR_FILE_EXISTS: case ERROR_ALREADY_EXISTS: return -U_EEXIST;
    case ERROR_DIR_NOT_EMPTY: return -U_ENOTEMPTY;
    case ERROR_DIRECTORY: return -U_ENOTDIR;
    case ERROR_NOT_SAME_DEVICE: return -U_EXDEV;
    case ERROR_INVALID_HANDLE: return -U_EBADF;
    case ERROR_NOT_ENOUGH_MEMORY: case ERROR_OUTOFMEMORY: case ERROR_COMMITMENT_LIMIT:
    case ERROR_NO_SYSTEM_RESOURCES:
        return -U_ENOMEM;
    case ERROR_DISK_FULL: case ERROR_HANDLE_DISK_FULL: return -U_ENOSPC;
    case ERROR_FILE_TOO_LARGE: return -U_EFBIG;
    case ERROR_WRITE_PROTECT: return -U_EROFS;
    case ERROR_TOO_MANY_OPEN_FILES: return -U_EMFILE;
    case ERROR_TOO_MANY_LINKS: return -U_EMLINK;
    case ERROR_FILENAME_EXCED_RANGE: case ERROR_BUFFER_OVERFLOW: return -U_ENAMETOOLONG;
    case ERROR_INVALID_PARAMETER: case ERROR_INVALID_NAME: case ERROR_NEGATIVE_SEEK:
    case ERROR_NO_UNICODE_TRANSLATION: case ERROR_INVALID_FUNCTION: case ERROR_NOT_A_REPARSE_POINT:
    case ERROR_INVALID_FLAGS:
        return -U_EINVAL;
    case ERROR_BROKEN_PIPE: case ERROR_NO_DATA: case ERROR_PIPE_NOT_CONNECTED: return -U_EPIPE;
    case ERROR_NOT_SUPPORTED: case ERROR_CALL_NOT_IMPLEMENTED: return -U_EOPNOTSUPP;
    case ERROR_BAD_EXE_FORMAT: case ERROR_EXE_MACHINE_TYPE_MISMATCH: return -U_ENOEXEC;
    case ERROR_CANT_RESOLVE_FILENAME: case ERROR_STOPPED_ON_SYMLINK: return -U_ELOOP;
    case ERROR_SEEK_ON_DEVICE: return -U_ESPIPE;
    case ERROR_NOT_READY: case ERROR_DEV_NOT_EXIST: case ERROR_BAD_UNIT: return -U_ENODEV;
    case ERROR_ELEVATION_REQUIRED: return -U_EACCES;
    case ERROR_OPERATION_ABORTED: return -U_EINTR;
    case ERROR_SEM_TIMEOUT: case WAIT_TIMEOUT: return -U_ETIMEDOUT;
    case ERROR_CRC: case ERROR_READ_FAULT: case ERROR_WRITE_FAULT: case ERROR_GEN_FAILURE:
    case ERROR_IO_DEVICE: case ERROR_FILE_CORRUPT: case ERROR_DISK_CORRUPT:
        return -U_EIO;

    case WSAEINTR: return -U_EINTR;
    case WSAEBADF: return -U_EBADF;
    case WSAEACCES: return -U_EACCES;
    case WSAEFAULT: case WSAEINVAL: return -U_EINVAL;
    case WSAEMFILE: return -U_EMFILE;
    case WSAEWOULDBLOCK: return -U_EAGAIN;
    case WSAEINPROGRESS: return -U_EINPROGRESS;
    case WSAEALREADY: return -U_EALREADY;
    case WSAENOTSOCK: return -U_ENOTSOCK;
    case WSAEDESTADDRREQ: return -U_EDESTADDRREQ;
    case WSAEMSGSIZE: return -U_EMSGSIZE;
    case WSAEPROTOTYPE: return -U_EPROTOTYPE;
    case WSAENOPROTOOPT: return -U_ENOPROTOOPT;
    case WSAEPROTONOSUPPORT: case WSAESOCKTNOSUPPORT: return -U_EPROTONOSUPPORT;
    case WSAEOPNOTSUPP: return -U_EOPNOTSUPP;
    case WSAEPFNOSUPPORT: case WSAEAFNOSUPPORT: return -U_EAFNOSUPPORT;
    case WSAEADDRINUSE: return -U_EADDRINUSE;
    case WSAEADDRNOTAVAIL: return -U_EADDRNOTAVAIL;
    case WSAENETDOWN: case WSASYSNOTREADY: return -U_ENETDOWN;
    case WSAENETUNREACH: return -U_ENETUNREACH;
    case WSAENETRESET: case WSAECONNRESET: return -U_ECONNRESET;
    case WSAECONNABORTED: return -U_ECONNABORTED;
    case WSAENOBUFS: return -U_ENOBUFS;
    case WSAEISCONN: return -U_EISCONN;
    case WSAENOTCONN: return -U_ENOTCONN;
    case WSAESHUTDOWN: return -U_EPIPE;
    case WSAETIMEDOUT: return -U_ETIMEDOUT;
    case WSAECONNREFUSED: return -U_ECONNREFUSED;
    case WSAELOOP: return -U_ELOOP;
    case WSAENAMETOOLONG: return -U_ENAMETOOLONG;
    case WSAEHOSTDOWN: case WSAEHOSTUNREACH: return -U_EHOSTUNREACH;
    case WSAHOST_NOT_FOUND: case WSANO_DATA: return -U_ENOENT;
    case WSATRY_AGAIN: return -U_EAGAIN;
    case WSANO_RECOVERY: return -U_EIO;
    default:
        if (pal_trace)
            fprintf(stderr, "sevm-urt: Windows error %d has no portable number, EIO is used\n", e);
        return -U_EIO;
    }
}

/* ---- Text ----------------------------------------------------------------------------- */

wchar_t* pal_wide(const char* s, int* error)
{
    int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, s, -1, NULL, 0);
    wchar_t* w;
    if (n <= 0) {
        *error = OS_ERROR();
        return NULL;
    }
    w = (wchar_t*)malloc((size_t)n * sizeof *w);
    if (!w) {
        *error = -U_ENOMEM;
        return NULL;
    }
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, s, -1, w, n);
    return w;
}

int pal_text_wide(pal_text* t, const wchar_t* s, size_t n)
{
    int bytes = n ? WideCharToMultiByte(CP_UTF8, 0, s, (int)n, NULL, 0, NULL, NULL) : 0;
    t->p = (char*)malloc((size_t)bytes + 1);
    if (!t->p)
        return -U_ENOMEM;
    if (bytes)
        WideCharToMultiByte(CP_UTF8, 0, s, (int)n, t->p, bytes, NULL, NULL);
    t->p[bytes] = 0;
    t->n = (size_t)bytes;
    return 0;
}

wchar_t* pal_wide_path(const char* s, int* error)
{
    wchar_t *w, *full, *at;
    DWORD n;
    if (!*s) {
        *error = -U_ENOENT;
        return NULL;
    }
    w = pal_wide(s, error);
    if (!w)
        return NULL;
    for (at = w; *at; at++)
        if (*at == L'/')
            *at = L'\\';
    if (!wcsncmp(w, L"\\\\?\\", 4) || !wcsncmp(w, L"\\\\.\\", 4))
        return w;
    n = GetFullPathNameW(w, 0, NULL, NULL);
    if (n < MAX_PATH - 12) /* also directories with room for a short name */
        return w;
    full = (wchar_t*)malloc(((size_t)n + 8) * sizeof *full);
    if (!full) {
        free(w);
        *error = -U_ENOMEM;
        return NULL;
    }
    GetFullPathNameW(w, n, full + 8, NULL);
    free(w);
    /* The path starts at full + 8; put the prefix in front and move it down. */
    if (full[8] == L'\\' && full[9] == L'\\') {
        memcpy(full, L"\\\\?\\UNC", 7 * sizeof *full);
        memmove(full + 7, full + 9, (wcslen(full + 9) + 1) * sizeof *full);
    } else {
        memcpy(full, L"\\\\?\\", 4 * sizeof *full);
        memmove(full + 4, full + 8, (wcslen(full + 8) + 1) * sizeof *full);
    }
    return full;
}
