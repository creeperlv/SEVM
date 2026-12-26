/* `lock` and tasks of C# with emulated threads, and in a host without threads. */
#include "sevm.h"
#include "sevm_test.h"
#include <stdlib.h>

static const char *failing, *ignoring; /* the module, translated with both settings */
static const char* tasks;

static int collected; /* the modules were translated with --gc */

static int64_t now;
static int64_t clock_of_test(void* user) { (void)user; return now += 1000; }
static void sleep_of_test(void* user, int64_t ns) { (void)user; now += ns; }

/* core.panic, which gives a host the text of an exception */
static char message[512];
static SEVM_Status panic(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                         uint64_t* ret, void* user)
{
    uint32_t length = (uint32_t)args[1];
    (void)ns; (void)fn; (void)argc; (void)ret; (void)user;
    if (length >= sizeof message)
        length = sizeof message - 1;
    CHECK_EQ(SEVM_GetMemValuePtrWrite(c, args[0], length, (uint8_t*)message), SEVM_OK);
    message[length] = 0;
    return SEVM_Trap(c, SEVM_ERR_TRAP, message);
}

static SEVMCpu* open_module(SEVM** vm, const char* path, uint32_t slice)
{
    SEVMCpu* cpu = NULL;
    SEVMModule* module;
    FILE* f = fopen(path, "rb");
    char* bytes;
    long length;
    if (f == NULL) {
        fprintf(stderr, "cannot open %s\n", path);
        exit(2);
    }
    fseek(f, 0, SEEK_END);
    length = ftell(f);
    rewind(f);
    bytes = malloc((size_t)length);
    CHECK_EQ(fread(bytes, 1, (size_t)length, f), length);
    fclose(f);
    CHECK_EQ(SEVM_CreateVM(vm), SEVM_OK);
    if (collected)
        CHECK_EQ(SEVM_EnableGC(*vm), SEVM_OK);
    if (slice) {
        SEVM_ThreadConfig config;
        memset(&config, 0, sizeof config);
        config.struct_size = sizeof config;
        config.slice = slice;
        config.clock = clock_of_test;
        config.sleep = sleep_of_test;
        CHECK_EQ(SEVM_EnableEmulatedThreads(*vm, &config), SEVM_OK);
    }
    CHECK_EQ(SEVM_SetSyscall(*vm, 1, 2, panic, NULL), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(*vm, bytes, (size_t)length, &module), SEVM_OK);
    free(bytes);
    CHECK_EQ(SEVM_PrepareCall(*vm, &cpu), SEVM_OK);
    return cpu;
}

static void emulated_threads(void)
{
    static const uint32_t slices[] = { 7, 50, 1000 };
    int i;
    for (i = 0; i < 3; i++) {
        SEVM* vm;
        SEVMCpu* cpu = open_module(&vm, i == 1 ? ignoring : failing, slices[i]);
        SEVM_SetRegValue_int32(cpu, 0, 1);
        CHECK_EQ(SEVM_Call(cpu, "count"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 2000);
        SEVM_SetRegValue_int32(cpu, 0, 0); /* The test needs the lock: without it, additions get lost. */
        CHECK_EQ(SEVM_Call(cpu, "count"), SEVM_OK);
        CHECK(SEVM_GetRegValue_int32(cpu, 0) < 2000);
        CHECK_EQ(SEVM_Call(cpu, "all"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 0);
        SEVM_DestroyVM_CPU(cpu);
        SEVM_DestroyVM(vm);
    }
}

/* These hosts have no clock for the guest. With emulated threads, waiting for a time still works. */
static void tasks_everywhere(void)
{
    static const uint32_t slices[] = { 0, 13, 1000 };
    int i;
    for (i = 0; i < 3; i++) {
        SEVM* vm;
        SEVMCpu* cpu = open_module(&vm, tasks, slices[i]);
        SEVM_SetRegValue_int32(cpu, 0, slices[i] != 0);
        CHECK_EQ(SEVM_Call(cpu, "tasks"), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 0);
        if (slices[i] == 0) {
            SEVM_SetRegValue_int32(cpu, 0, 1);
            CHECK_EQ(SEVM_Call(cpu, "tasks"), SEVM_ERR_TRAP);
            CHECK(strstr(SEVM_GetLastErrorCPU(cpu), "This host cannot wait for a time.") != NULL);
        }
        SEVM_DestroyVM_CPU(cpu);
        SEVM_DestroyVM(vm);
    }
}

static void without_threads(void)
{
    SEVM* vm;
    SEVMCpu* cpu = open_module(&vm, failing, 0);
    CHECK_EQ(SEVM_Call(cpu, "alone"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(cpu), "NotSupportedException") != NULL);
    CHECK(strstr(SEVM_GetLastErrorCPU(cpu), "--lock-without-threads ignore") != NULL);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
    cpu = open_module(&vm, ignoring, 0);
    CHECK_EQ(SEVM_Call(cpu, "alone"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 1);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
}

int main(int argc, char** argv)
{
    if (argc < 4 || argc > 5)
        return 2;
    failing = argv[1];
    ignoring = argv[2];
    tasks = argv[3];
    collected = argc == 5;
    RUN(emulated_threads);
    RUN(without_threads);
    RUN(tasks_everywhere);
    return TEST_RESULT();
}
