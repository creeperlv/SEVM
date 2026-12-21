/* Builds SEVM instructions and SEF files in memory, for tests that run without
 * the assembler. Encodes real binaries; tests/vectors checks the encoding. */
#ifndef SEVM_BUILD_H
#define SEVM_BUILD_H
#include "sevm.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    uint8_t* p;
    size_t n, cap;
} Buf;

static inline void buf_put(Buf* b, const void* p, size_t n)
{
    if (b->n + n > b->cap) {
        b->cap = (b->n + n) * 2;
        b->p = (uint8_t*)realloc(b->p, b->cap);
        if (!b->p)
            abort();
    }
    if (n)
        memcpy(b->p + b->n, p, n);
    b->n += n;
}
static inline void buf_int(Buf* b, uint64_t v, int bytes)
{
    int i;
    for (i = 0; i < bytes; i++) {
        uint8_t c = (uint8_t)(v >> (8 * i));
        buf_put(b, &c, 1);
    }
}
static inline void buf_free(Buf* b)
{
    free(b->p);
    memset(b, 0, sizeof *b);
}

typedef struct {
    const char *name, *author, *version;
    Buf code, data, symbols, relocs;
    uint32_t symbol_count, reloc_count;
} Mod;

static inline void mod_free(Mod* m)
{
    buf_free(&m->code);
    buf_free(&m->data);
    buf_free(&m->symbols);
    buf_free(&m->relocs);
}
static inline uint32_t mod_data(Mod* m, const void* p, size_t n)
{
    uint32_t at = (uint32_t)m->data.n;
    buf_put(&m->data, p, n);
    return at;
}
static inline uint32_t mod_symbol_at(Mod* m, uint64_t name_offset, int type, int flags, uint32_t lib,
                                     uint64_t offset, uint64_t size)
{
    buf_int(&m->symbols, name_offset, 8);
    buf_int(&m->symbols, (uint64_t)type, 2);
    buf_int(&m->symbols, (uint64_t)flags, 2);
    buf_int(&m->symbols, lib, 4);
    buf_int(&m->symbols, offset, 8);
    buf_int(&m->symbols, size, 8);
    return m->symbol_count++;
}
static inline uint32_t mod_symbol(Mod* m, const char* name, int type, int flags, uint32_t lib,
                                  uint64_t offset, uint64_t size)
{
    return mod_symbol_at(m, mod_data(m, name, strlen(name) + 1), type, flags, lib, offset, size);
}
static inline void mod_reloc(Mod* m, uint32_t at, uint32_t symbol, uint32_t addend)
{
    buf_int(&m->relocs, at, 4);
    buf_int(&m->relocs, symbol, 4);
    buf_int(&m->relocs, addend, 4);
    m->reloc_count++;
}
/* Starts an exported function at the current end of the code. */
static inline uint32_t mod_func(Mod* m, const char* name)
{
    return mod_symbol(m, name, SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_EXPORT, SEVM_NO_INDEX, m->code.n, 0);
}
static inline void buf_text(Buf* b, const char* s)
{
    size_t n = s ? strlen(s) : 0;
    buf_int(b, n, 4);
    buf_put(b, s, n);
}
static inline Buf mod_build(const Mod* m)
{
    Buf b = { 0 };
    buf_put(&b, "SEVM", 4);
    buf_int(&b, SEVM_FORMAT_VERSION, 4);
    buf_text(&b, m->name);
    buf_text(&b, m->author);
    buf_text(&b, m->version);
    buf_text(&b, "");
    buf_text(&b, "");
    buf_int(&b, 0, 1);
    buf_int(&b, m->code.n, 8);
    buf_int(&b, m->data.n, 8);
    buf_put(&b, m->code.p, m->code.n);
    buf_put(&b, m->data.p, m->data.n);
    buf_int(&b, m->symbol_count, 8);
    buf_put(&b, m->symbols.p, m->symbols.n);
    buf_int(&b, m->reloc_count, 8);
    buf_put(&b, m->relocs.p, m->relocs.n);
    return b;
}

/* ---- Instructions -------------------------------------------------------- */

static inline void op(Mod* m, int o, int a, int b, int c, int d, int e)
{
    uint8_t i[8] = { (uint8_t)o, (uint8_t)a, (uint8_t)b, (uint8_t)c, (uint8_t)d, (uint8_t)e, 0, 0 };
    buf_put(&m->code, i, 8);
}
static inline void op_u32(Mod* m, int o, int a, int b, int c, uint32_t v)
{
    uint8_t i[4] = { (uint8_t)o, (uint8_t)a, (uint8_t)b, (uint8_t)c };
    buf_put(&m->code, i, 4);
    buf_int(&m->code, v, 4);
}
static inline void op_set(Mod* m, int reg, uint64_t v)
{
    op(m, SEVM_OP_SET, reg, 8, 0, 0, 0);
    buf_int(&m->code, v, 8);
}
static inline void op_mem(Mod* m, int o, int dtype, int ptr, int reg, int offset)
{
    uint8_t i[4] = { (uint8_t)o, (uint8_t)dtype, (uint8_t)ptr, (uint8_t)reg };
    buf_put(&m->code, i, 4);
    buf_int(&m->code, (uint64_t)(int64_t)offset, 2);
    buf_int(&m->code, 0, 2);
}
static inline void op_sys(Mod* m, int argc, int ret, int ns, int fn)
{
    uint8_t i[4] = { SEVM_OP_SYSCALL, (uint8_t)argc, (uint8_t)ret, 0 };
    buf_put(&m->code, i, 4);
    buf_int(&m->code, (uint64_t)ns, 2);
    buf_int(&m->code, (uint64_t)fn, 2);
}
static inline void op_syst(Mod* m, int dst, int ns, int fn)
{
    op_sys(m, dst, 0, ns, fn);
    m->code.p[m->code.n - 8] = SEVM_OP_SYSCALLT;
}
static inline void op_ret(Mod* m, int reg) { op(m, SEVM_OP_RET, reg, 0, 0, 0, 0); }

static inline SEVM_Status mod_load(SEVM* vm, Mod* m, SEVMModule** out)
{
    Buf b = mod_build(m);
    SEVM_Status s = SEVM_LoadModule(vm, b.p, b.n, out);
    buf_free(&b);
    return s;
}

/* Reads a tests/vectors/ *.hex file. */
static inline Buf read_hex(const char* path)
{
    Buf b = { 0 };
    char line[1024];
    FILE* f = fopen(path, "r");
    if (!f) {
        fprintf(stderr, "cannot open %s\n", path);
        abort();
    }
    while (fgets(line, sizeof line, f)) {
        char* s = line;
        line[strcspn(line, "#\r\n")] = 0;
        for (;;) {
            char* end;
            unsigned long v = strtoul(s, &end, 16);
            if (end == s)
                break;
            buf_int(&b, v, 1);
            s = end;
        }
    }
    fclose(f);
    return b;
}
#endif
