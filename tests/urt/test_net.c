/* Namespace net and poll, over the loopback interface only. */
#include "urt_test.h"

#define IS_WINDOWS (pal_os() == 1)
static uint64_t buf;
#define B buf, 65536

static uint64_t address(int family, int port)
{
    uint8_t a[32] = { 0 };
    urt_wr16(a, (uint16_t)family);
    urt_wr16(a + 2, (uint16_t)port);
    if (family == U_INET)
        a[8] = 127, a[11] = 1;
    else
        a[23] = 1;
    return bytes(a, 32);
}
static int port_of(int64_t fd, const char* call)
{
    uint64_t a = mem(32);
    CHECK_EQ(SYS(call, fd, a), 0);
    return (uint16_t)SEVM_GetMemValue_uint16(C, a + 2);
}
static int poll1(int64_t fd, int events, int timeout, int* revents)
{
    uint64_t p = mem(8);
    int64_t r;
    SEVM_SetMemValue_int32(C, p, (int32_t)fd);
    SEVM_SetMemValue_int16(C, p + 4, (int16_t)events);
    r = SYS("io.poll", p, 1, timeout);
    *revents = SEVM_GetMemValue_int16(C, p + 6);
    return (int)r;
}

static void test_tcp(int family)
{
    uint64_t from = mem(32);
    int64_t server = SYS("net.socket", family, U_STREAM, 0), a, b, n, total = 0;
    int port, ev;
    if (server == -U_EAFNOSUPPORT) {
        printf("SKIPPED family %d: the system has no support\n", family);
        return;
    }
    CHECK(server > 0);
    CHECK_EQ(SYS("net.setsockopt", server, U_SOL_SOCKET, U_SO_REUSEADDR, 1), 0);
    CHECK_EQ(SYS("net.getsockopt", server, U_SOL_SOCKET, U_SO_REUSEADDR, buf), 0);
    CHECK(I32(buf) != 0);
    n = SYS("net.bind", server, address(family, 0));
    if (n == -U_EADDRNOTAVAIL) {
        printf("SKIPPED family %d: no loopback address\n", family);
        return;
    }
    CHECK_EQ(n, 0);
    CHECK_EQ(SYS("net.listen", server, 5), 0);
    port = port_of(server, "net.getsockname");
    CHECK(port > 0);
    CHECK_EQ(poll1(server, U_POLLIN, 0, &ev), 0);
    a = SYS("net.socket", family, U_STREAM, 0);
    CHECK_EQ(SYS("net.connect", a, address(family, port)), 0);
    CHECK_EQ(poll1(server, U_POLLIN, 5000, &ev), 1);
    CHECK_EQ(ev, U_POLLIN);
    b = SYS("net.accept", server, from);
    CHECK(b > 0);
    CHECK_EQ(SEVM_GetMemValue_uint16(C, from), family);
    CHECK_EQ(SEVM_GetMemValue_uint16(C, from + 2), port_of(a, "net.getsockname"));
    CHECK_EQ(port_of(a, "net.getpeername"), port);
    CHECK_EQ(SYS("net.setsockopt", a, U_SOL_TCP, U_TCP_NODELAY, 1), 0);
    CHECK_EQ(SYS("net.getsockopt", a, U_SOL_TCP, U_TCP_NODELAY, buf), 0);
    CHECK(I32(buf) != 0);

    CHECK_EQ(SYS("net.send", a, S("hello"), 0), 5);
    CHECK_EQ(poll1(b, U_POLLIN | U_POLLOUT, 5000, &ev), 1);
    CHECK_EQ(SYS("net.recv", b, B, U_MSG_PEEK), 5);
    CHECK_EQ(SYS("net.recv", b, B, 0), 5);
    CHECK_STR(host(buf, 5), "hello");
    CHECK_EQ(SYS("io.write", b, S("by fd")), 5); /* sockets work with read and write */
    CHECK_EQ(SYS("io.read", a, B), 5);

    CHECK_EQ(SYS("net.setsockopt", b, U_SOL_SOCKET, U_SO_RCVTIMEO, 60), 0);
    CHECK_EQ(SYS("net.recv", b, B, 0), -U_EAGAIN);
    CHECK_EQ(SYS("net.getsockopt", b, U_SOL_SOCKET, U_SO_RCVTIMEO, buf), 0);
    CHECK(I32(buf) >= 60 && I32(buf) < 100);
    CHECK_EQ(SYS("io.set_nonblock", b, 1), 0);
    CHECK_EQ(SYS("net.recv", b, B, 0), -U_EAGAIN);
    do /* the system may still move data to the receiver, which makes room again */
        while ((n = SYS("net.send", b, B, 0)) > 0 && total < 1000000000)
            total += n;
    while (n == -U_EAGAIN && poll1(b, U_POLLOUT, 100, &ev) == 1);
    CHECK_EQ(n, -U_EAGAIN); /* full */
    CHECK_EQ(poll1(b, U_POLLOUT, 0, &ev), 0);
    while (total > 0 && (n = SYS("net.recv", a, B, 0)) > 0)
        total -= n;
    CHECK_EQ(total, 0);
    CHECK_EQ(SYS("net.shutdown", a, 1), 0);
    CHECK_EQ(poll1(b, U_POLLIN, 5000, &ev), 1);
    CHECK(ev & U_POLLIN);
    CHECK_EQ(SYS("net.recv", b, B, 0), 0);
    CHECK_EQ(SYS("net.send", a, S("x"), 0), -U_EPIPE);
    CHECK_EQ(SYS("net.shutdown", a, 3), -U_EINVAL);
    CHECK_EQ(SYS("io.close", a), 0);
    CHECK_EQ(SYS("io.close", b), 0);
    CHECK_EQ(SYS("io.close", server), 0);

    a = SYS("net.socket", family, U_STREAM, 0); /* nobody listens now */
    CHECK_EQ(SYS("net.connect", a, address(family, port)), -U_ECONNREFUSED);
    SYS("io.close", a);
}

static void test_tcp4(void) { test_tcp(U_INET); }
static void test_tcp6(void) { test_tcp(U_INET6); }

static void test_nonblocking_connect(void)
{
    int64_t server = SYS("net.socket", U_INET, U_STREAM, 0), a = SYS("net.socket", U_INET, U_STREAM, 0), r;
    int port, ev;
    SYS("net.bind", server, address(U_INET, 0));
    SYS("net.listen", server, 1);
    port = port_of(server, "net.getsockname");
    SYS("io.set_nonblock", a, 1);
    SYS("io.set_nonblock", server, 1);
    r = SYS("net.connect", a, address(U_INET, port));
    CHECK(r == 0 || r == -U_EINPROGRESS);
    CHECK_EQ(poll1(a, U_POLLOUT, 5000, &ev), 1);
    CHECK_EQ(ev, U_POLLOUT);
    CHECK_EQ(SYS("net.getsockopt", a, U_SOL_SOCKET, U_SO_ERROR, buf), 0);
    CHECK_EQ(I32(buf), 0);
    CHECK_EQ(poll1(server, U_POLLIN, 5000, &ev), 1);
    r = SYS("net.accept", server, 0);
    CHECK(r > 0);
    CHECK_EQ(SYS("net.accept", server, 0), -U_EAGAIN);
    SYS("net.setsockopt", r, U_SOL_SOCKET, U_SO_RCVTIMEO, 50); /* the new one blocks */
    CHECK_EQ(SYS("net.recv", r, B, 0), -U_EAGAIN);
    SYS("io.close", r);
    SYS("io.close", a);
    SYS("io.close", server);
}

static void test_udp(void)
{
    int64_t a = SYS("net.socket", U_INET, U_DGRAM, 0), b = SYS("net.socket", U_INET, U_DGRAM, 0);
    uint64_t from = mem(32);
    int port;
    CHECK_EQ(SYS("net.bind", a, address(U_INET, 0)), 0);
    port = port_of(a, "net.getsockname");
    CHECK_EQ(SYS("net.sendto", b, S("datagram"), 0, address(U_INET, port)), 8);
    CHECK_EQ(SYS("net.recvfrom", a, buf, 4, 0, from), 4); /* the rest is lost */
    CHECK_STR(host(buf, 4), "data");
    CHECK_EQ(SYS("net.sendto", a, S("reply"), 0, from), 5);
    CHECK_EQ(SYS("net.recvfrom", b, B, 0, 0), 5);
    CHECK_EQ(SYS("net.connect", b, address(U_INET, port)), 0);
    CHECK_EQ(SYS("net.send", b, S(""), 0), 0); /* empty datagrams exist */
    CHECK_EQ(SYS("net.recvfrom", a, B, 0, from), 0);
    CHECK_EQ(SYS("net.sendto", a, S("x"), 0, 0), IS_WINDOWS ? -U_ENOTCONN : -U_EDESTADDRREQ);
    SYS("io.close", a);
    SYS("io.close", b);
}

static void test_errors(void)
{
    int64_t a = SYS("net.socket", U_INET, U_STREAM, 0);
    uint8_t bad[32] = { 77 };
    CHECK_EQ(SYS("net.socket", 1, U_STREAM, 0), -U_EAFNOSUPPORT);
    CHECK_EQ(SYS("net.socket", U_INET, 9, 0), -U_EPROTOTYPE);
    CHECK_EQ(SYS("net.bind", a, bytes(bad, 32)), -U_EAFNOSUPPORT);
#ifdef __linux__
    CHECK_EQ(SYS("net.send", a, S("x"), 0), -U_EPIPE);
#else
    CHECK_EQ(SYS("net.send", a, S("x"), 0), -U_ENOTCONN);
#endif
    CHECK_EQ(SYS("net.recv", a, B, 0), -U_ENOTCONN);
    CHECK_EQ(SYS("net.recv", a, B, 4), -U_EINVAL);
    CHECK_EQ(SYS("net.setsockopt", a, 1, 99, 0), -U_ENOPROTOOPT);
    CHECK_EQ(SYS("net.getpeername", a, buf), -U_ENOTCONN);
    CHECK_EQ(SYS("io.close", a), 0);
    CHECK_EQ(SYS("net.recv", a, B, 0), -U_EBADF);
    CHECK_EQ(SYS("io.pipe", buf), 0);
    CHECK_EQ(SYS("net.listen", I32(buf), 1), -U_ENOTSOCK);
    SYS("io.close", I32(buf));
    SYS("io.close", I32(buf + 4));
}

static void test_resolve(void)
{
    static const uint8_t v4[4] = { 127, 0, 0, 1 };
    int64_t n = SYS("net.resolve", S("localhost"), 80, 0, U_STREAM, buf, 16);
    CHECK(n >= 1);
    CHECK_EQ(SEVM_GetMemValue_uint16(C, buf + 2), 80);
    CHECK_EQ(SYS("net.resolve", S("localhost"), 80, 0, U_STREAM, 0, 0), n);
    CHECK_EQ(SYS("net.resolve", S("127.0.0.1"), 8080, U_INET, 0, buf, 1), 1);
    CHECK(!memcmp(host(buf + 8, 4), v4, 4));
    CHECK_EQ(SYS("net.resolve", S("::1"), 1, U_INET6, 0, buf, 1), 1);
    CHECK_EQ(SEVM_GetMemValue_uint16(C, buf), U_INET6);
    CHECK_EQ(SYS("net.resolve", S(""), 1, 0, 0, buf, 1), -U_ENOENT);
    CHECK_EQ(SYS("net.resolve", S("x"), 70000, 0, 0, buf, 1), -U_EINVAL);
    CHECK(SYS("net.gethostname", B) > 0);
}

/* Sockets, pipes, files and invalid descriptors in one call. */
static void test_poll(void)
{
    uint64_t p = mem(48), fds = mem(8);
    int64_t s = SYS("net.socket", U_INET, U_DGRAM, 0), file = SYS("fs.open", S("f"), U_RDWR | U_CREAT, 0644), i;
    uint64_t t = mem(16);
    SYS("net.bind", s, address(U_INET, 0));
    SYS("io.pipe", fds);
    for (i = 0; i < 6; i++)
        SEVM_SetMemValue_int32(C, p + i * 8 + 4, U_POLLIN);
    SEVM_SetMemValue_int32(C, p, (int32_t)s);
    SEVM_SetMemValue_int32(C, p + 8, I32(fds));
    SEVM_SetMemValue_int32(C, p + 16, -1);
    SEVM_SetMemValue_int32(C, p + 24, (int32_t)file);
    SEVM_SetMemValue_int32(C, p + 32, 999);
    SYS("time.clock_gettime", 1, t);
    CHECK_EQ(SYS("io.poll", p, 3, 50), 0);
    SYS("time.clock_gettime", 1, t + 8);
    CHECK(I64(t + 8) - I64(t) >= 49000000);
    CHECK_EQ(SYS("io.poll", p, 5, -1), 2);
    CHECK_EQ(I32(p + 4) >> 16, 0);
    CHECK_EQ(I32(p + 28) >> 16, U_POLLIN);
    CHECK_EQ(I32(p + 36) >> 16, U_POLLNVAL);
    SYS("net.sendto", s, S("x"), 0, address(U_INET, port_of(s, "net.getsockname")));
    SYS("io.write", I32(fds + 4), S("x"));
    CHECK_EQ(SYS("io.poll", p, 1, 5000), 1);
    CHECK_EQ(SYS("io.poll", p, 3, -1), 2);
    CHECK_EQ(I32(p + 12) >> 16, U_POLLIN);
    SYS("io.read", I32(fds), B);
    SYS("io.close", I32(fds + 4));
    CHECK_EQ(SYS("io.poll", p + 8, 1, -1), 1);
    CHECK(I32(p + 12) >> 16 & U_POLLHUP);
    CHECK_EQ(SYS("io.poll", 0, 0, 20), 0);
    CHECK_EQ(SYS("io.poll", 0, 100000, 20), -U_EINVAL);
    SYS("io.close", I32(fds));
    SYS("io.close", s);
    SYS("io.close", file);
}

int main(void)
{
    if (pal_init() < 0)
        return 2;
    start_urt();
    buf = mem(65536);
    RUN(test_tcp4);
    RUN(test_tcp6);
    RUN(test_nonblocking_connect);
    RUN(test_udp);
    RUN(test_errors);
    RUN(test_resolve);
    RUN(test_poll);
    stop_urt();
    return TEST_RESULT();
}
