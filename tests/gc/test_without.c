/* A VM that was built with SEVM_NO_GC. */
#include "sevm.h"
#include "sevm_test.h"

static void enable_fails(void)
{
    SEVM* vm;
    CHECK_EQ(SEVM_CreateVM(&vm), SEVM_OK);
    CHECK_EQ(SEVM_EnableGC(vm), SEVM_ERR_INVALID_ARGUMENT);
    CHECK(strstr(SEVM_GetLastError(vm), "without the garbage collector") != NULL);
    CHECK_EQ(SEVM_EnableGC(NULL), SEVM_ERR_INVALID_ARGUMENT);
    SEVM_DestroyVM(vm);
}

int main(void)
{
    RUN(enable_fails);
    return TEST_RESULT();
}
