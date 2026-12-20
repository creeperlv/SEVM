/* Shared by the Windows implementation. */
#ifndef SEVM_PAL_WIN32_H
#define SEVM_PAL_WIN32_H

#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include "../pal.h"

#include <stdlib.h>
#include <string.h>

struct pal_file {
    pal_kind kind;
    HANDLE h;
    SOCKET s;
    int nonblocking;
    int append;
    int writable;
    /* Regular files: a positioned transfer moves the common position, so all
     * transfers are serialised. */
    SRWLOCK position;
    /* Console input: UTF-8 bytes that did not fit into the last buffer. */
    char rest[8];
    int rest_count;
    wchar_t high_surrogate;
    /* PAL_DIR */
    WIN32_FIND_DATAW entry;
    int has_entry, at_end;
    /* PAL_SIGNAL; the handle is a manual-reset event */
    uint32_t signal_mask;
    uint8_t signals[64];
    int signal_count;
    struct pal_file* next_listener;
    /* PAL_SOCKET */
    int socket_type, reuse_address;
};

#define OS_ERROR() pal_map_error((int)GetLastError())
#define NET_ERROR() pal_map_error(WSAGetLastError())

int pal_file_new(pal_kind kind, HANDLE h, pal_file** out); /* closes h on failure */
/* malloc'd UTF-16; NULL after setting *error */
wchar_t* pal_wide(const char* s, int* error);
/* The same for paths: backslashes, and the \\?\ form if it is long. */
wchar_t* pal_wide_path(const char* s, int* error);
int pal_text_wide(pal_text* t, const wchar_t* s, size_t n);

int64_t pal_signal_read(pal_file* f, void* p, size_t n);
void pal_signal_close(pal_file* f);
int pal_signal_raise(int sig); /* 1: a descriptor took it */
#endif
