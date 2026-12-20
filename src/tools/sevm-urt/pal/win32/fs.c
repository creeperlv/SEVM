#include "win32.h"

#include <winioctl.h>

#define SHARE_ALL (FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE)
#define WIDE(name, path)                       \
    int name##_error = 0;                      \
    wchar_t* name = pal_wide_path(path, &name##_error); \
    if (!name)                                 \
    return name##_error

/* Frees the path without losing the error of the call before. */
static int finish(BOOL ok, wchar_t* path)
{
    int e = ok ? 0 : OS_ERROR();
    free(path);
    return e;
}

int pal_open(const char* path, uint32_t flags, uint32_t mode, pal_file** out)
{
    DWORD access = flags & U_RDWR ? GENERIC_READ | GENERIC_WRITE : flags & U_WRONLY ? GENERIC_WRITE : GENERIC_READ;
    DWORD how = (flags & (U_CREAT | U_EXCL)) == (U_CREAT | U_EXCL) ? CREATE_NEW
                : flags & U_CREAT                                  ? OPEN_ALWAYS
                                                                   : OPEN_EXISTING;
    DWORD type, attributes;
    HANDLE h;
    int e;
    WIDE(w, path);
    h = CreateFileW(w, access, SHARE_ALL, NULL, how,
                    (flags & U_CREAT) && !(mode & 0200) ? FILE_ATTRIBUTE_READONLY : FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) {
        e = OS_ERROR();
        attributes = GetFileAttributesW(w);
        if (e == -U_EACCES && attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY))
            e = how == CREATE_NEW ? -U_EEXIST : -U_EISDIR;
        free(w);
        return e;
    }
    free(w);
    if ((flags & U_TRUNC) && GetFileType(h) == FILE_TYPE_DISK && !SetEndOfFile(h)) {
        e = OS_ERROR();
        CloseHandle(h);
        return e;
    }
    type = GetFileType(h);
    e = pal_file_new(type == FILE_TYPE_PIPE ? PAL_PIPE : type == FILE_TYPE_CHAR ? PAL_CHAR : PAL_FILE, h, out);
    if (e == 0) {
        (*out)->append = type == FILE_TYPE_DISK && (flags & U_APPEND);
        (*out)->writable = (flags & 3) != 0;
    }
    return e;
}

/* ---- stat --------------------------------------------------------------------------------- */

#define EPOCH_1970 INT64_C(116444736000000000)

static int64_t to_ns(LARGE_INTEGER t)
{
    return (t.QuadPart - EPOCH_1970) * 100;
}

static int is_executable_name(const wchar_t* path)
{
    const wchar_t* dot = wcsrchr(path, L'.');
    return dot && (!_wcsicmp(dot, L".exe") || !_wcsicmp(dot, L".com") || !_wcsicmp(dot, L".bat") || !_wcsicmp(dot, L".cmd"));
}

/* The layout is documented, but only driver headers have it. */
typedef struct reparse_data {
    ULONG tag;
    USHORT length, reserved;
    USHORT substitute_offset, substitute_length, print_offset, print_length;
    WCHAR rest[1]; /* symbolic links start with ULONG flags */
} reparse_data;

/* The target of a link. -U_EINVAL if the file is not one. */
static int read_link(HANDLE h, pal_text* out)
{
    union { reparse_data d; uint8_t bytes[MAXIMUM_REPARSE_DATA_BUFFER_SIZE]; }* u = malloc(sizeof *u);
    DWORD n;
    int e;
    if (!u)
        return -U_ENOMEM;
    if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, NULL, 0, u, sizeof *u, &n, NULL))
        e = OS_ERROR();
    else if (u->d.tag != IO_REPARSE_TAG_SYMLINK && u->d.tag != IO_REPARSE_TAG_MOUNT_POINT)
        e = -U_EINVAL;
    else {
        const WCHAR* names = u->d.rest + (u->d.tag == IO_REPARSE_TAG_SYMLINK ? 2 : 0);
        const WCHAR* name = names + u->d.print_offset / 2;
        size_t length = u->d.print_length / 2;
        if (!length) { /* some tools write only the other one, which starts with \??\ */
            name = names + u->d.substitute_offset / 2;
            length = u->d.substitute_length / 2;
            if (length >= 4 && !wcsncmp(name, L"\\??\\", 4)) {
                name += 4;
                length -= 4;
            }
        }
        e = pal_text_wide(out, name, length);
    }
    free(u);
    return e;
}

static int stat_handle(HANDLE h, const wchar_t* path, pal_stat* out)
{
    FILE_BASIC_INFO basic;
    BY_HANDLE_FILE_INFORMATION info;
    DWORD type = GetFileType(h);
    memset(out, 0, sizeof *out);
    out->nlink = 1;
    if (type != FILE_TYPE_DISK) {
        out->mode = (type == FILE_TYPE_PIPE ? U_FIFO : U_CHR) | 0666;
        return 0;
    }
    if (!GetFileInformationByHandle(h, &info) ||
        !GetFileInformationByHandleEx(h, FileBasicInfo, &basic, sizeof basic))
        return OS_ERROR();
    out->dev = info.dwVolumeSerialNumber;
    out->ino = (uint64_t)info.nFileIndexHigh << 32 | info.nFileIndexLow;
    out->nlink = info.nNumberOfLinks;
    out->atime_ns = to_ns(basic.LastAccessTime);
    out->mtime_ns = to_ns(basic.LastWriteTime);
    out->ctime_ns = to_ns(basic.ChangeTime);
    if (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) {
        pal_text target = { NULL, 0 };
        if (read_link(h, &target) == 0) {
            out->mode = U_LNK | 0777;
            out->size = (int64_t)target.n;
            free(target.p);
            return 0;
        }
    }
    if (info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
        out->mode = U_DIR | 0755;
        return 0;
    }
    out->size = (int64_t)((uint64_t)info.nFileSizeHigh << 32 | info.nFileSizeLow);
    out->mode = U_REG | (info.dwFileAttributes & FILE_ATTRIBUTE_READONLY ? 0444 : 0644) |
                (path && is_executable_name(path) ? 0111 : 0);
    return 0;
}

static HANDLE open_any(const wchar_t* path, DWORD access, int follow)
{
    return CreateFileW(path, access, SHARE_ALL, NULL, OPEN_EXISTING,
                       FILE_FLAG_BACKUP_SEMANTICS | (follow ? 0 : FILE_FLAG_OPEN_REPARSE_POINT), NULL);
}

int pal_stat_path(const char* path, int follow, pal_stat* out)
{
    HANDLE h;
    int e;
    WIDE(w, path);
    h = open_any(w, FILE_READ_ATTRIBUTES, follow);
    e = h == INVALID_HANDLE_VALUE ? OS_ERROR() : stat_handle(h, w, out);
    if (h != INVALID_HANDLE_VALUE)
        CloseHandle(h);
    free(w);
    return e;
}

int pal_stat_file(pal_file* f, pal_stat* out)
{
    if (f->kind == PAL_DIR)
        return -U_EOPNOTSUPP;
    if (f->kind != PAL_SOCKET && f->kind != PAL_SIGNAL)
        return stat_handle(f->h, NULL, out);
    memset(out, 0, sizeof *out);
    out->nlink = 1;
    out->mode = (f->kind == PAL_SOCKET ? U_SOCK : U_FIFO) | 0600;
    return 0;
}

/* ---- Changes ---------------------------------------------------------------------------------- */

int pal_mkdir(const char* path, uint32_t mode)
{
    (void)mode;
    WIDE(w, path);
    return finish(CreateDirectoryW(w, NULL), w);
}

/* The name disappears at once, even if the file is open somewhere. */
static int delete_now(const wchar_t* path)
{
    FILE_DISPOSITION_INFO_EX info;
    HANDLE h = open_any(path, DELETE, 0);
    BOOL ok;
    int e = 0;
    if (h == INVALID_HANDLE_VALUE)
        return OS_ERROR();
    info.Flags = FILE_DISPOSITION_FLAG_DELETE | FILE_DISPOSITION_FLAG_POSIX_SEMANTICS |
                 FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE;
    ok = SetFileInformationByHandle(h, FileDispositionInfoEx, &info, sizeof info);
    if (!ok && (GetLastError() == ERROR_INVALID_PARAMETER || GetLastError() == ERROR_NOT_SUPPORTED ||
                GetLastError() == ERROR_INVALID_FUNCTION)) { /* not NTFS */
        FILE_DISPOSITION_INFO old;
        old.DeleteFile = TRUE;
        ok = SetFileInformationByHandle(h, FileDispositionInfo, &old, sizeof old);
    }
    if (!ok)
        e = OS_ERROR();
    CloseHandle(h);
    return e;
}

static int remove_path(const char* path, int directory)
{
    DWORD a;
    int e;
    WIDE(w, path);
    a = GetFileAttributesW(w);
    if (a == INVALID_FILE_ATTRIBUTES)
        e = OS_ERROR();
    else if (a & FILE_ATTRIBUTE_REPARSE_POINT) /* a link to a directory is not a directory */
        e = directory ? -U_ENOTDIR : delete_now(w);
    else if (!(a & FILE_ATTRIBUTE_DIRECTORY) == directory)
        e = directory ? -U_ENOTDIR : -U_EISDIR;
    else
        e = delete_now(w);
    free(w);
    return e;
}

int pal_rmdir(const char* path) { return remove_path(path, 1); }
int pal_unlink(const char* path) { return remove_path(path, 0); }

int pal_rename(const char* from, const char* to)
{
    FILE_RENAME_INFO* info;
    size_t n, size;
    HANDLE h;
    wchar_t* b;
    DWORD length;
    BOOL ok;
    int e = 0;
    WIDE(a, from);
    b = pal_wide_path(to, &e);
    if (!b) {
        free(a);
        return e;
    }
    length = GetFullPathNameW(b, 0, NULL, NULL);
    n = length;
    size = sizeof *info + (n + 1) * sizeof(wchar_t);
    info = (FILE_RENAME_INFO*)calloc(1, size);
    h = open_any(a, DELETE, 0);
    if (!info)
        e = -U_ENOMEM;
    else if (h == INVALID_HANDLE_VALUE)
        e = OS_ERROR();
    else {
        GetFullPathNameW(b, length, info->FileName, NULL);
        info->FileNameLength = (DWORD)(wcslen(info->FileName) * sizeof(wchar_t));
        info->Flags = FILE_RENAME_FLAG_REPLACE_IF_EXISTS | FILE_RENAME_FLAG_POSIX_SEMANTICS;
        ok = SetFileInformationByHandle(h, FileRenameInfoEx, info, (DWORD)size);
        e = ok ? 0 : OS_ERROR();
        CloseHandle(h);
        h = INVALID_HANDLE_VALUE;
        if (!ok && (e == -U_EINVAL || e == -U_EOPNOTSUPP)) /* not NTFS */
            e = MoveFileExW(a, b, MOVEFILE_REPLACE_EXISTING) ? 0 : OS_ERROR();
    }
    if (h != INVALID_HANDLE_VALUE)
        CloseHandle(h);
    free(info);
    free(a);
    free(b);
    return e;
}

int pal_link(const char* from, const char* to)
{
    wchar_t* b;
    int e = 0;
    WIDE(a, from);
    b = pal_wide_path(to, &e);
    if (b)
        e = CreateHardLinkW(b, a, NULL) ? 0 : OS_ERROR();
    free(a);
    free(b);
    return e;
}

int pal_symlink(const char* target, const char* path)
{
    wchar_t *t, *at, *last = NULL, *resolved;
    size_t n;
    DWORD a, flags = SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE;
    int e = 0;
    WIDE(w, path);
    t = *target ? pal_wide(target, &e) : NULL; /* stays relative */
    if (!t) {
        free(w);
        return e ? e : -U_ENOENT;
    }
    for (at = t; *at; at++)
        if (*at == L'/')
            *at = L'\\';
    /* Windows wants to know whether the target is a directory. It is relative to the link. */
    for (at = w; *at; at++)
        if (*at == L'\\')
            last = at + 1;
    n = last && t[0] != L'\\' && !(t[0] && t[1] == L':') ? (size_t)(last - w) : 0;
    resolved = (wchar_t*)malloc((n + wcslen(t) + 1) * sizeof *resolved);
    if (resolved) {
        memcpy(resolved, w, n * sizeof *resolved);
        wcscpy(resolved + n, t);
        a = GetFileAttributesW(resolved);
        if (a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY))
            flags |= SYMBOLIC_LINK_FLAG_DIRECTORY;
        e = CreateSymbolicLinkW(w, t, flags) ? 0 : OS_ERROR();
    } else {
        e = -U_ENOMEM;
    }
    free(resolved);
    free(t);
    free(w);
    return e;
}

int pal_readlink(const char* path, pal_text* out)
{
    HANDLE h;
    int e;
    WIDE(w, path);
    h = open_any(w, FILE_READ_ATTRIBUTES, 0);
    e = h == INVALID_HANDLE_VALUE ? OS_ERROR() : read_link(h, out);
    if (h != INVALID_HANDLE_VALUE)
        CloseHandle(h);
    free(w);
    return e;
}

int pal_chmod(const char* path, uint32_t mode)
{
    DWORD a, b;
    WIDE(w, path);
    a = GetFileAttributesW(w);
    if (a == INVALID_FILE_ATTRIBUTES || (a & FILE_ATTRIBUTE_DIRECTORY))
        return finish(a != INVALID_FILE_ATTRIBUTES, w);
    b = mode & 0200 ? a & ~(DWORD)FILE_ATTRIBUTE_READONLY : a | FILE_ATTRIBUTE_READONLY;
    return finish(a == b || SetFileAttributesW(w, b ? b : FILE_ATTRIBUTE_NORMAL), w);
}

int pal_access(const char* path, uint32_t mode)
{
    DWORD a;
    int e = 0;
    WIDE(w, path);
    a = GetFileAttributesW(w);
    if (a == INVALID_FILE_ATTRIBUTES)
        e = OS_ERROR();
    else if (!(a & FILE_ATTRIBUTE_DIRECTORY) &&
             (((mode & 2) && (a & FILE_ATTRIBUTE_READONLY)) || ((mode & 1) && !is_executable_name(w))))
        e = -U_EACCES;
    free(w);
    return e;
}

int pal_utimens(const char* path, int64_t atime_ns, int64_t mtime_ns)
{
    LARGE_INTEGER t;
    FILETIME a, m;
    HANDLE h;
    WIDE(w, path);
    h = open_any(w, FILE_WRITE_ATTRIBUTES, 1);
    if (h == INVALID_HANDLE_VALUE)
        return finish(FALSE, w);
    t.QuadPart = atime_ns / 100 + EPOCH_1970;
    a.dwLowDateTime = t.LowPart;
    a.dwHighDateTime = (DWORD)t.HighPart;
    t.QuadPart = mtime_ns / 100 + EPOCH_1970;
    m.dwLowDateTime = t.LowPart;
    m.dwHighDateTime = (DWORD)t.HighPart;
    {
        int e = finish(SetFileTime(h, NULL, &a, &m), w);
        CloseHandle(h);
        return e;
    }
}

int pal_realpath(const char* path, pal_text* out)
{
    HANDLE h;
    wchar_t* p = NULL;
    DWORD n;
    int e = 0;
    WIDE(w, path);
    h = open_any(w, 0, 1);
    free(w);
    if (h == INVALID_HANDLE_VALUE)
        return OS_ERROR();
    n = GetFinalPathNameByHandleW(h, NULL, 0, 0);
    if (!n)
        e = OS_ERROR();
    else if (!(p = (wchar_t*)malloc(((size_t)n + 1) * sizeof *p)))
        e = -U_ENOMEM;
    else if (!(n = GetFinalPathNameByHandleW(h, p, n + 1, 0)))
        e = OS_ERROR();
    CloseHandle(h);
    if (e == 0) {
        if (!wcsncmp(p, L"\\\\?\\UNC\\", 8)) {
            p[6] = L'\\';
            e = pal_text_wide(out, p + 6, n - 6);
        } else {
            size_t skip = !wcsncmp(p, L"\\\\?\\", 4) ? 4 : 0;
            e = pal_text_wide(out, p + skip, n - skip);
        }
    }
    free(p);
    return e;
}

int pal_chown(const char* path, uint32_t uid, uint32_t gid)
{
    (void)path;
    (void)uid;
    (void)gid;
    return -U_ENOSYS;
}

int pal_umask(uint32_t mode)
{
    (void)mode;
    return -U_ENOSYS;
}

/* ---- Directories ------------------------------------------------------------------------------------ */

int pal_opendir(const char* path, pal_file** out)
{
    wchar_t* pattern;
    pal_file* f;
    size_t n;
    DWORD a;
    WIDE(w, path);
    a = GetFileAttributesW(w);
    if (a == INVALID_FILE_ATTRIBUTES)
        return finish(FALSE, w);
    if (!(a & FILE_ATTRIBUTE_DIRECTORY)) {
        free(w);
        return -U_ENOTDIR;
    }
    n = wcslen(w);
    pattern = (wchar_t*)malloc((n + 3) * sizeof *pattern);
    f = (pal_file*)calloc(1, sizeof *f);
    if (!pattern || !f) {
        free(pattern);
        free(f);
        free(w);
        return -U_ENOMEM;
    }
    memcpy(pattern, w, n * sizeof *w);
    wcscpy(pattern + n, w[n - 1] == L'\\' || w[n - 1] == L':' ? L"*" : L"\\*");
    free(w);
    f->kind = PAL_DIR;
    f->s = INVALID_SOCKET;
    f->h = FindFirstFileW(pattern, &f->entry);
    f->has_entry = f->h != INVALID_HANDLE_VALUE;
    free(pattern);
    if (!f->has_entry && GetLastError() != ERROR_FILE_NOT_FOUND) {
        int e = OS_ERROR();
        free(f);
        return e;
    }
    *out = f;
    return 0;
}

int pal_readdir(pal_file* dir, pal_text* out)
{
    for (;;) {
        int e;
        if (!dir->has_entry) {
            if (dir->at_end || dir->h == INVALID_HANDLE_VALUE)
                return 0;
            if (!FindNextFileW(dir->h, &dir->entry)) {
                if (GetLastError() != ERROR_NO_MORE_FILES)
                    return OS_ERROR();
                dir->at_end = 1;
                return 0;
            }
        }
        dir->has_entry = 0;
        if (!wcscmp(dir->entry.cFileName, L".") || !wcscmp(dir->entry.cFileName, L".."))
            continue;
        e = pal_text_wide(out, dir->entry.cFileName, wcslen(dir->entry.cFileName));
        return e < 0 ? e : 1;
    }
}
