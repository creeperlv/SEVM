/* Checked access to guest memory. */
#include "urt.h"

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

int64_t urt_trap(urt_call* c, const char* format, ...)
{
    char message[320];
    va_list args;
    if (c->status != SEVM_OK)
        return 0;
    urt_unblock(c);
    va_start(args, format);
    vsnprintf(message, sizeof message, format, args);
    va_end(args);
    c->status = SEVM_Trap(c->cpu, SEVM_ERR_TRAP, message);
    c->err = 0;
    return 0;
}

static void* access(urt_call* c, uint64_t ptr, uint64_t length, int writable)
{
    static uint8_t empty;
    void* host = NULL;
    SEVMPin* pin = NULL;
    char message[160];
    SEVM_Status s = SEVM_ERR_OUT_OF_BOUNDS;
    if (c->status != SEVM_OK)
        return NULL;
    if (length == 0)
        return &empty;
    if (c->pin_count == URT_MAX_HOLDS)
        abort();
    if (length <= UINT32_MAX)
        s = SEVM_PinMem(c->cpu, ptr, (uint32_t)length, writable, &host, &pin);
    if (s == SEVM_OK) {
        c->pins[c->pin_count++] = pin;
        return host;
    }
    snprintf(message, sizeof message, "syscall %s memory: %llu bytes at 0x%08X:0x%08X",
             !writable                       ? "cannot read"
             : s == SEVM_ERR_READONLY_WRITE ? "cannot write read-only"
                                            : "cannot write",
             (unsigned long long)length, (unsigned)SEVM_PTR_SLOT(ptr),
             (unsigned)SEVM_PTR_OFFSET(ptr));
    c->status = SEVM_Trap(c->cpu, s, message);
    c->err = 0;
    return NULL;
}

const void* urt_in(urt_call* c, uint64_t ptr, uint64_t length)
{
    return access(c, ptr, length, 0);
}

void* urt_out(urt_call* c, uint64_t ptr, uint64_t length)
{
    return access(c, ptr, length, 1);
}

void* urt_keep(urt_call* c, void* p)
{
    if (!p) {
        c->err = -U_ENOMEM;
        return NULL;
    }
    if (c->mem_count == URT_MAX_HOLDS)
        abort();
    c->mem[c->mem_count++] = p;
    return p;
}

const char* urt_string_at(urt_call* c, uint64_t ptr, uint64_t length)
{
    const void* in = urt_in(c, ptr, length);
    char* s;
    if (!in)
        return NULL;
    s = (char*)urt_keep(c, malloc((size_t)length + 1));
    if (!s)
        return NULL;
    memcpy(s, in, (size_t)length);
    s[length] = 0;
    if (memchr(s, 0, (size_t)length)) {
        c->err = -U_EINVAL;
        return NULL;
    }
    return s;
}

const char* urt_string(urt_call* c, int i)
{
    return urt_string_at(c, c->a[i], c->a[i + 1]);
}

int64_t urt_out_string(urt_call* c, int i, const char* s, size_t n)
{
    void* out = urt_out(c, c->a[i], c->a[i + 1]);
    if (!out)
        return c->err;
    if (n <= c->a[i + 1])
        memcpy(out, s, n);
    return (int64_t)n;
}

int64_t urt_out_text(urt_call* c, int i, int64_t result, pal_text* t)
{
    if (result >= 0) {
        result = urt_out_string(c, i, t->p, t->n);
        free(t->p);
    }
    return result;
}

void urt_block(urt_call* c)
{
    SEVM_EnterBlocking(c->cpu);
    c->blocking = 1;
}

void urt_unblock(urt_call* c)
{
    if (c->blocking) {
        c->blocking = 0;
        SEVM_ExitBlocking(c->cpu);
    }
}

void urt_release(urt_call* c)
{
    urt_unblock(c);
    while (c->file_count)
        urt_file_unref(c->u, c->files[--c->file_count]);
    while (c->pin_count)
        SEVM_UnpinMem(c->cpu, c->pins[--c->pin_count]);
    while (c->mem_count)
        free(c->mem[--c->mem_count]);
}
