/* A VM that was built with SEVM_NO_GC. */
#include "sevm.h"
#include "sevm_test.h"

static void enable_fails(void)
{
    SEVM* vm;
    SEVMCpu* cpu;
    uint32_t handle = 7;
    int32_t active = 1;
    uint64_t object = 1;
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableGC(vm), SEVM_ERR_INVALID_ARGUMENT);
    CHECK(strstr(SEVM_GetLastError(vm), "without the garbage collector") != NULL);
    CHECK_EQ(SEVM_EnableGC(NULL), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_GetGCInfo(vm, SEVM_GC_INFO_COLLECTIONS), 0);
    CHECK_EQ(SEVM_NewGCHandle(vm, 1), 0);
    CHECK_EQ(SEVM_GetGCHandle(vm, 1), 0);
    CHECK_EQ(SEVM_FreeGCHandle(vm, 1), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_PrepareCall(vm, &cpu), SEVM_OK);
    CHECK_EQ(SEVM_AllocGCObject(cpu, 0, 8, &object), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(object, 0);
    CHECK_EQ(SEVM_AllocGCHandle(cpu, 1, &handle), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(handle, 0);
    CHECK_EQ(SEVM_ConfigureGC(vm, SEVM_GC_WORK, 1), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_StepGC(cpu, 1, &active), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_CollectGarbage(cpu), SEVM_ERR_INVALID_ARGUMENT);
    CHECK_EQ(SEVM_ResetGCStack(cpu), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
}

int main(void)
{
    RUN(enable_fails);
    return TEST_RESULT();
}
