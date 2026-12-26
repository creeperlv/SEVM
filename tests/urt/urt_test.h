/* Runs the real sevm-urt in this process. SYS("io.write", a, b, c) executes a
 * guest function with that SYSCALL instruction and returns its result. */
#ifndef URT_TEST_H
#define URT_TEST_H
#include "sevm_build.h"
#include "sevm_test.h"
#include "urt.h"

#ifdef __GNUC__ /* SYS() takes signed and unsigned values alike */
#pragma GCC diagnostic ignored "-Wsign-conversion"
#elif defined(_MSC_VER)
#pragma warning(disable : 4245 4334)
#endif

static urt U;
static SEVMCpu* C;
static uint32_t offsets[256];
static const urt_syscall* calls[256];
static int argcs[256];
static int call_count;
static void (*extra_code)(Mod* m); /* more guest functions of a test */
static uint64_t code_base;

static void start_urt(void)
{
    const urt_syscall* tables[] = { urt_core_calls, urt_io_calls, urt_fs_calls, urt_process_calls, urt_time_calls,
                                    urt_thread_calls, urt_atomic_calls, urt_net_calls, urt_info_calls, urt_ffi_calls,
                                    urt_tls_calls };
    static const char* const args[] = { "one", "zw\xC3\xB6" };
    Mod m = { 0 };
    size_t i;
    int e;
    U.args = args;
    U.arg_count = 2;
    m.name = "calls";
    mod_func(&m, "base");
    for (i = 0; i < sizeof tables / sizeof tables[0]; i++) {
        const urt_syscall* s;
        for (s = tables[i]; s->name; s++) {
            int any = s->argc == URT_ANY_ARGC, n;
            for (n = any ? 0 : s->argc; n <= (any ? 16 : s->argc); n++) {
                calls[call_count] = s;
                argcs[call_count] = n;
                offsets[call_count++] = (uint32_t)m.code.n;
                op_sys(&m, (uint8_t)n, 0, s->ns, s->fn);
                op_ret(&m, 0);
            }
        }
    }
    if (extra_code)
        extra_code(&m);
    U.options.allow_ffi = 1;
    if (!urt_init(&U) || mod_load(U.vm, &m, NULL) != SEVM_OK || SEVM_PrepareCall(U.vm, &C) != SEVM_OK ||
        !(U.main_thread = urt_thread_new(&U, C, &e)) || SEVM_FindSymbol(U.vm, "base", &code_base) != SEVM_OK)
        abort();
    U.options.stack_size = 65536;
    mod_free(&m);
}

static void stop_urt(void)
{
    urt_free(&U);
}

static int64_t sys_call(const char* name, int n, const uint64_t* a)
{
    int i, k;
    for (i = 0; i < call_count && (strcmp(calls[i]->name, name) || argcs[i] != n);)
        i++;
    if (i == call_count) {
        fprintf(stderr, "wrong call of %s\n", name);
        abort();
    }
    for (k = 0; k < n; k++)
        SEVM_SetRegValue_uint64(C, (uint8_t)k, a[k]);
    if (SEVM_CallPtr(C, code_base + offsets[i]) != SEVM_OK)
        abort();
    return SEVM_GetExitCode(C);
}
#define ARGS(...) (const uint64_t[]){ 0, __VA_ARGS__ }
#define SYS0(name) sys_call(name, 0, NULL)
#define SYS(name, ...) sys_call(name, (int)(sizeof(ARGS(__VA_ARGS__)) / 8) - 1, ARGS(__VA_ARGS__) + 1)

/* Guest memory. Blocks live until the program ends. */
static uint64_t mem(uint32_t n)
{
    uint64_t p = SEVM_AllocMem(C, n);
    if (!p)
        abort();
    return p;
}
static uint64_t bytes(const void* p, size_t n)
{
    uint64_t g = mem((uint32_t)n + 1);
    if (n && SEVM_WriteMemValuePtr(C, g, p, (uint32_t)n) != SEVM_OK)
        abort();
    return g;
}
/* Two arguments: pointer and length. */
#define S(text) bytes(text, strlen(text)), strlen(text)
/* Copies guest memory to a NUL-terminated buffer, which the next call reuses. */
static const char* host(uint64_t p, int64_t n)
{
    static char b[70000];
    if (n < 0 || n >= (int64_t)sizeof b || (n && SEVM_GetMemValuePtrWrite(C, p, (uint32_t)n, (uint8_t*)b) != SEVM_OK))
        return "(invalid)";
    b[n] = 0;
    return b;
}
#define I32(p) SEVM_GetMemValue_int32(C, p)
#define I64(p) SEVM_GetMemValue_int64(C, p)
#endif
