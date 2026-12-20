/* libFuzzer target, also built as a corpus replay test for every compiler.
 * An input that starts with "SEVM" is loaded as a module. Any other input is
 * the code section of a module with a few symbols. Both are then executed. */
#include "sevm_build.h"

int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size);

/* Real allocations, but with a limit, so that a guest ALLOC of 4 GiB fails
 * instead of stopping the fuzzer. */
static size_t used;
enum { LIMIT = 64 << 20, HEADER = 16 };
static void* limited_alloc(void* user, size_t n)
{
    uint8_t* p;
    (void)user;
    if (n > LIMIT || used > LIMIT - n)
        return NULL;
    p = (uint8_t*)malloc(n + HEADER);
    if (!p)
        return NULL;
    used += n;
    memcpy(p, &n, sizeof n);
    return p + HEADER;
}
static void limited_free(void* user, void* p)
{
    size_t n;
    (void)user;
    memcpy(&n, (uint8_t*)p - HEADER, sizeof n);
    used -= n;
    free((uint8_t*)p - HEADER);
}

static SEVM_Status host_nested(SEVMCpu* cpu, uint16_t ns, uint16_t fn, const uint64_t* args,
                               uint8_t argc, uint64_t* ret, void* user)
{
    (void)ns; (void)fn; (void)user;
    if (argc == 0)
        return SEVM_YIELDED;
    return SEVM_CallNested(cpu, args[0], args, argc, ret);
}

static void run(SEVM* vm, uint64_t function)
{
    SEVMCpu* cpu;
    char trace[128];
    int i;
    if (SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        return;
    SEVM_SetRegValue_uint64(cpu, 0, 3);
    if (SEVM_BeginCall(cpu, function) == SEVM_OK)
        for (i = 0; i < 4; i++)
            if (SEVM_Run(cpu, 2000) > SEVM_HALTED)
                break;
    SEVM_GetStackTrace(cpu, trace, sizeof trace);
}

int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size)
{
    SEVM* vm;
    SEVMModule* module;
    SEVM_Config c;
    uint64_t p;
    Mod m = { 0 };
    Buf file = { 0 };
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.alloc = limited_alloc;
    c.free = limited_free;
    c.max_call_depth = 64;
    if (SEVM_CreateVMEx(&c, &vm) != SEVM_OK)
        return 0;
    SEVM_SetSyscall(vm, 1, 1, host_nested, NULL);
    SEVM_SetSignatureVerifier(vm, NULL, NULL, 1);
    if (size < 4 || memcmp(data, "SEVM", 4) != 0) {
        m.name = "f";
        buf_put(&m.code, data, size & ~(size_t)7);
        if (m.code.n) {
            mod_symbol(&m, "main", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_EXPORT | SEVM_SYM_FLAG_ENTRY,
                       SEVM_NO_INDEX, 0, 0);
            mod_symbol(&m, "second", SEVM_SYM_FUNCTION, 0, SEVM_NO_INDEX, m.code.n / 16 * 8, 0);
        }
        mod_symbol(&m, "g", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX, 2, 3);
        file = mod_build(&m);
        data = file.p;
        size = file.n;
    }
    if (SEVM_LoadModule(vm, data, size, &module) == SEVM_OK) {
        if (SEVM_GetEntryPoint(module, &p) == SEVM_OK)
            run(vm, p);
        run(vm, SEVM_MAKE_PTR(0xFFFFFFFFu, 0));
    }
    SEVM_DestroyVM(vm);
    if (used)
        abort(); /* leak */
    buf_free(&file);
    mod_free(&m);
    return 0;
}

#ifdef SEVM_FUZZ_REPLAY
int main(int argc, char** argv)
{
    int i;
    for (i = 1; i < argc; i++) {
        Buf b = { 0 };
        char chunk[4096];
        size_t n;
        FILE* f = fopen(argv[i], "rb");
        if (!f) {
            fprintf(stderr, "cannot open %s\n", argv[i]);
            return 1;
        }
        while ((n = fread(chunk, 1, sizeof chunk, f)) > 0)
            buf_put(&b, chunk, n);
        fclose(f);
        LLVMFuzzerTestOneInput(b.p, b.n);
        buf_free(&b);
    }
    printf("%d inputs\n", argc - 1);
    return argc < 2;
}
#endif
