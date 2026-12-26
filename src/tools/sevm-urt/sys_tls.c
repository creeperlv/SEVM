/* 0x000A tls: the client side of TLS, on buffers. The guest moves the encrypted bytes. */
#include "urt.h"

#include <stdlib.h>
#include <string.h>

typedef struct tls_object {
    urt_object object;
    pal_tls* tls;
    pal_mutex* lock; /* One thread may read while another one writes. */
} tls_object;

static void tls_free(tls_object* o)
{
    if (o->tls)
        pal_tls_free(o->tls);
    if (o->lock)
        pal_mutex_free(o->lock);
    free(o);
}

void urt_secure_free(urt_object* o)
{
    tls_free((tls_object*)o);
}

static size_t limited(uint64_t n)
{
    return n > 0x100000 ? 0x100000 : (size_t)n;
}

static tls_object* begin(urt_call* c)
{
    tls_object* o = (tls_object*)urt_object_use(c->u, c->a[0], OBJ_SECURE);
    if (o)
        pal_mutex_lock(o->lock);
    else
        c->err = -U_EINVAL;
    return o;
}

static int64_t end(urt_call* c, tls_object* o, int64_t r)
{
    pal_mutex_unlock(o->lock);
    urt_object_done(c->u, &o->object);
    return r;
}

static int64_t sys_open(urt_call* c)
{
    const char* host = urt_string(c, 0);
    tls_object* o;
    int64_t r;
    if (!host)
        return c->err;
    if (c->a[2] > (U_TLS_1_2 | U_TLS_1_3) || !*host || *host == '.') /* OpenSSL would take a dot in front for any name before it. */
        return -U_EINVAL;
    o = (tls_object*)calloc(1, sizeof *o);
    if (!o)
        return -U_ENOMEM;
    o->lock = pal_mutex_new();
    r = o->lock ? pal_tls_new(host, c->a[2] ? (uint32_t)c->a[2] : U_TLS_1_2 | U_TLS_1_3, &o->tls) : -U_ENOMEM;
    if (r >= 0)
        r = urt_object_add(c->u, &o->object, OBJ_SECURE);
    if (r < 0)
        tls_free(o);
    return r;
}

static int64_t sys_close(urt_call* c)
{
    urt_object* o;
    int r = urt_object_remove(c->u, c->a[0], OBJ_SECURE, &o);
    if (r == 0)
        urt_secure_free(o);
    return r;
}

/* The functions with a buffer of the guest */
static int64_t with_buffer(urt_call* c, int out, int64_t (*call)(pal_tls* t, void* p, size_t n))
{
    void* p = out ? urt_out(c, c->a[1], c->a[2]) : (void*)(uintptr_t)urt_in(c, c->a[1], c->a[2]);
    tls_object* o = p ? begin(c) : NULL;
    return o ? end(c, o, call(o->tls, p, limited(c->a[2]))) : c->err;
}

static int64_t trust(pal_tls* t, void* p, size_t n) { return pal_tls_trust(t, p, n); }
static int64_t put(pal_tls* t, void* p, size_t n) { return pal_tls_put(t, p, n); }
static int64_t write_plain(pal_tls* t, void* p, size_t n) { return pal_tls_write(t, p, n); }

static int64_t sys_trust(urt_call* c) { return c->a[2] > 0x100000 ? -U_EINVAL : with_buffer(c, 0, trust); }
static int64_t sys_put(urt_call* c) { return with_buffer(c, 0, put); }
static int64_t sys_get(urt_call* c) { return with_buffer(c, 1, pal_tls_get); }
static int64_t sys_read(urt_call* c) { return with_buffer(c, 1, pal_tls_read); }
static int64_t sys_write(urt_call* c) { return with_buffer(c, 0, write_plain); }

static int64_t sys_handshake(urt_call* c)
{
    tls_object* o = begin(c);
    return o ? end(c, o, pal_tls_handshake(o->tls)) : c->err;
}

static int64_t sys_verify(urt_call* c)
{
    tls_object* o = (tls_object*)urt_object_use(c->u, c->a[0], OBJ_SECURE);
    int64_t r;
    if (!o)
        return -U_EINVAL;
    urt_block(c); /* The system can download missing certificates of the chain. */
    pal_mutex_lock(o->lock);
    r = pal_tls_verify(o->tls);
    pal_mutex_unlock(o->lock);
    urt_unblock(c);
    urt_object_done(c->u, &o->object);
    return r;
}

static int64_t sys_finish(urt_call* c)
{
    tls_object* o = begin(c);
    return o ? end(c, o, pal_tls_finish(o->tls)) : c->err;
}

static int64_t sys_version(urt_call* c)
{
    tls_object* o = begin(c);
    return o ? end(c, o, pal_tls_version(o->tls)) : c->err;
}

/* The same rules as for strings */
static int64_t text(urt_call* c, int (*get)(pal_tls* t, pal_text* out))
{
    pal_text t = { NULL, 0 };
    tls_object* o = begin(c);
    return o ? urt_out_text(c, 1, end(c, o, get(o->tls, &t)), &t) : c->err;
}

static int64_t sys_certificate(urt_call* c) { return text(c, pal_tls_certificate); }
static int64_t sys_error(urt_call* c) { return text(c, pal_tls_error); }

const urt_syscall urt_tls_calls[] = {
    { 10, 0x01, 3, "tls.open", sys_open },
    { 10, 0x02, 1, "tls.close", sys_close },
    { 10, 0x03, 3, "tls.trust", sys_trust },
    { 10, 0x04, 3, "tls.put", sys_put },
    { 10, 0x05, 3, "tls.get", sys_get },
    { 10, 0x06, 1, "tls.handshake", sys_handshake },
    { 10, 0x07, 3, "tls.read", sys_read },
    { 10, 0x08, 3, "tls.write", sys_write },
    { 10, 0x09, 1, "tls.finish", sys_finish },
    { 10, 0x0A, 1, "tls.verify", sys_verify },
    { 10, 0x0B, 1, "tls.version", sys_version },
    { 10, 0x0C, 3, "tls.certificate", sys_certificate },
    { 10, 0x0D, 3, "tls.error", sys_error },
    { 0, 0, 0, NULL, NULL }
};
