/* 0x0008 net */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

static pal_file* socket_file(urt_call* c)
{
    pal_file* f = urt_file_of(c, c->a[0]);
    if (f && pal_file_kind(f) != PAL_SOCKET) {
        c->err = -U_ENOTSOCK;
        return NULL;
    }
    return f;
}

static int get_address(urt_call* c, uint64_t ptr, pal_address* a)
{
    const uint8_t* p = (const uint8_t*)urt_in(c, ptr, 32);
    if (!p)
        return 0;
    a->family = (uint16_t)urt_rd32(p);
    a->port = (uint16_t)(urt_rd32(p) >> 16);
    a->flowinfo = urt_rd32(p + 4);
    memcpy(a->address, p + 8, 16);
    a->scope_id = urt_rd32(p + 24);
    if (a->family != U_INET && a->family != U_INET6) {
        c->err = -U_EAFNOSUPPORT;
        return 0;
    }
    return 1;
}

static void put_address(uint8_t* p, const pal_address* a)
{
    if (!p)
        return;
    urt_wr16(p, a->family);
    urt_wr16(p + 2, a->port);
    urt_wr32(p + 4, a->flowinfo);
    memcpy(p + 8, a->address, 16);
    urt_wr32(p + 24, a->scope_id);
    urt_wr32(p + 28, 0);
}

static int64_t sys_socket(urt_call* c)
{
    pal_file* f;
    int r;
    if (c->a[0] != U_INET && c->a[0] != U_INET6)
        return -U_EAFNOSUPPORT;
    if (c->a[1] != U_STREAM && c->a[1] != U_DGRAM)
        return -U_EPROTOTYPE;
    if (c->a[2] > 255)
        return -U_EPROTONOSUPPORT;
    r = pal_socket((int)c->a[0], (int)c->a[1], (int)c->a[2], &f);
    return r < 0 ? r : urt_file_add(c->u, f);
}

static int64_t sys_bind(urt_call* c)
{
    pal_address a;
    pal_file* f = socket_file(c);
    return f && get_address(c, c->a[1], &a) ? pal_bind(f, &a) : c->err;
}

static int64_t sys_listen(urt_call* c)
{
    pal_file* f = socket_file(c);
    int64_t backlog = (int32_t)c->a[1];
    return f ? pal_listen(f, backlog < 0 ? 0 : (int)backlog) : c->err;
}

static int64_t sys_accept(urt_call* c)
{
    pal_address a;
    pal_file *f = socket_file(c), *accepted;
    uint8_t* out = NULL;
    int64_t r;
    if (!f || (c->a[1] && !(out = (uint8_t*)urt_out(c, c->a[1], 32))))
        return c->err;
    urt_block(c);
    r = pal_accept(f, &a, &accepted);
    urt_unblock(c);
    if (r < 0)
        return r;
    put_address(out, &a);
    return urt_file_add(c->u, accepted);
}

static int64_t sys_connect(urt_call* c)
{
    pal_address a;
    pal_file* f = socket_file(c);
    int r;
    if (!f || !get_address(c, c->a[1], &a))
        return c->err;
    urt_block(c);
    r = pal_connect(f, &a);
    urt_unblock(c);
    return r;
}

static size_t limited(uint64_t n)
{
    return n > 0x7FFFF000u ? 0x7FFFF000u : (size_t)n;
}

static int64_t send_data(urt_call* c, int has_address)
{
    pal_address a;
    pal_file* f = socket_file(c);
    const void* p = f ? urt_in(c, c->a[1], c->a[2]) : NULL;
    int64_t r;
    int to = has_address && c->a[4]; /* null: a connected socket */
    if (!p)
        return c->err;
    if (c->a[3])
        return -U_EINVAL;
    if (to && !get_address(c, c->a[4], &a))
        return c->err;
    urt_block(c);
    r = pal_send(f, p, limited(c->a[2]), 0, to ? &a : NULL);
    urt_unblock(c);
    return r;
}

static int64_t sys_send(urt_call* c) { return send_data(c, 0); }
static int64_t sys_sendto(urt_call* c) { return send_data(c, 1); }

static int64_t receive_data(urt_call* c, int has_address)
{
    pal_address a;
    pal_file* f = socket_file(c);
    void* p = f ? urt_out(c, c->a[1], c->a[2]) : NULL;
    uint8_t* out = NULL;
    int64_t r;
    if (!p || (has_address && c->a[4] && !(out = (uint8_t*)urt_out(c, c->a[4], 32))))
        return c->err;
    if (c->a[3] & ~(uint64_t)U_MSG_PEEK)
        return -U_EINVAL;
    urt_block(c);
    r = pal_recv(f, p, limited(c->a[2]), (int)c->a[3], out ? &a : NULL);
    urt_unblock(c);
    if (r >= 0 && out)
        put_address(out, &a);
    return r;
}

static int64_t sys_recv(urt_call* c) { return receive_data(c, 0); }
static int64_t sys_recvfrom(urt_call* c) { return receive_data(c, 1); }

static int64_t sys_shutdown(urt_call* c)
{
    pal_file* f = socket_file(c);
    if (!f)
        return c->err;
    return c->a[1] > 2 ? -U_EINVAL : pal_shutdown(f, (int)c->a[1]);
}

static int64_t name_of(urt_call* c, int peer)
{
    pal_address a;
    pal_file* f = socket_file(c);
    uint8_t* out = f ? (uint8_t*)urt_out(c, c->a[1], 32) : NULL;
    int r;
    if (!out)
        return c->err;
    r = pal_sockname(f, peer, &a);
    if (r == 0)
        put_address(out, &a);
    return r;
}

static int64_t sys_getsockname(urt_call* c) { return name_of(c, 0); }
static int64_t sys_getpeername(urt_call* c) { return name_of(c, 1); }

static int64_t sys_setsockopt(urt_call* c)
{
    pal_file* f = socket_file(c);
    return f ? pal_setsockopt(f, (int)c->a[1], (int)c->a[2], (int32_t)c->a[3]) : c->err;
}

static int64_t sys_getsockopt(urt_call* c)
{
    pal_file* f = socket_file(c);
    uint8_t* out = f ? (uint8_t*)urt_out(c, c->a[3], 4) : NULL;
    int32_t value;
    int r;
    if (!out)
        return c->err;
    r = pal_getsockopt(f, (int)c->a[1], (int)c->a[2], &value);
    if (r == 0)
        urt_wr32(out, (uint32_t)value);
    return r;
}

static int64_t sys_resolve(urt_call* c)
{
    const char* host = urt_string(c, 0);
    uint64_t count = c->a[6], i;
    uint8_t* out;
    pal_address* a;
    int64_t r;
    if (!host)
        return c->err;
    if (c->a[2] > 65535 || c->a[4] > U_DGRAM || count > 65536)
        return -U_EINVAL;
    if (c->a[3] && c->a[3] != U_INET && c->a[3] != U_INET6)
        return -U_EAFNOSUPPORT;
    out = (uint8_t*)urt_out(c, c->a[5], count * 32);
    a = out ? (pal_address*)urt_keep(c, calloc((size_t)count + 1, sizeof *a)) : NULL;
    if (!a)
        return c->err;
    urt_block(c);
    r = pal_resolve(host, (int)c->a[2], (int)c->a[3], (int)c->a[4], a, (size_t)count);
    urt_unblock(c);
    for (i = 0; r > 0 && i < (uint64_t)r && i < count; i++)
        put_address(out + i * 32, &a[i]);
    return r;
}

static int64_t sys_gethostname(urt_call* c)
{
    pal_text t = { NULL, 0 };
    return urt_out_text(c, 0, pal_gethostname(&t), &t);
}

const urt_syscall urt_net_calls[] = {
    { 8, 0x01, 3, "net.socket", sys_socket },
    { 8, 0x02, 2, "net.bind", sys_bind },
    { 8, 0x03, 2, "net.listen", sys_listen },
    { 8, 0x04, 2, "net.accept", sys_accept },
    { 8, 0x05, 2, "net.connect", sys_connect },
    { 8, 0x06, 4, "net.send", sys_send },
    { 8, 0x07, 4, "net.recv", sys_recv },
    { 8, 0x08, 5, "net.sendto", sys_sendto },
    { 8, 0x09, 5, "net.recvfrom", sys_recvfrom },
    { 8, 0x0A, 2, "net.shutdown", sys_shutdown },
    { 8, 0x0B, 2, "net.getsockname", sys_getsockname },
    { 8, 0x0C, 2, "net.getpeername", sys_getpeername },
    { 8, 0x0D, 4, "net.setsockopt", sys_setsockopt },
    { 8, 0x0E, 4, "net.getsockopt", sys_getsockopt },
    { 8, 0x0F, 7, "net.resolve", sys_resolve },
    { 8, 0x10, 2, "net.gethostname", sys_gethostname },
    { 0, 0, 0, NULL, NULL }
};
