#include "posix.h"

#include <dirent.h>
#include <poll.h>
#include <sys/socket.h>
#include <sys/stat.h>

pal_kind pal_file_kind(const pal_file* f)
{
    return f->kind;
}

int pal_file_new(pal_kind kind, int fd, pal_file** out)
{
    pal_file* f = (pal_file*)calloc(1, sizeof *f);
    if (!f) {
        close(fd);
        return -U_ENOMEM;
    }
    f->kind = kind;
    f->fd = fd;
    *out = f;
    return 0;
}

int pal_cloexec(int fd)
{
    return fcntl(fd, F_SETFD, FD_CLOEXEC);
}

static pal_kind kind_of(int fd)
{
    struct stat s;
    if (fstat(fd, &s) < 0)
        return PAL_FILE;
    return S_ISFIFO(s.st_mode) ? PAL_PIPE : S_ISCHR(s.st_mode) ? PAL_CHAR : S_ISSOCK(s.st_mode) ? PAL_SOCKET : PAL_FILE;
}

/* The standard streams are duplicated, so closing them in the guest leaves the
 * descriptors 0 to 2 of the process alone. */
int pal_std(int index, pal_file** out)
{
    int fd = fcntl(index, F_DUPFD_CLOEXEC, 3);
    return fd < 0 ? OS_ERROR() : pal_file_new(kind_of(fd), fd, out);
}

int pal_null(pal_file** out)
{
    int fd = open("/dev/null", O_RDWR | O_CLOEXEC);
    return fd < 0 ? OS_ERROR() : pal_file_new(PAL_CHAR, fd, out);
}

void pal_close(pal_file* f)
{
    if (f->kind == PAL_SIGNAL)
        pal_signal_close(f);
    if (f->dir)
        closedir((DIR*)f->dir);
    else
        close(f->fd);
    free(f);
}

int64_t pal_read(pal_file* f, void* p, size_t n)
{
    ssize_t r, i;
    uint8_t* out = (uint8_t*)p;
    uint8_t numbers[64];
    if (f->kind != PAL_SIGNAL) {
        RETRY(r, read(f->fd, p, n));
        return r < 0 ? OS_ERROR() : r;
    }
    if (n < 4)
        return -U_EINVAL;
    RETRY(r, read(f->fd, numbers, n / 4 < sizeof numbers ? n / 4 : sizeof numbers));
    if (r < 0)
        return OS_ERROR();
    memset(out, 0, (size_t)r * 4);
    for (i = 0; i < r; i++)
        out[i * 4] = numbers[i];
    return r * 4;
}

int64_t pal_write(pal_file* f, const void* p, size_t n)
{
    ssize_t r;
    if (f->kind == PAL_SIGNAL)
        return -U_EBADF;
    RETRY(r, write(f->fd, p, n));
    return r < 0 ? OS_ERROR() : r;
}

int64_t pal_pread(pal_file* f, void* p, size_t n, int64_t offset)
{
    ssize_t r;
    RETRY(r, pread(f->fd, p, n, (off_t)offset));
    return r < 0 ? OS_ERROR() : r;
}

int64_t pal_pwrite(pal_file* f, const void* p, size_t n, int64_t offset)
{
    ssize_t r;
    RETRY(r, pwrite(f->fd, p, n, (off_t)offset));
    return r < 0 ? OS_ERROR() : r;
}

int64_t pal_seek(pal_file* f, int64_t offset, int whence)
{
    off_t r = lseek(f->fd, (off_t)offset, whence == 0 ? SEEK_SET : whence == 1 ? SEEK_CUR : SEEK_END);
    return r < 0 ? OS_ERROR() : r;
}

int pal_sync(pal_file* f)
{
    int r;
    RETRY(r, fsync(f->fd));
    return r < 0 ? OS_ERROR() : 0;
}

int pal_truncate(pal_file* f, int64_t n)
{
    int r;
    RETRY(r, ftruncate(f->fd, (off_t)n));
    return r < 0 ? OS_ERROR() : 0;
}

int pal_isatty(pal_file* f)
{
    return isatty(f->fd) == 1;
}

int pal_pipe(pal_file** read_end, pal_file** write_end)
{
    int fds[2], e;
#ifdef __APPLE__
    if (pipe(fds) < 0)
        return OS_ERROR();
    pal_cloexec(fds[0]);
    pal_cloexec(fds[1]);
#else
    if (pipe2(fds, O_CLOEXEC) < 0)
        return OS_ERROR();
#endif
    e = pal_file_new(PAL_PIPE, fds[0], read_end);
    if (e < 0) {
        close(fds[1]);
        return e;
    }
    e = pal_file_new(PAL_PIPE, fds[1], write_end);
    if (e < 0)
        pal_close(*read_end);
    return e;
}

int pal_set_nonblock(pal_file* f, int on)
{
    int flags = fcntl(f->fd, F_GETFL);
    if (flags < 0 || fcntl(f->fd, F_SETFL, on ? flags | O_NONBLOCK : flags & ~O_NONBLOCK) < 0)
        return OS_ERROR();
    return 0;
}

int pal_poll(pal_pollfd* fds, size_t count, int64_t timeout_ms)
{
    struct pollfd* p = (struct pollfd*)calloc(count + 1, sizeof *p);
    int64_t now = 0, end;
    size_t i;
    int r, ready = 0;
    if (!p)
        return -U_ENOMEM;
    for (i = 0; i < count; i++) {
        p[i].fd = fds[i].file ? fds[i].file->fd : -1;
        p[i].events = (short)((fds[i].events & U_POLLIN ? POLLIN : 0) |
                              (fds[i].events & U_POLLOUT ? POLLOUT : 0));
    }
    pal_clock(1, &now);
    end = timeout_ms < 0 || timeout_ms > INT64_C(1000000000000) ? -1 : now + timeout_ms * 1000000;
    for (;;) {
        int64_t left = -1;
        if (end >= 0) {
            pal_clock(1, &now);
            left = end <= now ? 0 : (end - now + 999999) / 1000000;
        }
        r = poll(p, (nfds_t)count, left > 1000000 ? 1000000 : (int)left);
        if (r > 0 || (r == 0 && left == 0) || (r < 0 && errno != EINTR))
            break;
    }
    if (r < 0) {
        r = OS_ERROR();
        free(p);
        return r;
    }
    for (i = 0; i < count; i++) {
        int e = p[i].revents;
        if (!fds[i].file)
            continue;
        fds[i].revents = (int16_t)((e & POLLIN ? U_POLLIN : 0) | (e & POLLOUT ? U_POLLOUT : 0) |
                                   (e & POLLERR ? U_POLLERR : 0) | (e & POLLHUP ? U_POLLHUP : 0) |
                                   (e & POLLNVAL ? U_POLLNVAL : 0));
        ready += fds[i].revents != 0;
    }
    free(p);
    return ready;
}
