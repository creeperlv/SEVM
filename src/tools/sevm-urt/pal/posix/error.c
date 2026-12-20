#include "posix.h"

#include <stdio.h>

int pal_trace;

int pal_map_error(int e)
{
    switch (e) {
#define SAME(name) case name: return -U_##name;
    SAME(EPERM) SAME(ENOENT) SAME(ESRCH) SAME(EINTR) SAME(EIO) SAME(E2BIG) SAME(ENOEXEC)
    SAME(EBADF) SAME(ECHILD) SAME(EAGAIN) SAME(ENOMEM) SAME(EACCES) SAME(EBUSY) SAME(EEXIST)
    SAME(EXDEV) SAME(ENODEV) SAME(ENOTDIR) SAME(EISDIR) SAME(EINVAL) SAME(ENFILE) SAME(EMFILE)
    SAME(ENOTTY) SAME(EFBIG) SAME(ENOSPC) SAME(ESPIPE) SAME(EROFS) SAME(EMLINK) SAME(EPIPE)
    SAME(ERANGE) SAME(EDEADLK) SAME(ENAMETOOLONG) SAME(ENOSYS) SAME(ENOTEMPTY) SAME(ELOOP)
    SAME(EOVERFLOW) SAME(ENOTSOCK) SAME(EDESTADDRREQ) SAME(EMSGSIZE) SAME(EPROTOTYPE)
    SAME(ENOPROTOOPT) SAME(EPROTONOSUPPORT) SAME(EOPNOTSUPP) SAME(EAFNOSUPPORT) SAME(EADDRINUSE)
    SAME(EADDRNOTAVAIL) SAME(ENETDOWN) SAME(ENETUNREACH) SAME(ECONNABORTED) SAME(ECONNRESET)
    SAME(ENOBUFS) SAME(EISCONN) SAME(ENOTCONN) SAME(ETIMEDOUT) SAME(ECONNREFUSED)
    SAME(EHOSTUNREACH) SAME(EALREADY) SAME(EINPROGRESS)
#undef SAME
#if EWOULDBLOCK != EAGAIN
    case EWOULDBLOCK: return -U_EAGAIN;
#endif
#if ENOTSUP != EOPNOTSUPP
    case ENOTSUP: return -U_EOPNOTSUPP;
#endif
    case ETXTBSY: return -U_EBUSY;
    case EILSEQ: return -U_EINVAL;
    case EDQUOT: return -U_ENOSPC;
    case ENXIO: return -U_ENODEV;
    default:
        if (pal_trace)
            fprintf(stderr, "sevm-urt: errno %d (%s) has no portable number, EIO is used\n", e, strerror(e));
        return -U_EIO;
    }
}

int pal_text_set(pal_text* t, const char* s, size_t n)
{
    t->p = (char*)malloc(n + 1);
    if (!t->p)
        return -U_ENOMEM;
    memcpy(t->p, s, n);
    t->p[n] = 0;
    t->n = n;
    return 0;
}
