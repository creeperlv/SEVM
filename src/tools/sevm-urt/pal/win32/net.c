#include "win32.h"

#include <mstcpip.h>
#ifndef SIO_UDP_CONNRESET
#define SIO_UDP_CONNRESET _WSAIOW(IOC_VENDOR, 12)
#endif

typedef union address {
    struct sockaddr any;
    struct sockaddr_in v4;
    struct sockaddr_in6 v6;
    struct sockaddr_storage all;
} address;

static int to_native(const pal_address* a, address* n)
{
    memset(n, 0, sizeof *n);
    if (a->family == U_INET) {
        n->v4.sin_family = AF_INET;
        n->v4.sin_port = htons(a->port);
        memcpy(&n->v4.sin_addr, a->address, 4);
        return sizeof n->v4;
    }
    n->v6.sin6_family = AF_INET6;
    n->v6.sin6_port = htons(a->port);
    n->v6.sin6_flowinfo = htonl(a->flowinfo);
    memcpy(&n->v6.sin6_addr, a->address, 16);
    n->v6.sin6_scope_id = a->scope_id;
    return sizeof n->v6;
}

static void from_native(const address* n, pal_address* a)
{
    memset(a, 0, sizeof *a);
    if (n->any.sa_family == AF_INET) {
        a->family = U_INET;
        a->port = ntohs(n->v4.sin_port);
        memcpy(a->address, &n->v4.sin_addr, 4);
    } else if (n->any.sa_family == AF_INET6) {
        a->family = U_INET6;
        a->port = ntohs(n->v6.sin6_port);
        a->flowinfo = ntohl(n->v6.sin6_flowinfo);
        memcpy(a->address, &n->v6.sin6_addr, 16);
        a->scope_id = n->v6.sin6_scope_id;
    }
}

static int new_socket(SOCKET s, int type, pal_file** out)
{
    int e = pal_file_new(PAL_SOCKET, NULL, out);
    if (e < 0) {
        closesocket(s);
        return e;
    }
    (*out)->s = s;
    (*out)->socket_type = type;
    return 0;
}

int pal_socket(int family, int type, int protocol, pal_file** out)
{
    DWORD off = 0, n;
    SOCKET s = WSASocketW(family == U_INET ? AF_INET : AF_INET6, type == U_STREAM ? SOCK_STREAM : SOCK_DGRAM, protocol,
                          NULL, 0, WSA_FLAG_OVERLAPPED | WSA_FLAG_NO_HANDLE_INHERIT);
    if (s == INVALID_SOCKET)
        return NET_ERROR();
    if (family == U_INET6) /* the same default everywhere */
        setsockopt(s, IPPROTO_IPV6, IPV6_V6ONLY, (const char*)&off, sizeof off);
    if (type == U_DGRAM) { /* an unreachable receiver must not make the next recvfrom fail */
        BOOL report = FALSE;
        WSAIoctl(s, SIO_UDP_CONNRESET, &report, sizeof report, NULL, 0, &n, NULL, NULL);
    }
    return new_socket(s, type == U_STREAM ? SOCK_STREAM : SOCK_DGRAM, out);
}

int pal_bind(pal_file* f, const pal_address* a)
{
    address n;
    int size = to_native(a, &n);
    return bind(f->s, &n.any, size) != 0 ? NET_ERROR() : 0;
}

int pal_listen(pal_file* f, int backlog) { return listen(f->s, backlog) != 0 ? NET_ERROR() : 0; }

int pal_accept(pal_file* f, pal_address* a, pal_file** out)
{
    address n;
    int size = sizeof n;
    u_long blocking = 0;
    SOCKET s = accept(f->s, &n.any, &size);
    if (s == INVALID_SOCKET)
        return NET_ERROR();
    ioctlsocket(s, (long)FIONBIO, &blocking); /* inherited from the listening socket */
    SetHandleInformation((HANDLE)s, HANDLE_FLAG_INHERIT, 0);
    from_native(&n, a);
    return new_socket(s, SOCK_STREAM, out);
}

int pal_connect(pal_file* f, const pal_address* a)
{
    address n;
    int size = to_native(a, &n);
    if (connect(f->s, &n.any, size) == 0)
        return 0;
    return WSAGetLastError() == WSAEWOULDBLOCK ? -U_EINPROGRESS : NET_ERROR();
}

int64_t pal_send(pal_file* f, const void* p, size_t n, int flags, const pal_address* to)
{
    address a;
    int size = to ? to_native(to, &a) : 0;
    int r = sendto(f->s, (const char*)p, (int)n, 0, to ? &a.any : NULL, size);
    (void)flags;
    if (r >= 0)
        return r;
    return WSAGetLastError() == WSAETIMEDOUT ? -U_EAGAIN : NET_ERROR();
}

int64_t pal_recv(pal_file* f, void* p, size_t n, int flags, pal_address* from)
{
    address a;
    int size = sizeof a, r;
    memset(&a, 0, sizeof a);
    r = recvfrom(f->s, (char*)p, (int)n, flags & U_MSG_PEEK ? MSG_PEEK : 0, from ? &a.any : NULL, from ? &size : NULL);
    if (r < 0) {
        int e = WSAGetLastError();
        if (e == WSAESHUTDOWN)
            return 0;
        if (e == WSAEINVAL) /* no address yet */
            return -U_ENOTCONN;
        if (e != WSAEMSGSIZE) /* that is a datagram cut to n bytes */
            return e == WSAETIMEDOUT ? -U_EAGAIN : NET_ERROR();
        r = (int)n;
    }
    if (from)
        from_native(&a, from);
    return r;
}

int pal_shutdown(pal_file* f, int how)
{
    return shutdown(f->s, how == 0 ? SD_RECEIVE : how == 1 ? SD_SEND : SD_BOTH) != 0 ? NET_ERROR() : 0;
}

int pal_sockname(pal_file* f, int peer, pal_address* a)
{
    address n;
    int size = sizeof n;
    if (peer ? getpeername(f->s, &n.any, &size) : getsockname(f->s, &n.any, &size)) {
        int e = WSAGetLastError();
        if (e != WSAEINVAL || peer)
            return NET_ERROR();
        /* A socket without an address. POSIX gives zeros. */
        memset(&n, 0, sizeof n);
        {
            WSAPROTOCOL_INFOW info;
            size = sizeof info;
            if (getsockopt(f->s, SOL_SOCKET, SO_PROTOCOL_INFOW, (char*)&info, &size) != 0)
                return NET_ERROR();
            n.any.sa_family = (ADDRESS_FAMILY)info.iAddressFamily;
        }
    }
    from_native(&n, a);
    return 0;
}

static int option_name(int level, int option, int* l, int* o)
{
    *l = level == U_SOL_SOCKET ? SOL_SOCKET : level == U_SOL_TCP ? IPPROTO_TCP : IPPROTO_IPV6;
    switch (level << 8 | option) {
    case U_SOL_SOCKET << 8 | U_SO_REUSEADDR: *o = SO_REUSEADDR; return 1;
    case U_SOL_SOCKET << 8 | U_SO_ERROR: *o = SO_ERROR; return 1;
    case U_SOL_SOCKET << 8 | U_SO_BROADCAST: *o = SO_BROADCAST; return 1;
    case U_SOL_SOCKET << 8 | U_SO_SNDBUF: *o = SO_SNDBUF; return 1;
    case U_SOL_SOCKET << 8 | U_SO_RCVBUF: *o = SO_RCVBUF; return 1;
    case U_SOL_SOCKET << 8 | U_SO_KEEPALIVE: *o = SO_KEEPALIVE; return 1;
    case U_SOL_SOCKET << 8 | U_SO_RCVTIMEO: *o = SO_RCVTIMEO; return 1;
    case U_SOL_SOCKET << 8 | U_SO_SNDTIMEO: *o = SO_SNDTIMEO; return 1;
    case U_SOL_TCP << 8 | U_TCP_NODELAY: *o = TCP_NODELAY; return 1;
    case U_SOL_IPV6 << 8 | U_IPV6_V6ONLY: *o = IPV6_V6ONLY; return 1;
    default: return 0;
    }
}

/* For streams the Windows option would let two programs share a port. What the
 * POSIX option allows, reusing a port of closed connections, is always on. */
static int is_stream_reuse(const pal_file* f, int level, int option)
{
    return f->socket_type == SOCK_STREAM && level == U_SOL_SOCKET && option == U_SO_REUSEADDR;
}

int pal_setsockopt(pal_file* f, int level, int option, int32_t value)
{
    int l, o, v = value;
    if (!option_name(level, option, &l, &o) || (level == U_SOL_SOCKET && option == U_SO_ERROR))
        return -U_ENOPROTOOPT;
    if (is_stream_reuse(f, level, option)) {
        f->reuse_address = value != 0;
        return 0;
    }
    if (level == U_SOL_SOCKET && (option == U_SO_RCVTIMEO || option == U_SO_SNDTIMEO) && value < 0)
        return -U_EINVAL;
    return setsockopt(f->s, l, o, (const char*)&v, sizeof v) != 0 ? NET_ERROR() : 0;
}

int pal_getsockopt(pal_file* f, int level, int option, int32_t* value)
{
    int l, o, v = 0, size = sizeof v;
    if (!option_name(level, option, &l, &o))
        return -U_ENOPROTOOPT;
    if (is_stream_reuse(f, level, option)) {
        *value = f->reuse_address;
        return 0;
    }
    if (getsockopt(f->s, l, o, (char*)&v, &size) != 0)
        return NET_ERROR();
    if (level == U_SOL_SOCKET && option == U_SO_ERROR)
        v = v ? -pal_map_error(v) : 0;
    *value = v;
    return 0;
}

int64_t pal_resolve(const char* host, int port, int family, int type, pal_address* out, size_t count)
{
    ADDRINFOW hints, *list = NULL, *i;
    int64_t n = 0;
    int e = 0;
    wchar_t* w = pal_wide(host, &e);
    if (!w)
        return e;
    memset(&hints, 0, sizeof hints);
    hints.ai_family = family == U_INET ? AF_INET : family == U_INET6 ? AF_INET6 : AF_UNSPEC;
    hints.ai_socktype = type == U_DGRAM ? SOCK_DGRAM : SOCK_STREAM;
    e = *w ? GetAddrInfoW(w, NULL, &hints, &list) : WSAHOST_NOT_FOUND; /* "" would be this computer */
    free(w);
    if (e)
        return e == WSA_NOT_ENOUGH_MEMORY ? -U_ENOMEM : pal_map_error(e);
    for (i = list; i; i = i->ai_next) {
        address a;
        if (i->ai_family != AF_INET && i->ai_family != AF_INET6)
            continue;
        if ((size_t)n < count) {
            memset(&a, 0, sizeof a);
            memcpy(&a, i->ai_addr, i->ai_addrlen);
            from_native(&a, &out[n]);
            out[n].port = (uint16_t)port;
        }
        n++;
    }
    FreeAddrInfoW(list);
    return n;
}

int pal_gethostname(pal_text* out)
{
    wchar_t name[256];
    if (GetHostNameW(name, 256) != 0)
        return NET_ERROR();
    return pal_text_wide(out, name, wcslen(name));
}

int pal_is_address(const char* host)
{
    uint8_t a[16];
    return inet_pton(AF_INET, host, a) == 1 || inet_pton(AF_INET6, host, a) == 1;
}
