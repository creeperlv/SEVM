/* Shared by the POSIX implementation. */
#ifndef SEVM_PAL_POSIX_H
#define SEVM_PAL_POSIX_H

#ifdef __APPLE__
#define _DARWIN_C_SOURCE 1
#else
#define _GNU_SOURCE 1
#endif
#include "../pal.h"

#include <errno.h>
#include <fcntl.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

struct pal_file {
    pal_kind kind;
    int fd;
    void* dir;        /* DIR* */
    uint32_t signals; /* PAL_SIGNAL: index of the listener */
};

#define OS_ERROR() pal_map_error(errno)
/* Repeats a call that a signal interrupted. */
#define RETRY(result, call)                       \
    do {                                          \
        result = (call);                          \
    } while (result < 0 && errno == EINTR)

int pal_file_new(pal_kind kind, int fd, pal_file** out); /* closes fd on failure */
int pal_text_set(pal_text* t, const char* s, size_t n);
int pal_cloexec(int fd);
void pal_signal_close(pal_file* f);
#endif
