/* A VM that was built with SEVM_NO_SCHEDULER. */
#include "sevm.h"
#include "sevm_test.h"

static void enable_fails(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    CHECK_EQ(SEVM_EnableEmulatedThreads(NULL, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableEmulatedThreads(vm, NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK(strstr(SEVM_GetLastError(vm), "without emulated threads") != NULL);
    CHECK_EQ(SEVM_RunThreads(vm, 0), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
    CHECK_EQ(SEVM_GetThreadId(cpu), 0);
    CHECK_EQ(SEVM_EndThreads(cpu, 1), SEVM_HALTED);
    SEVM_DestroyVM(vm);
}

int main(void)
{
    RUN(enable_fails);
    return TEST_RESULT();
}
