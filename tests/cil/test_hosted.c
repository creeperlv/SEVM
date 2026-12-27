/* Runs functions that C# exports, as a host of its own. */
#include "sevm.h"
#include "sevm_test.h"
#include <stdio.h>
#include <stdlib.h>

static SEVM* vm;
static SEVMCpu* cpu;
static int void_calls;
static int collected; /* the program was translated with --gc */

static uint64_t argument(SEVMCpu* c, const uint64_t* args, int i, int total)
{
    if (total <= 16 || i < 15)
        return args[i];
    return SEVM_GetMemValue_uint64(c, args[15] + (uint64_t)(i - 15) * 8u);
}

static SEVM_Status sum17(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                         uint64_t* ret, void* user)
{
    int64_t sum = 0;
    int i;
    (void)ns; (void)fn; (void)user;
    CHECK_EQ(argc, 16);
    CHECK_EQ(SEVM_GetMemSize(c, args[15]), 16);
    for (i = 0; i < 17; i++)
        sum += (int64_t)argument(c, args, i, 17);
    *ret = (uint64_t)sum;
    return SEVM_OK;
}

static SEVM_Status sum30(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                         uint64_t* ret, void* user)
{
    double sum = 0;
    int i;
    (void)ns; (void)fn; (void)user;
    CHECK_EQ(argc, 16);
    for (i = 0; i < 30; i++) {
        uint64_t v = argument(c, args, i, 30);
        uint32_t low = (uint32_t)v;
        double d;
        float f;
        switch (i % 10) {
        case 8: memcpy(&f, &low, 4); d = (double)f; break;
        case 9: memcpy(&d, &v, 8); break;
        case 7: d = (double)v; break;
        default: d = (double)(int64_t)v; break; /* registers are extended to 64 bits */
        }
        sum += d;
    }
    memcpy(ret, &sum, 8);
    return SEVM_OK;
}

static SEVM_Status fill(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                        uint64_t* ret, void* user)
{
    uint32_t i, length = SEVM_GetMemValue_uint32(c, args[0]);
    (void)ns; (void)fn; (void)user;
    CHECK_EQ(argc, 3);
    CHECK_EQ(length, 3);
    for (i = 0; i < length; i++)
        CHECK_EQ(SEVM_SetMemValue_int32(c, args[0] + 4 + i * 4, (int32_t)(100 + i)), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_int64(c, args[1], SEVM_GetMemValue_int64(c, args[1]) + 1), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_uint64(c, args[2], 0), SEVM_OK);
    *ret = (uint64_t)(int64_t)-22;
    return SEVM_OK;
}

static SEVM_Status nothing(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                           uint64_t* ret, void* user)
{
    (void)c; (void)ns; (void)args; (void)user;
    if (fn == 5) {
        void_calls++;
        CHECK_EQ(argc, 3);
        CHECK_EQ(args[0], 1);
        CHECK_EQ(args[1], 0x1234);
        CHECK_EQ(args[2], 0);
    } else {
        CHECK_EQ(argc, 0);
        *ret = (uint64_t)(int64_t)-1;
    }
    return SEVM_OK;
}

static SEVM_Status call(const char* name)
{
    SEVM_Status s = SEVM_Call(cpu, name);
    if (s != SEVM_OK)
        fprintf(stderr, "%s: %s\n", name, SEVM_GetLastErrorCPU(cpu));
    CHECK_EQ(s, SEVM_OK);
    return s;
}

static int64_t call1(const char* name, int32_t a)
{
    SEVM_SetRegValue_int32(cpu, 0, a);
    call(name);
    return SEVM_GetRegValue_int32(cpu, 0);
}

static void exports(void)
{
    uint64_t ptr, text;
    SEVM_SetRegValue_int32(cpu, 0, 40);
    SEVM_SetRegValue_int32(cpu, 1, -2);
    call("add");
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 38);
    CHECK_EQ(SEVM_FindSymbol(vm, "counter", &ptr), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValue_int32(cpu, ptr), 5);
    CHECK_EQ(call1("increment", 0), 12);
    CHECK_EQ(call1("increment", 0), 19); /* the static constructor ran once */
    CHECK_EQ(SEVM_GetMemValue_int32(cpu, ptr), 19);
    CHECK_EQ(SEVM_SetMemValue_int32(cpu, ptr, 41), SEVM_OK);
    call("text");
    text = SEVM_GetRegValue_uint64(cpu, 0);
    CHECK_EQ(SEVM_GetMemValue_uint32(cpu, text), 7);
    CHECK_STR((const char*)SEVM_GetMemValuePtr(cpu, text + 4), "host 41");
    SEVM_SetRegValue_int8(cpu, 0, 100);
    SEVM_SetRegValue_uint8(cpu, 1, 200);
    call("small");
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 44);
    SEVM_SetRegValue_float(cpu, 0, 1.5f);
    SEVM_SetRegValue_uint64(cpu, 1, text);
    call("Hosted::Mangled(single,string)");
    CHECK(SEVM_GetRegValue_float(cpu, 0) > 10.4f && SEVM_GetRegValue_float(cpu, 0) < 10.6f);
}

static void read_only(void)
{
    uint64_t ptr;
    CHECK_EQ(SEVM_FindSymbol(vm, "Hosted::Limit", &ptr), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValue_int64(cpu, ptr), (int64_t)1 << 40);
    CHECK_EQ(SEVM_SetMemValue_int64(cpu, ptr, 1), SEVM_ERR_READONLY_WRITE);
    CHECK_EQ(call1("constants", 0), 902); /* 9 * 100 + 5 - 3 */
}

static void many_arguments(void)
{
    uint64_t overflow = SEVM_AllocMem(cpu, 16);
    int i;
    for (i = 0; i < 15; i++)
        SEVM_SetRegValue_int32(cpu, (uint8_t)i, i + 1);
    CHECK_EQ(SEVM_SetMemValue_int8(cpu, overflow, -2), SEVM_OK); /* the upper bytes stay 0 */
    CHECK_EQ(SEVM_SetMemValue_double(cpu, overflow + 8, 1.5), SEVM_OK);
    SEVM_SetRegValue_uint64(cpu, 15, overflow);
    call("seventeen");
    CHECK_EQ(SEVM_GetRegValue_int64(cpu, 0), 105 + 1500 - 2000 + 15000);
    CHECK_EQ(SEVM_FreeMem(cpu, overflow), SEVM_OK);
}

/* Result storage, pointer to the argument, then the others. */
static void structs(void)
{
    uint64_t in = SEVM_AllocMem(cpu, 32), out = SEVM_AllocMem(cpu, 32);
    CHECK_EQ(SEVM_SetMemValue_uint8(cpu, in, 9), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_double(cpu, in + 16, 1.25), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_int16(cpu, in + 24, -5), SEVM_OK);
    SEVM_SetRegValue_uint64(cpu, 0, out);
    SEVM_SetRegValue_uint64(cpu, 1, in);
    SEVM_SetRegValue_int32(cpu, 2, 3);
    call("outer");
    CHECK_EQ(SEVM_GetMemValue_uint8(cpu, out), 9);
    CHECK(SEVM_GetMemValue_double(cpu, out + 16) > 2.49 && SEVM_GetMemValue_double(cpu, out + 16) < 2.51);
    CHECK_EQ(SEVM_GetMemValue_int16(cpu, out + 24), -2);
    SEVM_FreeMem(cpu, in);
    SEVM_FreeMem(cpu, out);
}

static void layout(void) { CHECK_EQ(call1("layout", 0), 0); }

/* Blocks in use. With the collector, only those that something still refers to. */
static uint32_t blocks(void)
{
    if (collected)
        CHECK_EQ(SEVM_CollectGarbage(cpu), SEVM_OK);
    return SEVM_GetMemSlotCount(cpu);
}

static void leaks(void)
{
    static const struct { const char* name; int32_t way; int64_t result; uint32_t left; } calls[] = {
        { "leak_address", 0, 1, 0 }, { "leak_address", 1, 8, 0 }, { "leak_address", 2, 113, 0 },
        { "leak_struct", 4, 5, 0 }, { "leak_arguments", 3, 6, 0 }, { "leak_free", 5, 6, 1 },
    };
    size_t i;
    for (i = 0; i < sizeof calls / sizeof *calls; i++) {
        uint32_t before = blocks();
        CHECK_EQ(call1(calls[i].name, calls[i].way), calls[i].result);
        CHECK_EQ(blocks() - before, collected ? 0 : calls[i].left);
    }
}

static void syscalls(void)
{
    uint32_t before = blocks();
    CHECK_EQ(call1("exists", 0), 1);
    CHECK_EQ(call1("syscalls", 1), 0);
    CHECK_EQ(void_calls, 1);
    CHECK_EQ(blocks() - before, collected ? 0 : 2); /* the arrays */
}

/* A host can provide core.panic to get the messages of SevmCore. */
static SEVM_Status panic(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                         uint64_t* ret, void* user)
{
    char text[128];
    uint32_t length = args[1] < sizeof text ? (uint32_t)args[1] : (uint32_t)sizeof text - 1;
    (void)ns; (void)fn; (void)argc; (void)ret; (void)user;
    if (SEVM_GetMemValuePtrWrite(c, args[0], length, (uint8_t*)text) != SEVM_OK)
        length = 0;
    text[length] = 0;
    return SEVM_Trap(c, SEVM_ERR_TRAP, text);
}

/* Without sevm-urt, SevmCore works, and its errors still end the call. */
static void core(const void* bytes, size_t length, int with_panic, int stripped)
{
    SEVM* v;
    SEVMCpu* c;
    char trace[512];
    uint64_t text;
    int safe;
    CHECK_EQ(SEVM_CreateVM(&v), SEVM_OK);
    if (collected)
        CHECK_EQ(SEVM_EnableGC(v), SEVM_OK);
    if (with_panic)
        CHECK_EQ(SEVM_SetSyscall(v, 1, 2, panic, NULL), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(v, bytes, length, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(v, &c), SEVM_OK);
    CHECK_EQ(SEVM_Call(c, "core"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(c, 0), 0);
    SEVM_SetRegValue_int32(c, 0, 3);
    CHECK_EQ(SEVM_Call(c, "element"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(c), with_panic ? "System.IndexOutOfRangeException" : "unknown syscall 0x0001:0x0002") != NULL);
    SEVM_GetStackTrace(c, trace, sizeof trace);
    CHECK(strstr(trace, stripped ? "at " : "System.SevmRuntime::IndexOutOfRange") != NULL);
    SEVM_SetRegValue_int32(c, 0, 2);
    CHECK_EQ(SEVM_Call(c, "element"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(c, 0), 9);
    /* An exception of the library, with a text that is no number */
    CHECK_EQ(SEVM_Call(c, "text"), SEVM_OK);
    text = SEVM_GetRegValue_uint64(c, 0);
    for (safe = 0; safe < 2; safe++) {
        SEVM_SetRegValue_uint64(c, 0, text);
        SEVM_SetRegValue_int32(c, 1, safe);
        CHECK_EQ(SEVM_Call(c, "parse"), safe ? SEVM_OK : SEVM_ERR_TRAP);
        if (safe)
            CHECK_EQ(SEVM_GetRegValue_int32(c, 0), -1);
        else if (with_panic)
            CHECK_STR(SEVM_GetLastErrorCPU(c), "Unhandled exception. System.FormatException: The input string 'host 5' was not in a correct format.");
    }
    SEVM_DestroyVM_CPU(c);
    SEVM_DestroyVM(v);
}

/* The guest can catch the end of its memory, if there is some left for the exception. */
static void exhaust(const void* bytes, size_t length)
{
    SEVM* v;
    SEVMCpu* c;
    SEVM_Config config = {0};
    config.struct_size = sizeof config;
    config.memory_limit = 1 << 20;
    CHECK_EQ(SEVM_CreateVMEx(&config, &v), SEVM_OK);
    if (collected)
        CHECK_EQ(SEVM_EnableGC(v), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(v, 1, 2, panic, NULL), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(v, bytes, length, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(v, &c), SEVM_OK);
    SEVM_SetRegValue_int32(c, 0, 2000);
    CHECK_EQ(SEVM_Call(c, "exhaust"), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(c, 0), 2000);
    SEVM_SetRegValue_int32(c, 0, 0);
    CHECK_EQ(SEVM_Call(c, "exhaust"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(c), "Unhandled exception. System.OutOfMemoryException: Insufficient memory") != NULL);
    CHECK_STR(SEVM_GetUncaughtType(c), "System.OutOfMemoryException");
    CHECK_STR(SEVM_GetUncaughtMessage(c), "Insufficient memory to continue the execution of the program.");
    SEVM_DestroyVM_CPU(c);
    SEVM_DestroyVM(v);
}

/* A program that needs the collector says so if the host has none. */
static void refused(const void* bytes, size_t length)
{
    SEVM* v;
    SEVMCpu* c;
    CHECK_EQ(SEVM_CreateVM(&v), SEVM_OK);
    CHECK_EQ(SEVM_SetSyscall(v, 1, 2, panic, NULL), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(v, bytes, length, NULL), SEVM_OK);
    CHECK_EQ(SEVM_PrepareCall(v, &c), SEVM_OK);
    CHECK_EQ(SEVM_Call(c, "core"), SEVM_ERR_TRAP);
    CHECK(strstr(SEVM_GetLastErrorCPU(c), "System.NotSupportedException") != NULL);
    SEVM_DestroyVM_CPU(c);
    SEVM_DestroyVM(v);
}

static SEVM_Status give_item(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                             uint64_t* ret, void* user)
{
    char text[32];
    (void)ns; (void)fn; (void)argc; (void)ret; (void)user;
    if (args[0] < 3)
        return SEVM_OK;
    sprintf(text, "no item %d", (int)args[0]);
    return SEVM_Throw(c, args[0] == 4 ? "System.ArgumentException" : "Game.BadItem", text);
}

static SEVM_Status give(int id, int way)
{
    SEVM_SetRegValue_int32(cpu, 0, id);
    SEVM_SetRegValue_int32(cpu, 1, way);
    return SEVM_Call(cpu, "give");
}

/* SEVM_Throw, and the exceptions that nothing catches */
static void exceptions(void)
{
    int way;
    CHECK_EQ(give(1, 1), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 0);
    for (way = 1; way <= 2; way++) {
        CHECK_EQ(give(3, way), SEVM_OK);
        CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), way);
    }
    CHECK_EQ(give(4, 2), SEVM_OK);
    CHECK_EQ(SEVM_GetRegValue_int32(cpu, 0), 2);
    CHECK(SEVM_GetUncaughtType(cpu) == NULL);
    CHECK_EQ(give(3, 0), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "unknown syscall 0x0001:0x0002"); /* no panic, but the exception is known */
    CHECK_STR(SEVM_GetUncaughtType(cpu), "Game.BadItem");
    CHECK_STR(SEVM_GetUncaughtMessage(cpu), "no item 3");
    CHECK_EQ(SEVM_Call(cpu, "lost"), SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetUncaughtType(cpu), "Hosted+LostException");
    CHECK_STR(SEVM_GetUncaughtMessage(cpu), "own text");
}

static SEVM_Status yield(SEVMCpu* c, uint16_t ns, uint16_t fn, const uint64_t* args, uint8_t argc,
                         uint64_t* ret, void* user)
{
    (void)c; (void)ns; (void)fn; (void)args; (void)argc; (void)ret; (void)user;
    return SEVM_YIELDED;
}

/* Other CPUs wait in the middle of a function, while this one creates and releases objects. */
static void coroutines(void)
{
    SEVMCpu* c[3];
    char expected[8];
    const char* text;
    int i, round;
    for (i = 0; i < 3; i++) {
        CHECK_EQ(SEVM_PrepareCall(vm, &c[i]), SEVM_OK);
        SEVM_SetRegValue_int32(c[i], 0, i + 5);
        CHECK_EQ(SEVM_CallCoroutine(c[i], "yielding"), SEVM_YIELDED);
    }
    for (round = 0; round < 2; round++) {
        for (i = 0; i < 1000; i++)
            call("text");
        blocks();
        for (i = 0; i < 3; i++) {
            CHECK_EQ(SEVM_Run(c[i], 0), round == 0 ? SEVM_YIELDED : SEVM_HALTED);
            if (round == 0)
                continue;
            /* Nothing protects the result from the next collection. */
            sprintf(expected, "y%d%dy%d", i + 5, i + 5, i + 5);
            text = (const char*)SEVM_GetMemValuePtr(c[i], SEVM_GetRegValue_uint64(c[i], 0) + 4);
            CHECK(text != NULL);
            if (text)
                CHECK_STR(text, expected);
        }
    }
    for (i = 0; i < 3; i++)
        SEVM_DestroyVM_CPU(c[i]);
}

/* SEVM_Call hands on 16 registers of the host. Old addresses in them can be those of new objects. */
static int64_t objects(void)
{
    int i;
    if (!collected)
        return 0;
    for (i = 0; i < 16; i++)
        SEVM_SetRegValue_uint64(cpu, (uint8_t)i, 0);
    blocks();
    return (int64_t)SEVM_GetGCInfo(vm, SEVM_GC_INFO_OBJECTS);
}

/* A trap leaves frames on the shadow stack. The host removes them. */
static void traps(void)
{
    uint64_t stack = SEVM_GetMemValue_uint64(cpu, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0));
    int64_t before = objects();
    int i;
    for (i = 0; i < 10000; i++) {
        SEVM_SetRegValue_int32(cpu, 0, i);
        CHECK_EQ(SEVM_Call(cpu, "broken"), SEVM_ERR_TRAP);
        if (collected) {
            CHECK(SEVM_GetMemValue_uint64(cpu, stack) > stack + 8);
            CHECK_EQ(SEVM_ResetGCStack(cpu), SEVM_OK);
            CHECK_EQ(SEVM_GetMemValue_uint64(cpu, stack), stack + 8);
        }
    }
    CHECK_EQ(objects(), before);
}

static void* read_file(const char* path, size_t* length)
{
    FILE* f = fopen(path, "rb");
    char* bytes = (char*)malloc(1u << 20);
    if (!f || !bytes) {
        fprintf(stderr, "cannot read %s\n", path);
        exit(1);
    }
    *length = fread(bytes, 1, 1u << 20, f);
    fclose(f);
    return bytes;
}

int main(int argc, char** argv)
{
    SEVMModule* module;
    size_t length;
    void* bytes;
    int i;
    if (argc < 2 || argc > 3)
        return 2;
    collected = argc == 3;
    bytes = read_file(argv[1], &length);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    if (collected)
        CHECK_EQ(SEVM_EnableGC(vm), SEVM_OK);
    CHECK_EQ(SEVM_LoadModule(vm, bytes, length, &module), SEVM_OK);
    for (i = 0; i < 2; i++)
        core(bytes, length, i, strstr(argv[1], "stripped") != NULL);
    exhaust(bytes, length);
    if (collected)
        refused(bytes, length);
    free(bytes);
    SEVM_SetSyscall(vm, 0x100, 1, sum17, NULL);
    SEVM_SetSyscall(vm, 0x100, 2, sum30, NULL);
    SEVM_SetSyscall(vm, 0x100, 3, fill, NULL);
    SEVM_SetSyscall(vm, 0x100, 4, nothing, NULL);
    SEVM_SetSyscall(vm, 0x100, 5, nothing, NULL);
    SEVM_SetSyscall(vm, 0x100, 6, yield, NULL);
    SEVM_SetSyscall(vm, 0x100, 7, give_item, NULL);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
    RUN(exports);
    RUN(read_only);
    RUN(exceptions);
    RUN(many_arguments);
    RUN(structs);
    RUN(layout);
    RUN(leaks);
    RUN(syscalls);
    RUN(coroutines);
    RUN(traps);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
    return TEST_RESULT();
}
