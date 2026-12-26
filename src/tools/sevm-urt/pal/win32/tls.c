/* TLS with Schannel, and certificates checked by Windows. */
#define SECURITY_WIN32
#define SCHANNEL_USE_BLACKLISTS
#include "win32.h"

#include <winternl.h>
#include <security.h>
#include <schannel.h>
#include <wincrypt.h>
#include <stdio.h>

typedef struct buffer {
    uint8_t* p;
    size_t n, capacity;
} buffer;

struct pal_tls {
    CredHandle credentials;
    CtxtHandle context;
    int has_credentials, has_context, done, ended, closed, finished;
    wchar_t* host;
    buffer in, out, plain; /* plain: decrypted and not read yet */
    size_t plain_start;
    SecPkgContext_StreamSizes sizes;
    HCERTSTORE roots; /* NULL: those of Windows */
    DWORD error;      /* a code of Windows that ended the session, or 0 */
    DWORD doubt;      /* one of the certificate */
    int early;        /* The connection ended too early. */
};

static uint8_t* extend(buffer* b, size_t n)
{
    if (b->capacity - b->n < n) {
        size_t capacity = b->n + n > 2 * b->capacity ? b->n + n : 2 * b->capacity;
        uint8_t* p = (uint8_t*)realloc(b->p, capacity);
        if (!p)
            return NULL;
        b->p = p;
        b->capacity = capacity;
    }
    return b->p + b->n;
}

static int append(buffer* b, const void* p, size_t n)
{
    uint8_t* to = extend(b, n);
    if (!to)
        return -U_ENOMEM;
    memcpy(to, p, n);
    b->n += n;
    return 0;
}

/* Keeps only the last n bytes. */
static void keep(buffer* b, size_t n)
{
    if (n)
        memmove(b->p, b->p + b->n - n, n);
    b->n = n;
}

static int failed(pal_tls* t, SECURITY_STATUS s)
{
    t->error = (DWORD)s;
    return s == SEC_E_INSUFFICIENT_MEMORY ? -U_ENOMEM : -U_EPROTO;
}

static int needs_input(pal_tls* t)
{
    if (!t->ended)
        return -U_EAGAIN;
    t->early = 1;
    return t->in.n ? -U_EPROTO : -U_ECONNRESET; /* EPROTO: in the middle of a record */
}

int pal_tls_new(const char* host, uint32_t versions, pal_tls** out)
{
    SCH_CREDENTIALS c;
    TLS_PARAMETERS p;
    SECURITY_STATUS s;
    int error = 0;
    pal_tls* t = (pal_tls*)calloc(1, sizeof *t);
    if (!t)
        return -U_ENOMEM;
    t->host = pal_wide(host, &error);
    if (!t->host) {
        free(t);
        return error;
    }
    memset(&c, 0, sizeof c);
    memset(&p, 0, sizeof p);
    p.grbitDisabledProtocols = ~(DWORD)((versions & U_TLS_1_2 ? SP_PROT_TLS1_2_CLIENT : 0) | (versions & U_TLS_1_3 ? SP_PROT_TLS1_3_CLIENT : 0));
    c.dwVersion = SCH_CREDENTIALS_VERSION;
    c.dwFlags = SCH_CRED_MANUAL_CRED_VALIDATION | SCH_CRED_NO_DEFAULT_CREDS | SCH_USE_STRONG_CRYPTO;
    c.cTlsParameters = 1;
    c.pTlsParameters = &p;
    s = AcquireCredentialsHandleW(NULL, (wchar_t*)(uintptr_t)UNISP_NAME_W, SECPKG_CRED_OUTBOUND, NULL, &c, NULL, NULL, &t->credentials, NULL);
    if (s != SEC_E_OK) { /* before Windows 10 1809, or no such version of TLS */
        pal_tls_free(t);
        return s == SEC_E_INSUFFICIENT_MEMORY ? -U_ENOMEM : -U_ENOSYS;
    }
    t->has_credentials = 1;
    *out = t;
    return 0;
}

static void wipe(buffer* b)
{
    if (b->p)
        SecureZeroMemory(b->p, b->capacity);
    free(b->p);
}

void pal_tls_free(pal_tls* t)
{
    if (t->has_context)
        DeleteSecurityContext(&t->context);
    if (t->has_credentials)
        FreeCredentialsHandle(&t->credentials);
    if (t->roots)
        CertCloseStore(t->roots, 0);
    wipe(&t->in);
    wipe(&t->plain);
    free(t->out.p);
    free(t->host);
    free(t);
}

int pal_tls_trust(pal_tls* t, const void* der, size_t n)
{
    if (!t->roots && !(t->roots = CertOpenStore(CERT_STORE_PROV_MEMORY, 0, 0, 0, NULL)))
        return -U_ENOMEM;
    return CertAddEncodedCertificateToStore(t->roots, X509_ASN_ENCODING, (const BYTE*)der, (DWORD)n, CERT_STORE_ADD_USE_EXISTING, NULL) ? 0 : -U_EINVAL;
}

int64_t pal_tls_put(pal_tls* t, const void* p, size_t n)
{
    int r;
    if (n == 0) {
        t->ended = 1;
        return 0;
    }
    if (t->ended)
        return -U_EPIPE;
    if (t->in.n >= PAL_TLS_BUFFER)
        return -U_EAGAIN;
    if (n > PAL_TLS_BUFFER - t->in.n)
        n = PAL_TLS_BUFFER - t->in.n;
    r = append(&t->in, p, n);
    return r < 0 ? r : (int64_t)n;
}

int64_t pal_tls_get(pal_tls* t, void* p, size_t n)
{
    if (n > t->out.n)
        n = t->out.n;
    if (n) {
        memcpy(p, t->out.p, n);
        keep(&t->out, t->out.n - n);
    }
    return (int64_t)n;
}

/* Works on messages of the handshake, also on those that come later in TLS 1.3. 1: finished */
static int step(pal_tls* t, int use_input)
{
    const DWORD flags = ISC_REQ_SEQUENCE_DETECT | ISC_REQ_REPLAY_DETECT | ISC_REQ_CONFIDENTIALITY | ISC_REQ_ALLOCATE_MEMORY
        | ISC_REQ_STREAM | ISC_REQ_EXTENDED_ERROR | ISC_REQ_MANUAL_CRED_VALIDATION;
    for (;;) {
        SecBuffer in[2], out[1];
        SecBufferDesc from = { SECBUFFER_VERSION, 2, in }, to = { SECBUFFER_VERSION, 1, out };
        SECURITY_STATUS s;
        DWORD got = 0;
        int r = 0;
        if (use_input && t->in.n == 0)
            return needs_input(t);
        in[0].BufferType = SECBUFFER_TOKEN;
        in[0].pvBuffer = t->in.p;
        in[0].cbBuffer = (unsigned long)t->in.n;
        memset(&in[1], 0, sizeof in[1]); /* SECBUFFER_EMPTY */
        memset(out, 0, sizeof out);
        out[0].BufferType = SECBUFFER_TOKEN;
        s = InitializeSecurityContextW(&t->credentials, t->has_context ? &t->context : NULL, t->host, flags, 0, 0, use_input ? &from : NULL, 0,
                                       t->has_context ? NULL : &t->context, &to, &got, NULL);
        if (out[0].pvBuffer) {
            r = append(&t->out, out[0].pvBuffer, out[0].cbBuffer);
            FreeContextBuffer(out[0].pvBuffer);
        }
        if (s == SEC_E_INCOMPLETE_MESSAGE)
            return needs_input(t);
        if (FAILED(s))
            return failed(t, s);
        t->has_context = 1;
        if (r < 0)
            return r;
        if (s == SEC_I_INCOMPLETE_CREDENTIALS) /* The server would like a certificate. The next call goes on without one. */
            continue;
        if (use_input)
            keep(&t->in, in[1].BufferType == SECBUFFER_EXTRA ? in[1].cbBuffer : 0);
        if (s == SEC_E_OK)
            return 1;
        if (s != SEC_I_CONTINUE_NEEDED)
            return failed(t, s);
        use_input = 1;
    }
}

int pal_tls_handshake(pal_tls* t)
{
    int r;
    if (t->done)
        return 1;
    if (t->error)
        return -U_EPROTO;
    r = step(t, t->has_context);
    if (r == 1) {
        SECURITY_STATUS s = QueryContextAttributesW(&t->context, SECPKG_ATTR_STREAM_SIZES, &t->sizes);
        if (s != SEC_E_OK)
            return failed(t, s);
        t->done = 1;
    }
    return r;
}

int64_t pal_tls_read(pal_tls* t, void* p, size_t n)
{
    if (!t->done)
        return -U_ENOTCONN;
    if (n == 0)
        return 0;
    while (t->plain.n == t->plain_start) {
        SecBuffer b[4];
        SecBufferDesc message = { SECBUFFER_VERSION, 4, b };
        SECURITY_STATUS s;
        size_t rest = 0;
        int i, r = 0;
        t->plain.n = t->plain_start = 0;
        if (t->closed)
            return 0;
        if (t->error)
            return -U_EPROTO;
        if (t->in.n == 0)
            return needs_input(t);
        memset(b, 0, sizeof b);
        b[0].BufferType = SECBUFFER_DATA;
        b[0].pvBuffer = t->in.p;
        b[0].cbBuffer = (unsigned long)t->in.n;
        s = DecryptMessage(&t->context, &message, 0, NULL);
        if (s == SEC_E_INCOMPLETE_MESSAGE)
            return needs_input(t);
        if (s == SEC_I_CONTEXT_EXPIRED) {
            t->closed = 1;
            continue;
        }
        if (s != SEC_E_OK && s != SEC_I_RENEGOTIATE)
            return failed(t, s);
        for (i = 0; i < 4; i++) {
            if (b[i].BufferType == SECBUFFER_DATA && b[i].cbBuffer && r == 0)
                r = append(&t->plain, b[i].pvBuffer, b[i].cbBuffer);
            if (b[i].BufferType == SECBUFFER_EXTRA)
                rest = b[i].cbBuffer;
        }
        keep(&t->in, rest);
        if (r < 0)
            return r;
        if (s == SEC_I_RENEGOTIATE) { /* in TLS 1.3 also a new key or ticket */
            if (pal_tls_version(t) != U_TLS_1_3)
                return failed(t, SEC_E_UNSUPPORTED_FUNCTION);
            r = step(t, 1);
            if (r < 0)
                return r;
        }
    }
    if (n > t->plain.n - t->plain_start)
        n = t->plain.n - t->plain_start;
    memcpy(p, t->plain.p + t->plain_start, n);
    t->plain_start += n;
    return (int64_t)n;
}

int64_t pal_tls_write(pal_tls* t, const void* p, size_t n)
{
    size_t done = 0;
    if (!t->done)
        return -U_ENOTCONN;
    if (t->finished)
        return -U_EPIPE;
    if (n && t->out.n >= PAL_TLS_BUFFER)
        return -U_EAGAIN;
    while (done < n && t->out.n < PAL_TLS_BUFFER) {
        size_t part = n - done > t->sizes.cbMaximumMessage ? t->sizes.cbMaximumMessage : n - done;
        SecBuffer b[4];
        SecBufferDesc message = { SECBUFFER_VERSION, 4, b };
        SECURITY_STATUS s;
        uint8_t* to = extend(&t->out, t->sizes.cbHeader + part + t->sizes.cbTrailer);
        if (!to)
            return done ? (int64_t)done : -U_ENOMEM;
        memcpy(to + t->sizes.cbHeader, (const uint8_t*)p + done, part);
        memset(b, 0, sizeof b);
        b[0].BufferType = SECBUFFER_STREAM_HEADER;
        b[0].pvBuffer = to;
        b[0].cbBuffer = t->sizes.cbHeader;
        b[1].BufferType = SECBUFFER_DATA;
        b[1].pvBuffer = to + t->sizes.cbHeader;
        b[1].cbBuffer = (unsigned long)part;
        b[2].BufferType = SECBUFFER_STREAM_TRAILER;
        b[2].pvBuffer = to + t->sizes.cbHeader + part;
        b[2].cbBuffer = t->sizes.cbTrailer;
        s = EncryptMessage(&t->context, 0, &message, 0);
        if (s != SEC_E_OK)
            return failed(t, s);
        t->out.n += (size_t)b[0].cbBuffer + b[1].cbBuffer + b[2].cbBuffer;
        done += part;
    }
    return (int64_t)done;
}

int pal_tls_finish(pal_tls* t)
{
    DWORD type = SCHANNEL_SHUTDOWN;
    SecBuffer b = { sizeof type, SECBUFFER_TOKEN, &type };
    SecBufferDesc control = { SECBUFFER_VERSION, 1, &b };
    if (!t->done)
        return -U_ENOTCONN;
    if (!t->finished && !t->error && ApplyControlToken(&t->context, &control) == SEC_E_OK)
        step(t, 0);
    t->finished = 1;
    return 0;
}

/* The certificate of the server. Free it. NULL: none */
static PCCERT_CONTEXT certificate(pal_tls* t)
{
    PCCERT_CONTEXT x = NULL;
    return t->done && QueryContextAttributesW(&t->context, SECPKG_ATTR_REMOTE_CERT_CONTEXT, &x) == SEC_E_OK ? x : NULL;
}

/* 0, or an error of the chain with these checks left out */
static DWORD check(PCCERT_CHAIN_CONTEXT chain, wchar_t* host, DWORD ignored)
{
    SSL_EXTRA_CERT_CHAIN_POLICY_PARA ssl;
    CERT_CHAIN_POLICY_PARA policy;
    CERT_CHAIN_POLICY_STATUS status;
    memset(&ssl, 0, sizeof ssl);
    memset(&policy, 0, sizeof policy);
    memset(&status, 0, sizeof status);
    ssl.cbSize = sizeof ssl;
    ssl.dwAuthType = AUTHTYPE_SERVER;
    ssl.fdwChecks = ignored;
    ssl.pwszServerName = host;
    policy.cbSize = sizeof policy;
    policy.pvExtraPolicyPara = &ssl;
    status.cbSize = sizeof status;
    if (!CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL, chain, &policy, &status))
        return GetLastError();
    return status.dwError;
}

int pal_tls_verify(pal_tls* t)
{
    enum { UNKNOWN_CA = 0x100, WRONG_USAGE = 0x200, WRONG_NAME = 0x1000, WRONG_DATE = 0x2000 };
    char* usage[] = { (char*)(uintptr_t)szOID_PKIX_KP_SERVER_AUTH };
    CERT_CHAIN_PARA para;
    CERT_CHAIN_ENGINE_CONFIG config;
    HCERTCHAINENGINE engine = NULL; /* that of the user */
    PCCERT_CHAIN_CONTEXT chain = NULL;
    PCCERT_CONTEXT x;
    DWORD e;
    int r = 0;
    if (!t->done)
        return -U_ENOTCONN;
    x = certificate(t);
    if (!x)
        return U_TLS_NO_CERTIFICATE;
    memset(&para, 0, sizeof para);
    memset(&config, 0, sizeof config);
    para.cbSize = sizeof para;
    para.RequestedUsage.dwType = USAGE_MATCH_TYPE_AND;
    para.RequestedUsage.Usage.cUsageIdentifier = 1;
    para.RequestedUsage.Usage.rgpszUsageIdentifier = usage;
    config.cbSize = sizeof config;
    config.hExclusiveRoot = t->roots;
    if ((t->roots && !CertCreateCertificateChainEngine(&config, &engine))
        || !CertGetCertificateChain(engine, x, NULL, x->hCertStore, &para, 0, NULL, &chain)) {
        t->doubt = GetLastError();
        r = U_TLS_UNTRUSTED;
    } else {
        e = check(chain, t->host, UNKNOWN_CA | WRONG_USAGE | WRONG_DATE);
        if (e == (DWORD)CERT_E_CN_NO_MATCH) {
            r |= U_TLS_WRONG_NAME;
            t->doubt = e;
        }
        e = check(chain, t->host, WRONG_NAME);
        if (e) {
            r |= U_TLS_UNTRUSTED;
            t->doubt = e;
        }
        CertFreeCertificateChain(chain);
    }
    if (engine)
        CertFreeCertificateChainEngine(engine);
    CertFreeCertificateContext(x);
    return r;
}

int pal_tls_version(pal_tls* t)
{
    SecPkgContext_ConnectionInfo info;
    if (!t->has_context || QueryContextAttributesW(&t->context, SECPKG_ATTR_CONNECTION_INFO, &info) != SEC_E_OK)
        return -U_ENOTCONN;
    return info.dwProtocol & SP_PROT_TLS1_3_CLIENT ? U_TLS_1_3 : U_TLS_1_2;
}

int pal_tls_certificate(pal_tls* t, pal_text* out)
{
    PCCERT_CONTEXT x = certificate(t);
    if (!x)
        return -U_ENOTCONN;
    out->p = (char*)malloc((size_t)x->cbCertEncoded + 1);
    if (out->p) {
        memcpy(out->p, x->pbCertEncoded, x->cbCertEncoded);
        out->n = x->cbCertEncoded;
    }
    CertFreeCertificateContext(x);
    return out->p ? 0 : -U_ENOMEM;
}

int pal_tls_error(pal_tls* t, pal_text* out)
{
    wchar_t text[512];
    DWORD n, e = t->error ? t->error : t->doubt;
    if (t->early)
        return pal_text_wide(out, L"the connection ended too early", 30);
    if (!e)
        return pal_text_wide(out, L"", 0);
    n = FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, NULL, e, 0, text, 512, NULL);
    while (n && (text[n - 1] <= ' ' || text[n - 1] == '.'))
        n--;
    if (!n)
        n = (DWORD)swprintf(text, 512, L"error 0x%08lX", e);
    return pal_text_wide(out, text, n);
}
