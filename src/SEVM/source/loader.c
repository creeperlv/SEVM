#include "internal.h"

#include <stdlib.h>
#include <string.h>

/* ---- Bounded reader ----------------------------------------------------------- */

typedef struct {
    const uint8_t* p;
    size_t left;
    int failed;
} reader;

static const uint8_t* take(reader* r, uint64_t n)
{
    const uint8_t* p = r->p;
    if (r->failed || n > r->left) {
        r->failed = 1;
        return NULL;
    }
    r->p += (size_t)n;
    r->left -= (size_t)n;
    return p;
}
static uint32_t take32(reader* r)
{
    const uint8_t* p = take(r, 4);
    return p ? sevm_rd32(p) : 0;
}
static uint64_t take64(reader* r)
{
    const uint8_t* p = take(r, 8);
    return p ? sevm_rd64(p) : 0;
}

/* ---- Parsing --------------------------------------------------------------------- */

void sevm_module_destroy(SEVMModule* m)
{
    SEVM* vm;
    if (!m)
        return;
    vm = m->vm;
    sevm_free(vm, m->name);
    sevm_free(vm, m->code);
    sevm_free(vm, m->data);
    sevm_free(vm, m->names);
    sevm_free(vm, m->symbols);
    sevm_free(vm, m->relocs);
    sevm_free(vm, m->readonly);
    sevm_free(vm, m);
}

static int range_order(const void* a, const void* b)
{
    const sevm_range *x = (const sevm_range*)a, *y = (const sevm_range*)b;
    return x->start < y->start ? -1 : x->start > y->start;
}

#define BAD(...) return sevm_vm_error(vm, SEVM_ERR_INVALID_BINARY, __VA_ARGS__)
#define NO_MEMORY() return sevm_vm_error(vm, SEVM_ERR_OUT_OF_MEMORY, "out of memory")

static SEVM_Status parse_symbols(SEVMModule* m, const uint8_t* table)
{
    SEVM* vm = m->vm;
    uint32_t i, n = 0;
    m->entry_symbol = SEVM_NO_INDEX;
    for (i = 0; i < m->symbol_count; i++) {
        const uint8_t* e = table + (size_t)i * SEVM_SYMBOL_ENTRY_SIZE;
        sevm_symbol* s = &m->symbols[i];
        uint64_t name = sevm_rd64(e);
        int import;
        s->type = sevm_rd16(e + 8);
        s->flags = sevm_rd16(e + 10);
        s->lib_index = sevm_rd32(e + 12);
        s->offset = sevm_rd64(e + 16);
        s->size = sevm_rd64(e + 24);
        import = (s->flags & SEVM_SYM_FLAG_IMPORT) != 0;
        if (s->type == SEVM_SYM_NONE) {
            s->name = "";
            continue;
        }
        if (name >= m->data_length ||
            !memchr(m->names + name, 0, (size_t)(m->data_length - name)))
            BAD("symbol %u: invalid name offset", (unsigned)i);
        s->name = (const char*)m->names + name;
        switch (s->type) {
        case SEVM_SYM_LIBRARY:
            break;
        case SEVM_SYM_NATIVE:
            if (s->lib_index != SEVM_NO_INDEX && s->lib_index >= m->symbol_count)
                BAD("symbol %u: invalid library index", (unsigned)i);
            break;
        case SEVM_SYM_FUNCTION:
            if (import)
                break;
            if (s->offset >= m->code_length || (s->offset & 7))
                BAD("function '%.100s': invalid offset", s->name);
            if (s->flags & SEVM_SYM_FLAG_ENTRY) {
                if (m->entry_symbol != SEVM_NO_INDEX)
                    BAD("more than one entry point");
                m->entry_symbol = i;
            }
            break;
        case SEVM_SYM_GLOBAL:
            if (import)
                break;
            if (s->offset > m->data_length || s->size > m->data_length - s->offset)
                BAD("global '%.100s': outside the data section", s->name);
            if (s->flags & SEVM_SYM_FLAG_READONLY) {
                if (!s->size)
                    BAD("read-only global '%.100s' has no size", s->name);
                n++;
            }
            break;
        default:
            BAD("symbol %u: unknown type %u", (unsigned)i, (unsigned)s->type);
        }
        if (!import && s->type != SEVM_SYM_NATIVE && s->lib_index != SEVM_NO_INDEX)
            BAD("symbol %u: only imports and natives belong to a library", (unsigned)i);
        if (import && s->type != SEVM_SYM_NATIVE) {
            if (s->lib_index == SEVM_NO_INDEX)
                return sevm_vm_error(vm, SEVM_ERR_UNRESOLVED_SYMBOL,
                                     "'%.100s' was not bound by the linker", s->name);
            if (s->lib_index >= m->symbol_count)
                BAD("symbol %u: invalid library index", (unsigned)i);
        }
    }
    for (i = 0; i < m->symbol_count; i++) {
        const sevm_symbol* s = &m->symbols[i];
        int has_lib = s->type == SEVM_SYM_NATIVE ||
                      ((s->type == SEVM_SYM_FUNCTION || s->type == SEVM_SYM_GLOBAL) &&
                       (s->flags & SEVM_SYM_FLAG_IMPORT));
        if (has_lib && s->lib_index != SEVM_NO_INDEX &&
            m->symbols[s->lib_index].type != SEVM_SYM_LIBRARY)
            BAD("symbol %u: library index does not name a library", (unsigned)i);
    }
    if (n) {
        uint32_t k = 0, out = 0;
        m->readonly = (sevm_range*)sevm_alloc(vm, n * sizeof *m->readonly);
        if (!m->readonly)
            NO_MEMORY();
        for (i = 0; i < m->symbol_count; i++) {
            const sevm_symbol* s = &m->symbols[i];
            if (s->type == SEVM_SYM_GLOBAL && (s->flags & SEVM_SYM_FLAG_READONLY) &&
                !(s->flags & SEVM_SYM_FLAG_IMPORT)) {
                m->readonly[k].start = (uint32_t)s->offset;
                m->readonly[k].end = (uint32_t)(s->offset + s->size);
                k++;
            }
        }
        qsort(m->readonly, n, sizeof *m->readonly, range_order);
        for (k = 1; k < n; k++) { /* merge, so the list can be searched by end too */
            if (m->readonly[k].start <= m->readonly[out].end) {
                if (m->readonly[k].end > m->readonly[out].end)
                    m->readonly[out].end = m->readonly[k].end;
            } else {
                m->readonly[++out] = m->readonly[k];
            }
        }
        m->readonly_count = out + 1;
    }
    return SEVM_OK;
}

static SEVM_Status check_signature(SEVM* vm, reader* r, const uint8_t* bytes)
{
    size_t covered = (size_t)(r->p - bytes);
    uint32_t length = take32(r);
    const uint8_t* signature = take(r, length);
    if (r->failed)
        BAD("truncated signature");
    if (!vm->verifier) {
        if (vm->allow_unverified)
            return SEVM_OK;
        return sevm_vm_error(vm, SEVM_ERR_INVALID_SIGNATURE,
                             "the module is signed, but no signature verifier is installed");
    }
    if (!vm->verifier(vm->verifier_user, bytes, covered, signature, length))
        return sevm_vm_error(vm, SEVM_ERR_INVALID_SIGNATURE, "the signature is not valid");
    return SEVM_OK;
}

static SEVM_Status parse(SEVM* vm, const uint8_t* bytes, size_t length, SEVMModule** out)
{
    reader r;
    SEVMModule* m;
    const uint8_t *magic, *name = NULL, *flag, *code, *data, *symbols, *relocs;
    uint64_t code_length, data_length, count;
    uint32_t i, name_length = 0;
    r.p = bytes;
    r.left = length;
    r.failed = 0;

    magic = take(&r, 4);
    if (!magic || memcmp(magic, "SEVM", 4) != 0)
        BAD("not a SEVM binary");
    i = take32(&r);
    if (!r.failed && i != SEVM_FORMAT_VERSION)
        BAD("unsupported format version %u", (unsigned)i);
    for (i = 0; i < 5; i++) { /* name, author, version, license, url */
        uint32_t n = take32(&r);
        const uint8_t* s = take(&r, n);
        if (i == 0) {
            name = s;
            name_length = n;
        }
    }
    flag = take(&r, 1);
    code_length = take64(&r);
    data_length = take64(&r);
    code = take(&r, code_length);
    data = take(&r, data_length);
    if (r.failed)
        BAD("truncated file");
    if (*flag > 1)
        BAD("invalid signature flag");
    if (code_length > UINT32_MAX || data_length > UINT32_MAX || (code_length & 7))
        BAD("invalid section length");
    if (memchr(name, 0, name_length))
        BAD("invalid module name");

    m = (SEVMModule*)sevm_calloc(vm, sizeof *m);
    if (!m)
        NO_MEMORY();
    m->vm = vm;
    *out = m; /* the caller destroys it on failure */

    count = take64(&r);
    if (count > r.left / SEVM_SYMBOL_ENTRY_SIZE || count >= SEVM_NO_INDEX)
        BAD("invalid symbol count");
    m->symbol_count = (uint32_t)count;
    symbols = take(&r, count * SEVM_SYMBOL_ENTRY_SIZE);
    count = take64(&r);
    if (r.failed || count > r.left / SEVM_RELOC_ENTRY_SIZE || count >= SEVM_NO_INDEX)
        BAD("invalid relocation count");
    m->reloc_count = (uint32_t)count;
    relocs = take(&r, count * SEVM_RELOC_ENTRY_SIZE);
    if (*flag) {
        SEVM_Status s = check_signature(vm, &r, bytes);
        if (s != SEVM_OK)
            return s;
    }
    if (r.left)
        BAD("unexpected data after the end of the module");

    m->code_length = (uint32_t)code_length;
    m->data_length = (uint32_t)data_length;
    m->name = (char*)sevm_alloc(vm, (size_t)name_length + 1);
    m->code = (uint8_t*)sevm_alloc(vm, (size_t)code_length);
    m->data = (uint8_t*)sevm_alloc(vm, (size_t)data_length);
    m->names = (uint8_t*)sevm_alloc(vm, (size_t)data_length);
    m->symbols = (sevm_symbol*)sevm_calloc(vm, (size_t)m->symbol_count * sizeof *m->symbols);
    m->relocs = (uint8_t*)sevm_alloc(vm, (size_t)m->reloc_count * SEVM_RELOC_ENTRY_SIZE);
    if (!m->name || !m->code || !m->data || !m->names || !m->symbols || !m->relocs)
        NO_MEMORY();
    memcpy(m->name, name, name_length);
    m->name[name_length] = 0;
    memcpy(m->code, code, m->code_length);
    memcpy(m->data, data, m->data_length);
    memcpy(m->names, data, m->data_length);
    memcpy(m->relocs, relocs, (size_t)m->reloc_count * SEVM_RELOC_ENTRY_SIZE);
    return parse_symbols(m, symbols);
}

/* ---- Linking ------------------------------------------------------------------------ */

static SEVMModule* find_module(SEVMModule* list, const char* name)
{
    for (; list; list = list->next)
        if (!strcmp(list->name, name))
            return list;
    return NULL;
}

static const sevm_symbol* find_export(const SEVMModule* m, const char* name, uint16_t type)
{
    uint32_t i;
    for (i = 0; i < m->symbol_count; i++) {
        const sevm_symbol* s = &m->symbols[i];
        if ((s->flags & SEVM_SYM_FLAG_EXPORT) && !(s->flags & SEVM_SYM_FLAG_IMPORT) &&
            (type ? s->type == type
                  : s->type == SEVM_SYM_FUNCTION || s->type == SEVM_SYM_GLOBAL) &&
            !strcmp(s->name, name))
            return s;
    }
    return NULL;
}

/* A library that only names natives is not a module. */
static int is_native_library(const SEVMModule* m, uint32_t index)
{
    uint32_t i;
    int native = 0;
    for (i = 0; i < m->symbol_count; i++) {
        const sevm_symbol* s = &m->symbols[i];
        if (s->lib_index != index)
            continue;
        if (s->type == SEVM_SYM_NATIVE)
            native = 1;
        else if ((s->type == SEVM_SYM_FUNCTION || s->type == SEVM_SYM_GLOBAL) &&
                 (s->flags & SEVM_SYM_FLAG_IMPORT))
            return 0;
    }
    return native;
}

static SEVM_Status resolve_symbols(SEVMModule* m, SEVMModule* pending)
{
    SEVM* vm = m->vm;
    uint32_t i;
    for (i = 0; i < m->symbol_count; i++) {
        sevm_symbol* s = &m->symbols[i];
        if (s->type == SEVM_SYM_NATIVE) {
            const char* lib =
                s->lib_index == SEVM_NO_INDEX ? "" : m->symbols[s->lib_index].name;
            const sevm_native* n;
            for (n = vm->natives; n; n = n->next)
                if (!strcmp(n->library, lib) && !strcmp(n->name, s->name))
                    break;
            if (!n)
                return sevm_vm_error(vm, SEVM_ERR_UNRESOLVED_SYMBOL,
                                     "%.80s: native function '%.100s' of '%.80s' not found",
                                     m->name, s->name, lib);
            s->native = n;
        } else if (s->type == SEVM_SYM_FUNCTION || s->type == SEVM_SYM_GLOBAL) {
            const sevm_symbol* def = s;
            s->target = m;
            if (s->flags & SEVM_SYM_FLAG_IMPORT) {
                const char* lib = m->symbols[s->lib_index].name;
                SEVMModule* target = find_module(vm->modules, lib);
                if (!target)
                    target = find_module(pending, lib);
                def = target ? find_export(target, s->name, s->type) : NULL;
                if (!def)
                    return sevm_vm_error(vm, SEVM_ERR_UNRESOLVED_SYMBOL,
                                         "%.80s: '%.80s' does not export '%.100s'", m->name, lib,
                                         s->name);
                s->target = target;
                s->offset = def->offset;
                s->size = def->size;
            }
            s->address = SEVM_MAKE_PTR(s->type == SEVM_SYM_FUNCTION ? s->target->code_slot
                                                                    : s->target->data_slot,
                                       def->offset);
        }
    }
    return SEVM_OK;
}

static SEVM_Status relocate(SEVMModule* m)
{
    SEVM* vm = m->vm;
    uint32_t i;
    for (i = 0; i < m->reloc_count; i++) {
        const uint8_t* e = m->relocs + (size_t)i * SEVM_RELOC_ENTRY_SIZE;
        uint32_t at = sevm_rd32(e), index = sevm_rd32(e + 4), addend = sevm_rd32(e + 8);
        uint64_t value;
        if (m->data_length < 8 || at > m->data_length - 8)
            BAD("relocation %u: outside the data section", (unsigned)i);
        if (index == SEVM_NO_INDEX) {
            value = SEVM_MAKE_PTR(m->data_slot, sevm_rd32(m->data + at) + addend);
        } else {
            if (index >= m->symbol_count || !m->symbols[index].address)
                BAD("relocation %u: invalid symbol", (unsigned)i);
            value = m->symbols[index].address;
            value = SEVM_MAKE_PTR(SEVM_PTR_SLOT(value), SEVM_PTR_OFFSET(value) + addend);
        }
        sevm_wr64(m->data + at, value);
    }
    return SEVM_OK;
}

static SEVM_Status load_dependencies(SEVMModule* m, SEVMModule* pending, SEVMModule** tail)
{
    SEVM* vm = m->vm;
    uint32_t i;
    for (i = 0; i < m->symbol_count; i++) {
        const char* lib = m->symbols[i].name;
        const void* bytes = NULL;
        size_t length = 0;
        SEVM_ReleaseModuleFunc release = NULL;
        SEVM_Status s;
        if (m->symbols[i].type != SEVM_SYM_LIBRARY || find_module(vm->modules, lib) ||
            find_module(pending, lib) || is_native_library(m, i))
            continue;
        s = vm->resolver ? vm->resolver(vm->resolver_user, lib, &bytes, &length, &release)
                         : SEVM_ERR_UNRESOLVED_SYMBOL;
        if (s != SEVM_OK || !bytes)
            return sevm_vm_error(vm, SEVM_ERR_UNRESOLVED_SYMBOL,
                                 "%.80s: module '%.100s' not found", m->name, lib);
        s = parse(vm, (const uint8_t*)bytes, length, &(*tail)->next);
        if (release)
            release(vm->resolver_user, bytes, length);
        if (s != SEVM_OK)
            return s;
        *tail = (*tail)->next;
        if (strcmp((*tail)->name, lib) != 0)
            BAD("module '%.100s' calls itself '%.100s'", lib, (*tail)->name);
    }
    return SEVM_OK;
}

SEVM_Status SEVM_LoadModule(SEVM* vm, const void* bytes, size_t length, SEVMModule** out)
{
    SEVMModule *first = NULL, *tail, *m;
    uint32_t old_floor;
    SEVM_Status s;
    if (out)
        *out = NULL;
    if (!vm || !bytes)
        return SEVM_ERR_INVALID_ARGUMENT;
    vm->error[0] = 0;
    old_floor = vm->module_slot_floor;

    s = parse(vm, (const uint8_t*)bytes, length, &first);
    if (s != SEVM_OK)
        goto failed;
    if (find_module(vm->modules, first->name)) {
        s = sevm_vm_error(vm, SEVM_ERR_INVALID_ARGUMENT, "module '%.100s' is already loaded",
                          first->name);
        goto failed;
    }
    tail = first;
    for (m = first; m; m = m->next) { /* the list grows while dependencies are found */
        s = load_dependencies(m, first, &tail);
        if (s != SEVM_OK)
            goto failed;
    }
    for (m = first; m; m = m->next) {
        uint32_t floor = vm->module_slot_floor;
        uint32_t code_slot = floor == UINT32_MAX ? UINT32_MAX : floor - 1;
        sevm_lock(vm);
        if (code_slot - 1 <= vm->next_slot) {
            sevm_unlock(vm);
            s = sevm_vm_error(vm, SEVM_ERR_OUT_OF_MEMORY, "out of memory slots");
            goto failed;
        }
        vm->module_slot_floor = code_slot - 1;
        sevm_unlock(vm);
        s = sevm_publish(vm, code_slot, SEVM_KIND_CODE, m->code, m->code_length, m, NULL);
        if (s == SEVM_OK) {
            m->code_slot = code_slot;
            s = sevm_publish(vm, code_slot - 1, SEVM_KIND_DATA, m->data, m->data_length, m, NULL);
            if (s == SEVM_OK)
                m->data_slot = code_slot - 1;
        }
        if (s != SEVM_OK) {
            sevm_vm_error(vm, s, "out of memory");
            goto failed;
        }
    }
    for (m = first; m; m = m->next) {
        s = resolve_symbols(m, first);
        if (s != SEVM_OK)
            goto failed;
    }
    for (m = first; m; m = m->next) {
        s = relocate(m);
        if (s != SEVM_OK)
            goto failed;
    }
    sevm_lock(vm);
    if (vm->modules_tail)
        vm->modules_tail->next = first;
    else
        vm->modules = first;
    vm->modules_tail = tail;
    sevm_unlock(vm);
    if (out)
        *out = first;
    return SEVM_OK;

failed:
    while (first) {
        m = first->next;
        if (first->code_slot)
            sevm_withdraw_now(vm, first->code_slot);
        if (first->data_slot)
            sevm_withdraw_now(vm, first->data_slot);
        sevm_module_destroy(first);
        first = m;
    }
    sevm_lock(vm);
    vm->module_slot_floor = old_floor;
    sevm_unlock(vm);
    return s;
}

/* ---- Queries ------------------------------------------------------------------------- */

const char* SEVM_GetModuleName(const SEVMModule* module)
{
    return module ? module->name : "";
}

SEVM_Status SEVM_GetEntryPoint(const SEVMModule* module, uint64_t* out_ptr)
{
    *out_ptr = 0;
    if (!module || module->entry_symbol == SEVM_NO_INDEX)
        return SEVM_ERR_UNRESOLVED_SYMBOL;
    *out_ptr = module->symbols[module->entry_symbol].address;
    return SEVM_OK;
}

SEVM_Status SEVM_FindSymbol(SEVM* vm, const char* name, uint64_t* out_ptr)
{
    const char* bang;
    const SEVMModule* m;
    const sevm_symbol* s = NULL;
    *out_ptr = 0;
    if (!vm || !name)
        return SEVM_ERR_INVALID_ARGUMENT;
    bang = strchr(name, '!');
    sevm_lock(vm);
    for (m = vm->modules; m && !s; m = m->next) {
        if (bang) {
            size_t n = (size_t)(bang - name);
            if (strlen(m->name) != n || memcmp(m->name, name, n) != 0)
                continue;
            s = find_export(m, bang + 1, 0);
        } else {
            s = find_export(m, name, 0);
        }
    }
    sevm_unlock(vm);
    if (!s)
        return SEVM_ERR_UNRESOLVED_SYMBOL;
    *out_ptr = s->address;
    return SEVM_OK;
}
