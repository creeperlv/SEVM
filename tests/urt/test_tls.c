/* The rules of the tls syscalls that need no server. tests/cil/differential/source/Secure.cs talks to real ones. */
#include "urt_test.h"

static uint64_t buf;
#define B buf, 65536

static void test_arguments(void)
{
    int64_t t, i;
    CHECK_EQ(SYS("tls.open", S(""), 0), -U_EINVAL);
    CHECK_EQ(SYS("tls.open", S(".example.test"), 0), -U_EINVAL);
    CHECK_EQ(SYS("tls.open", S("example.test"), 4), -U_EINVAL);
    CHECK_EQ(SYS("tls.close", 12345), -U_EINVAL);
    CHECK_EQ(SYS("tls.handshake", 12345), -U_EINVAL);
    CHECK_EQ(SYS("tls.verify", 12345), -U_EINVAL);
    t = SYS("tls.open", S("example.test"), 0);
    CHECK(t > 0);
    CHECK_EQ(SYS("tls.trust", t, S("no certificate")), -U_EINVAL);
    /* before the end of the handshake */
    CHECK_EQ(SYS("tls.read", t, B), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.write", t, S("x")), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.finish", t), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.verify", t), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.version", t), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.certificate", t, B), -U_ENOTCONN);
    CHECK_EQ(SYS("tls.error", t, B), 0);
    CHECK_EQ(SYS("tls.close", t), 0);
    CHECK_EQ(SYS("tls.close", t), -U_EINVAL);
    CHECK_EQ(SYS("tls.get", t, B), -U_EINVAL);
    for (i = 0; i < 100; i++) { /* No use of the handle is left behind. */
        t = SYS("tls.open", S("::1"), 1 + i % 3);
        CHECK(t > 0);
        CHECK_EQ(SYS("tls.close", t), 0);
    }
}

/* Sends the first message and returns its first byte. */
static int64_t hello(int64_t t)
{
    int64_t n, all = 0;
    CHECK_EQ(SYS("tls.get", t, B), 0);
    CHECK_EQ(SYS("tls.handshake", t), -U_EAGAIN);
    CHECK_EQ(SYS("tls.handshake", t), -U_EAGAIN);
    n = SYS("tls.get", t, buf, 1); /* in pieces */
    CHECK_EQ(n, 1);
    n = (uint8_t)host(buf, 1)[0];
    while (SYS("tls.get", t, buf, 100) > 0)
        all++;
    CHECK(all > 0);
    return n;
}

static void test_failures(void)
{
    int64_t t = SYS("tls.open", S("example.test"), 0), n;
    CHECK_EQ(hello(t), 22); /* a message of the handshake */
    CHECK_EQ(SYS("tls.put", t, S("HTTP/1.1 400 Bad Request\r\n\r\n")), 28);
    CHECK_EQ(SYS("tls.handshake", t), -U_EPROTO);
    CHECK_EQ(SYS("tls.handshake", t), -U_EPROTO); /* it stays so */
    n = SYS("tls.error", t, B);
    CHECK(n > 0);
    printf("  %s\n", host(buf, n));
    CHECK_EQ(SYS("tls.close", t), 0);

    t = SYS("tls.open", S("example.test"), 2);
    hello(t);
    CHECK_EQ(SYS("tls.put", t, buf, 0), 0); /* the connection ends */
    CHECK_EQ(SYS("tls.put", t, S("x")), -U_EPIPE);
    CHECK_EQ(SYS("tls.handshake", t), -U_ECONNRESET);
    n = SYS("tls.error", t, B);
    CHECK_STR(host(buf, n), "the connection ended too early");
    CHECK_EQ(SYS("tls.close", t), 0);

    t = SYS("tls.open", S("example.test"), 1);
    hello(t);
    for (n = 0; n < 4; n++)
        CHECK_EQ(SYS("tls.put", t, B), 65536);
    CHECK_EQ(SYS("tls.put", t, B), -U_EAGAIN); /* full */
    /* left open: the end of the runtime frees it */
}

int main(void)
{
    int64_t t;
    if (pal_init() < 0)
        return 2;
    start_urt();
    buf = mem(65536);
    t = SYS("tls.open", S("example.test"), 0);
    if (t == -U_ENOSYS)
        printf("SKIPPED: this system has no OpenSSL\n");
    else {
        CHECK_EQ(SYS("tls.close", t), 0);
        RUN(test_arguments);
        RUN(test_failures);
    }
    stop_urt();
    return TEST_RESULT();
}
