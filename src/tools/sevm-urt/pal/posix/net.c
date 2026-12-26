#include "posix.h"

#include <arpa/inet.h>
#include <netdb.h>
#include <netinet/in.h>
#include <netinet/tcp.h>
#include <sys/socket.h>
#include <sys/time.h>

typedef union address {
    struct sockaddr any;
    struct sockaddr_in v4;
    struct sockaddr_in6 v6;
    struct sockaddr_storage all;
} address;

static socklen_t to_native(const pal_address* a, address* n)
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

int pal_socket(int family, int type, int protocol, pal_file** out)
{
    int t = type == U_STREAM ? SOCK_STREAM : SOCK_DGRAM, off = 0, fd;
#ifdef SOCK_CLOEXEC
    t |= SOCK_CLOEXEC;
#endif
    fd = socket(family == U_INET ? AF_INET : AF_INET6, t, protocol);
    if (fd < 0)
        return OS_ERROR();
#ifndef SOCK_CLOEXEC
    pal_cloexec(fd);
#endif
    if (family == U_INET6)
        setsockopt(fd, IPPROTO_IPV6, IPV6_V6ONLY, &off, sizeof off);
    return pal_file_new(PAL_SOCKET, fd, out);
}

int pal_bind(pal_file* f, const pal_address* a)
{
    address n;
    socklen_t size = to_native(a, &n);
    return bind(f->fd, &n.any, size) < 0 ? OS_ERROR() : 0;
}

int pal_listen(pal_file* f, int backlog) { return listen(f->fd, backlog) < 0 ? OS_ERROR() : 0; }

int pal_accept(pal_file* f, pal_address* a, pal_file** out)
{
    address n;
    socklen_t size = sizeof n;
    int fd;
#ifdef __linux__
    RETRY(fd, accept4(f->fd, &n.any, &size, SOCK_CLOEXEC));
#else
    RETRY(fd, accept(f->fd, &n.any, &size));
#endif
    if (fd < 0)
        return OS_ERROR();
#ifndef __linux__
    pal_cloexec(fd);
    fcntl(fd, F_SETFL, fcntl(fd, F_GETFL) & ~O_NONBLOCK); /* inherited on BSD */
#endif
    from_native(&n, a);
    return pal_file_new(PAL_SOCKET, fd, out);
}

int pal_connect(pal_file* f, const pal_address* a)
{
    address n;
    socklen_t size = to_native(a, &n);
    int e;
    if (connect(f->fd, &n.any, size) == 0)
        return 0;
    if (errno != EINTR)
        return OS_ERROR();
    { /* the connection attempt goes on, wait for its end */
        pal_pollfd p = { NULL, U_POLLOUT, 0 };
        int32_t error = 0;
        p.file = f;
        e = pal_poll(&p, 1, -1);
        if (e >= 0)
            e = pal_getsockopt(f, U_SOL_SOCKET, U_SO_ERROR, &error);
        return e < 0 ? e : -error;
    }
}

int64_t pal_send(pal_file* f, const void* p, size_t n, int flags, const pal_address* to)
{
    address a;
    socklen_t size = to ? to_native(to, &a) : 0;
    ssize_t r;
    (void)flags;
    RETRY(r, sendto(f->fd, p, n, 0, to ? &a.any : NULL, size)); /* SIGPIPE is ignored */
    return r < 0 ? OS_ERROR() : r;
}

int64_t pal_recv(pal_file* f, void* p, size_t n, int flags, pal_address* from)
{
    address a;
    socklen_t size = sizeof a;
    ssize_t r;
    memset(&a, 0, sizeof a);
    RETRY(r, recvfrom(f->fd, p, n, flags & U_MSG_PEEK ? MSG_PEEK : 0, from ? &a.any : NULL,
                      from ? &size : NULL));
    if (r < 0)
        return OS_ERROR();
    if (from)
        from_native(&a, from);
    return r;
}

int pal_shutdown(pal_file* f, int how)
{
    return shutdown(f->fd, how == 0 ? SHUT_RD : how == 1 ? SHUT_WR : SHUT_RDWR) < 0 ? OS_ERROR() : 0;
}

int pal_sockname(pal_file* f, int peer, pal_address* a)
{
    address n;
    socklen_t size = sizeof n;
    if ((peer ? getpeername(f->fd, &n.any, &size) : getsockname(f->fd, &n.any, &size)) < 0)
        return OS_ERROR();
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

int pal_setsockopt(pal_file* f, int level, int option, int32_t value)
{
    int l, o, v = value, r;
    if (!option_name(level, option, &l, &o) || (o == SO_ERROR && l == SOL_SOCKET))
        return -U_ENOPROTOOPT;
    if (l == SOL_SOCKET && (option == U_SO_RCVTIMEO || option == U_SO_SNDTIMEO)) {
        struct timeval t;
        if (value < 0)
            return -U_EINVAL;
        t.tv_sec = value / 1000;
        t.tv_usec = value % 1000 * 1000;
        r = setsockopt(f->fd, l, o, &t, sizeof t);
    } else {
        r = setsockopt(f->fd, l, o, &v, sizeof v);
    }
    return r < 0 ? OS_ERROR() : 0;
}

int pal_getsockopt(pal_file* f, int level, int option, int32_t* value)
{
    int l, o, v = 0;
    struct timeval t;
    int is_time = level == U_SOL_SOCKET && (option == U_SO_RCVTIMEO || option == U_SO_SNDTIMEO);
    socklen_t size = is_time ? sizeof t : sizeof v;
    if (!option_name(level, option, &l, &o))
        return -U_ENOPROTOOPT;
    if (getsockopt(f->fd, l, o, is_time ? (void*)&t : (void*)&v, &size) < 0)
        return OS_ERROR();
    if (is_time)
        v = (int)(t.tv_sec * 1000 + t.tv_usec / 1000);
    else if (level == U_SOL_SOCKET && option == U_SO_ERROR)
        v = v ? -pal_map_error(v) : 0;
    *value = v;
    return 0;
}

int64_t pal_resolve(const char* host, int port, int family, int type, pal_address* out, size_t count)
{
    struct addrinfo hints, *list, *i;
    int64_t n = 0;
    int e;
    memset(&hints, 0, sizeof hints);
    hints.ai_family = family == U_INET ? AF_INET : family == U_INET6 ? AF_INET6 : AF_UNSPEC;
    hints.ai_socktype = type == U_DGRAM ? SOCK_DGRAM : SOCK_STREAM;
    e = getaddrinfo(host, NULL, &hints, &list);
    switch (e) {
    case 0: break;
    case EAI_AGAIN: return -U_EAGAIN;
    case EAI_MEMORY: return -U_ENOMEM;
    case EAI_FAMILY: return -U_EAFNOSUPPORT;
    case EAI_SYSTEM: return OS_ERROR();
    case EAI_FAIL: return -U_EIO;
    default: return -U_ENOENT; /* unknown name, or no address of this family */
    }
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
    freeaddrinfo(list);
    return n;
}

int pal_gethostname(pal_text* out)
{
    char name[256];
    if (gethostname(name, sizeof name) < 0)
        return OS_ERROR();
    name[sizeof name - 1] = 0;
    return pal_text_set(out, name, strlen(name));
}

int pal_is_address(const char* host)
{
    uint8_t a[16];
    return inet_pton(AF_INET, host, a) == 1 || inet_pton(AF_INET6, host, a) == 1;
}
