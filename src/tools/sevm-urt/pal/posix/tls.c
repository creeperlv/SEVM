/* TLS with OpenSSL 3 or 1.1. The library is loaded when a program first uses it, so nothing else needs it, neither to
 * build nor to run. Its functions are therefore declared here. Their binary interface is stable. */
#include "posix.h"

#include <dlfcn.h>
#include <pthread.h>
#include <stdio.h>

typedef struct SSL SSL;
typedef struct SSL_CTX SSL_CTX;
typedef struct BIO BIO;
typedef struct X509 X509;
typedef struct X509_STORE X509_STORE;

static struct {
    const void* (*TLS_client_method)(void);
    SSL_CTX* (*SSL_CTX_new)(const void* method);
    int (*SSL_CTX_set_default_verify_paths)(SSL_CTX* c);
    unsigned long long (*SSL_CTX_set_options)(SSL_CTX* c, unsigned long long options); /* unsigned long in 1.1 */
    SSL* (*SSL_new)(SSL_CTX* c);
    void (*SSL_free)(SSL* s);
    void (*SSL_set_bio)(SSL* s, BIO* in, BIO* out);
    void (*SSL_set_connect_state)(SSL* s);
    long (*SSL_ctrl)(SSL* s, int command, long number, void* pointer);
    int (*SSL_do_handshake)(SSL* s);
    int (*SSL_read)(SSL* s, void* p, int n);
    int (*SSL_write)(SSL* s, const void* p, int n);
    int (*SSL_shutdown)(SSL* s);
    int (*SSL_get_error)(const SSL* s, int result);
    long (*SSL_get_verify_result)(const SSL* s);
    int (*SSL_version)(const SSL* s);
    BIO* (*BIO_new)(const void* method);
    const void* (*BIO_s_mem)(void);
    int (*BIO_free)(BIO* b);
    int (*BIO_read)(BIO* b, void* p, int n);
    int (*BIO_write)(BIO* b, const void* p, int n);
    size_t (*BIO_ctrl_pending)(BIO* b);
    long (*BIO_ctrl)(BIO* b, int command, long number, void* pointer);
    X509* (*d2i_X509)(X509** out, const unsigned char** p, long n);
    int (*i2d_X509)(const X509* x, unsigned char** p);
    void (*X509_free)(X509* x);
    int (*X509_check_host)(X509* x, const char* name, size_t n, unsigned flags, char** peer);
    int (*X509_check_ip_asc)(X509* x, const char* address, unsigned flags);
    int (*SSL_has_pending)(const SSL* s);
    const char* (*X509_verify_cert_error_string)(long n);
    X509_STORE* (*X509_STORE_new)(void);
    int (*X509_STORE_add_cert)(X509_STORE* s, X509* x);
    void (*X509_STORE_free)(X509_STORE* s);
    unsigned long (*ERR_get_error)(void);
    void (*ERR_clear_error)(void);
    const char* (*ERR_reason_error_string)(unsigned long e);
    X509* (*SSL_get1_peer_certificate)(const SSL* s);
} ssl;

/* From the headers of OpenSSL */
enum {
    CTRL_SET_HOSTNAME = 55, CTRL_SET_VERIFY_STORE = 106, CTRL_SET_MIN_VERSION = 123, CTRL_SET_MAX_VERSION = 124,
    OP_NO_RENEGOTIATION = 1 << 30, NO_PARTIAL_WILDCARDS = 4,
    BIO_SET_MEM_EOF_RETURN = 130, ERROR_WANT_READ = 2, ERROR_ZERO_RETURN = 6, VERSION_1_2 = 0x0303, VERSION_1_3 = 0x0304
};

static pthread_once_t once = PTHREAD_ONCE_INIT;
static SSL_CTX* context; /* NULL: there is no OpenSSL */

static int load(void* library, const char* name, void* function)
{
    void* p = dlsym(library, name); /* also finds those of libcrypto */
    memcpy(function, &p, sizeof p);
    return p != NULL;
}

static void start(void)
{
    static const char* const names[] = {
#ifdef __APPLE__
        "libssl.3.dylib", "/opt/homebrew/lib/libssl.3.dylib", "/usr/local/lib/libssl.3.dylib"
#else
        "libssl.so.3", "libssl.so.1.1"
#endif
    };
    void* library = NULL;
    size_t i;
    int ok = 1;
    for (i = 0; !library && i < sizeof names / sizeof names[0]; i++)
        library = dlopen(names[i], RTLD_NOW | RTLD_LOCAL);
    if (!library)
        return;
#define LOAD(name) ok = load(library, #name, &ssl.name) && ok
    LOAD(TLS_client_method); LOAD(SSL_CTX_new); LOAD(SSL_CTX_set_default_verify_paths); LOAD(SSL_CTX_set_options); LOAD(SSL_new); LOAD(SSL_free);
    LOAD(SSL_set_bio); LOAD(SSL_set_connect_state); LOAD(SSL_ctrl); LOAD(SSL_do_handshake); LOAD(SSL_read); LOAD(SSL_write);
    LOAD(SSL_shutdown); LOAD(SSL_has_pending); LOAD(SSL_get_error); LOAD(SSL_get_verify_result); LOAD(SSL_version); LOAD(BIO_new); LOAD(BIO_s_mem);
    LOAD(BIO_free); LOAD(BIO_read); LOAD(BIO_write); LOAD(BIO_ctrl_pending); LOAD(BIO_ctrl); LOAD(d2i_X509); LOAD(i2d_X509);
    LOAD(X509_free); LOAD(X509_check_host); LOAD(X509_check_ip_asc); LOAD(X509_verify_cert_error_string); LOAD(X509_STORE_new);
    LOAD(X509_STORE_add_cert); LOAD(X509_STORE_free); LOAD(ERR_get_error); LOAD(ERR_clear_error); LOAD(ERR_reason_error_string);
#undef LOAD
    if (!load(library, "SSL_get1_peer_certificate", &ssl.SSL_get1_peer_certificate)) /* the name in 1.1 */
        ok = load(library, "SSL_get_peer_certificate", &ssl.SSL_get1_peer_certificate) && ok;
    if (!ok)
        return;
    context = ssl.SSL_CTX_new(ssl.TLS_client_method());
    if (context) {
        ssl.SSL_CTX_set_default_verify_paths(context);
        ssl.SSL_CTX_set_options(context, OP_NO_RENEGOTIATION); /* It could change the certificate after it was verified. */
    }
    ssl.ERR_clear_error(); /* Without certificates of the system, no server is trusted. */
}

struct pal_tls {
    SSL* s;
    BIO *in, *out; /* owned by s */
    X509_STORE* roots;
    char* host;
    int done, ended, finished;
    char error[256];
};

int pal_tls_new(const char* host, uint32_t versions, pal_tls** out)
{
    pal_tls* t;
    pthread_once(&once, start);
    if (!context)
        return -U_ENOSYS;
    t = (pal_tls*)calloc(1, sizeof *t);
    if (!t)
        return -U_ENOMEM;
    t->host = strdup(host);
    t->s = ssl.SSL_new(context);
    t->in = ssl.BIO_new(ssl.BIO_s_mem());
    t->out = ssl.BIO_new(ssl.BIO_s_mem());
    if (!t->host || !t->s || !t->in || !t->out) {
        if (t->in)
            ssl.BIO_free(t->in);
        if (t->out)
            ssl.BIO_free(t->out);
        pal_tls_free(t);
        return -U_ENOMEM;
    }
    ssl.BIO_ctrl(t->in, BIO_SET_MEM_EOF_RETURN, -1, NULL); /* empty: more can come */
    ssl.SSL_set_bio(t->s, t->in, t->out);
    ssl.SSL_set_connect_state(t->s);
    ssl.SSL_ctrl(t->s, CTRL_SET_MIN_VERSION, versions & U_TLS_1_2 ? VERSION_1_2 : VERSION_1_3, NULL);
    ssl.SSL_ctrl(t->s, CTRL_SET_MAX_VERSION, versions & U_TLS_1_3 ? VERSION_1_3 : VERSION_1_2, NULL);
    if (!pal_is_address(host) && ssl.SSL_ctrl(t->s, CTRL_SET_HOSTNAME, 0, t->host) != 1) {
        ssl.ERR_clear_error();
        pal_tls_free(t);
        return -U_EINVAL; /* longer than a name can be */
    }
    *out = t;
    return 0;
}

void pal_tls_free(pal_tls* t)
{
    if (t->s)
        ssl.SSL_free(t->s);
    if (t->roots)
        ssl.X509_STORE_free(t->roots);
    free(t->host);
    free(t);
}

int pal_tls_trust(pal_tls* t, const void* der, size_t n)
{
    const unsigned char* p = (const unsigned char*)der;
    X509* x = ssl.d2i_X509(NULL, &p, (long)n);
    int ok = x != NULL;
    if (ok && !t->roots) {
        t->roots = ssl.X509_STORE_new();
        ok = t->roots && ssl.SSL_ctrl(t->s, CTRL_SET_VERIFY_STORE, 1, t->roots) == 1;
    }
    ok = ok && ssl.X509_STORE_add_cert(t->roots, x) == 1;
    if (x)
        ssl.X509_free(x);
    ssl.ERR_clear_error();
    return ok ? 0 : -U_EINVAL;
}

int64_t pal_tls_put(pal_tls* t, const void* p, size_t n)
{
    size_t waiting = ssl.BIO_ctrl_pending(t->in);
    int r;
    if (n == 0) {
        t->ended = 1;
        ssl.BIO_ctrl(t->in, BIO_SET_MEM_EOF_RETURN, 0, NULL);
        return 0;
    }
    if (t->ended)
        return -U_EPIPE;
    if (waiting >= PAL_TLS_BUFFER)
        return -U_EAGAIN;
    if (n > PAL_TLS_BUFFER - waiting)
        n = PAL_TLS_BUFFER - waiting;
    r = ssl.BIO_write(t->in, p, (int)n);
    return r > 0 ? r : -U_ENOMEM;
}

int64_t pal_tls_get(pal_tls* t, void* p, size_t n)
{
    int r = n ? ssl.BIO_read(t->out, p, (int)n) : 0;
    return r > 0 ? r : 0;
}

static int64_t failed(pal_tls* t, int result)
{
    int e = ssl.SSL_get_error(t->s, result);
    unsigned long code = ssl.ERR_get_error();
    const char* reason = code ? ssl.ERR_reason_error_string(code) : NULL;
    ssl.ERR_clear_error();
    if (e == ERROR_WANT_READ)
        return -U_EAGAIN;
    if (e == ERROR_ZERO_RETURN)
        return 0;
    if (t->ended && ssl.BIO_ctrl_pending(t->in) == 0) {
        snprintf(t->error, sizeof t->error, "the connection ended too early");
        return ssl.SSL_has_pending(t->s) ? -U_EPROTO : -U_ECONNRESET; /* EPROTO: in the middle of a record */
    }
    snprintf(t->error, sizeof t->error, "%s", reason ? reason : "unknown error");
    return -U_EPROTO;
}

int pal_tls_handshake(pal_tls* t)
{
    int r;
    if (t->done)
        return 1;
    ssl.ERR_clear_error();
    r = ssl.SSL_do_handshake(t->s);
    if (r != 1) {
        int64_t e = failed(t, r);
        return e ? (int)e : -U_EPROTO;
    }
    t->done = 1;
    return 1;
}

int64_t pal_tls_read(pal_tls* t, void* p, size_t n)
{
    int r;
    if (!t->done)
        return -U_ENOTCONN;
    if (n == 0)
        return 0;
    ssl.ERR_clear_error();
    r = ssl.SSL_read(t->s, p, (int)n);
    return r > 0 ? r : failed(t, r);
}

int64_t pal_tls_write(pal_tls* t, const void* p, size_t n)
{
    int r;
    if (!t->done)
        return -U_ENOTCONN;
    if (t->finished)
        return -U_EPIPE;
    if (n == 0)
        return 0;
    if (ssl.BIO_ctrl_pending(t->out) >= PAL_TLS_BUFFER)
        return -U_EAGAIN;
    ssl.ERR_clear_error();
    r = ssl.SSL_write(t->s, p, (int)(n > PAL_TLS_BUFFER ? PAL_TLS_BUFFER : n));
    if (r <= 0) {
        int64_t e = failed(t, r);
        return e ? e : -U_EPIPE;
    }
    return r;
}

int pal_tls_finish(pal_tls* t)
{
    if (!t->done)
        return -U_ENOTCONN;
    if (!t->finished)
        ssl.SSL_shutdown(t->s);
    ssl.ERR_clear_error();
    t->finished = 1;
    return 0;
}

int pal_tls_verify(pal_tls* t)
{
    X509* x;
    long result;
    int r = 0;
    if (!t->done)
        return -U_ENOTCONN;
    x = ssl.SSL_get1_peer_certificate(t->s);
    if (!x)
        return U_TLS_NO_CERTIFICATE;
    if ((pal_is_address(t->host) ? ssl.X509_check_ip_asc(x, t->host, 0) : ssl.X509_check_host(x, t->host, 0, NO_PARTIAL_WILDCARDS, NULL)) != 1) {
        r |= U_TLS_WRONG_NAME;
        snprintf(t->error, sizeof t->error, "the certificate is for another name");
    }
    result = ssl.SSL_get_verify_result(t->s);
    if (result != 0) {
        r |= U_TLS_UNTRUSTED;
        snprintf(t->error, sizeof t->error, "%s", ssl.X509_verify_cert_error_string(result));
    }
    ssl.X509_free(x);
    ssl.ERR_clear_error();
    return r;
}

int pal_tls_version(pal_tls* t)
{
    return !t->done ? -U_ENOTCONN : ssl.SSL_version(t->s) == VERSION_1_3 ? U_TLS_1_3 : U_TLS_1_2;
}

int pal_tls_certificate(pal_tls* t, pal_text* out)
{
    X509* x = t->done ? ssl.SSL_get1_peer_certificate(t->s) : NULL;
    unsigned char* p = NULL;
    int n, r;
    if (!x)
        return -U_ENOTCONN;
    n = ssl.i2d_X509(x, NULL);
    if (n > 0 && (p = (unsigned char*)malloc((size_t)n)) != NULL) {
        unsigned char* to = p; /* i2d moves it */
        n = ssl.i2d_X509(x, &to);
    }
    ssl.X509_free(x);
    if (!p || n <= 0) {
        free(p);
        return -U_ENOMEM;
    }
    r = pal_text_set(out, (const char*)p, (size_t)n);
    free(p);
    return r;
}

int pal_tls_error(pal_tls* t, pal_text* out)
{
    return pal_text_set(out, t->error, strlen(t->error));
}
