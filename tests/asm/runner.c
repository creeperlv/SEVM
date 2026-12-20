/* Runs the entry point of a module: sevm_conformance <file> exit <n> | trap <status> */
#include "sevm_build.h"

int main(int argc, char** argv)
{
    Buf b = { 0 };
    char chunk[4096];
    size_t n;
    SEVM* vm;
    SEVMCpu* cpu;
    SEVMModule* module;
    uint64_t entry;
    SEVM_Status s;
    FILE* f;
    if (argc != 4 || !(f = fopen(argv[1], "rb")))
        return 2;
    while ((n = fread(chunk, 1, sizeof chunk, f)) > 0)
        buf_put(&b, chunk, n);
    fclose(f);
    if (SEVM_CreateVM(&vm) != SEVM_OK)
        return 2;
    s = SEVM_LoadModule(vm, b.p, b.n, &module);
    if (s != SEVM_OK) {
        printf("load: %s: %s\n", SEVM_StatusName(s), SEVM_GetLastError(vm));
        return 2;
    }
    if (SEVM_GetEntryPoint(module, &entry) != SEVM_OK || SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        return 2;
    s = SEVM_CallPtr(cpu, entry);
    if (s == SEVM_OK) {
        long long code = (long long)SEVM_GetExitCode(cpu);
        printf("exit %lld\n", code);
        n = !strcmp(argv[2], "exit") && code == strtoll(argv[3], NULL, 10);
    } else {
        char trace[1024];
        SEVM_GetStackTrace(cpu, trace, sizeof trace);
        printf("trap %s: %s\n%s", SEVM_StatusName(s), SEVM_GetLastErrorCPU(cpu), trace);
        n = !strcmp(argv[2], "trap") && !strcmp(argv[3], SEVM_StatusName(s));
    }
    SEVM_DestroyVM(vm);
    buf_free(&b);
    return n ? 0 : 1;
}
