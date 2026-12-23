/* 0x0002 io */
#include "urt.h"

#include <stdlib.h>

/* A descriptor that is not a directory. */
static urt_file* data_file(urt_call* c)
{
    urt_file* f = urt_file_get(c, c->a[0]);
    if (f && urt_file_is_dir(f)) {
        c->err = -U_EISDIR;
        return NULL;
    }
    return f;
}

static int64_t transfer(urt_call* c, int write, int positioned)
{
    urt_file* f = data_file(c);
    void* p;
    size_t n = c->a[2] > 0x7FFFF000u ? 0x7FFFF000u : (size_t)c->a[2];
    int64_t offset = positioned ? (int64_t)c->a[3] : 0;
    if (!f)
        return c->err;
    p = write ? (void*)(uintptr_t)urt_in(c, c->a[1], c->a[2]) : urt_out(c, c->a[1], c->a[2]);
    if (!p)
        return c->err;
    if (offset < 0)
        return -U_EINVAL;
    return urt_transfer(c, f, write, positioned, p, n, offset);
}

static int64_t sys_read(urt_call* c) { return transfer(c, 0, 0); }
static int64_t sys_write(urt_call* c) { return transfer(c, 1, 0); }
static int64_t sys_pread(urt_call* c) { return transfer(c, 0, 1); }
static int64_t sys_pwrite(urt_call* c) { return transfer(c, 1, 1); }

static int64_t sys_lseek(urt_call* c)
{
    urt_file* f = data_file(c);
    if (!f)
        return c->err;
    if (c->a[2] > 2)
        return -U_EINVAL;
    return urt_seek(c, f, (int64_t)c->a[1], (int)c->a[2]);
}

static int64_t sys_close(urt_call* c) { return urt_host_result(c, urt_file_close(c->u, c->a[0])); }
static int64_t sys_dup(urt_call* c) { return urt_file_dup(c->u, c->a[0]); }
static int64_t sys_dup2(urt_call* c) { return urt_file_dup2(c->u, c->a[0], c->a[1]); }

static int64_t sys_fsync(urt_call* c)
{
    urt_file* f = data_file(c);
    return f ? urt_sync(c, f) : c->err;
}

static int64_t sys_ftruncate(urt_call* c)
{
    urt_file* f = data_file(c);
    if (!f)
        return c->err;
    return (int64_t)c->a[1] < 0 ? -U_EINVAL : urt_truncate(c, f, (int64_t)c->a[1]);
}

static int64_t sys_isatty(urt_call* c)
{
    urt_file* f = urt_file_get(c, c->a[0]);
    return f ? urt_isatty(c, f) : c->err;
}

static int64_t sys_pipe(urt_call* c)
{
    uint8_t* out = (uint8_t*)urt_out(c, c->a[0], 8);
    pal_file *r, *w;
    int64_t rfd, wfd;
    int e;
    if (!out)
        return c->err;
    if (c->u->embedded && !(c->u->features & SEVMBCL_PROCESS))
        return -U_ENOSYS;
    e = pal_pipe(&r, &w);
    if (e < 0)
        return e;
    rfd = urt_file_add(c->u, r);
    if (rfd < 0) {
        pal_close(w);
        return rfd;
    }
    wfd = urt_file_add(c->u, w);
    if (wfd < 0) {
        urt_file_close(c->u, (uint64_t)rfd);
        return wfd;
    }
    urt_wr32(out, (uint32_t)rfd);
    urt_wr32(out + 4, (uint32_t)wfd);
    return 0;
}

static int64_t sys_poll(urt_call* c)
{
    uint64_t count = c->a[1], i;
    int invalid = 0, ready = 0, r;
    uint8_t* guest;
    pal_pollfd* fds;
    urt_file** files;
    if (count > 65536)
        return -U_EINVAL;
    guest = (uint8_t*)urt_out(c, c->a[0], count * 8);
    if (!guest)
        return c->err;
    fds = (pal_pollfd*)urt_keep(c, calloc((size_t)count + 1, sizeof *fds));
    files = fds ? (urt_file**)urt_keep(c, calloc((size_t)count + 1, sizeof *files)) : NULL;
    if (!files)
        return c->err;
    for (i = 0; i < count; i++) {
        int32_t fd = (int32_t)urt_rd32(guest + i * 8);
        fds[i].events = (int16_t)(urt_rd32(guest + i * 8 + 4) & (U_POLLIN | U_POLLOUT));
        if (fd < 0)
            continue;
        files[i] = urt_file_ref(c->u, (uint64_t)fd);
        if (files[i] && files[i]->custom.ops) { /* always ready, like files */
            fds[i].revents = fds[i].events;
            ready += fds[i].events != 0;
        } else if (files[i] && !urt_file_is_dir(files[i]))
            fds[i].file = files[i]->pal;
        else {
            fds[i].revents = U_POLLNVAL;
            invalid++;
        }
    }
    urt_block(c);
    r = pal_poll(fds, (size_t)count, invalid || ready ? 0 : (int64_t)c->a[2]);
    urt_unblock(c);
    for (i = 0; i < count; i++) {
        if (r >= 0)
            urt_wr16(guest + i * 8 + 6, (uint16_t)fds[i].revents);
        if (files[i])
            urt_file_unref(c->u, files[i]);
    }
    return r < 0 ? r : r + invalid + ready;
}

static int64_t sys_set_nonblock(urt_call* c)
{
    urt_file* f = data_file(c);
    return !f ? c->err : f->pal ? pal_set_nonblock(f->pal, c->a[1] != 0) : 0;
}

const urt_syscall urt_io_calls[] = {
    { 2, 0x01, 3, "io.read", sys_read },
    { 2, 0x02, 3, "io.write", sys_write },
    { 2, 0x03, 4, "io.pread", sys_pread },
    { 2, 0x04, 4, "io.pwrite", sys_pwrite },
    { 2, 0x05, 3, "io.lseek", sys_lseek },
    { 2, 0x06, 1, "io.close", sys_close },
    { 2, 0x07, 1, "io.dup", sys_dup },
    { 2, 0x08, 2, "io.dup2", sys_dup2 },
    { 2, 0x09, 1, "io.fsync", sys_fsync },
    { 2, 0x0A, 2, "io.ftruncate", sys_ftruncate },
    { 2, 0x0B, 1, "io.isatty", sys_isatty },
    { 2, 0x0C, 1, "io.pipe", sys_pipe },
    { 2, 0x0D, 3, "io.poll", sys_poll },
    { 2, 0x0E, 2, "io.set_nonblock", sys_set_nonblock },
    { 0, 0, 0, NULL, NULL }
};
