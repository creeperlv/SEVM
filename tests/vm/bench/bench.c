/* Measures the interpreter. Prints nanoseconds per loop iteration. */
#include "sevm_build.h"

#include <time.h>

static void measure(const char* name, uint64_t n, int instructions)
{
    SEVM* vm;
    SEVMCpu* cpu;
    Mod m = { 0 };
    uint32_t loop;
    clock_t start;
    double ns;
    m.name = "bench";
    mod_func(&m, "leaf");
    op_ret(&m, 0);
    mod_func(&m, "main");
    op_set(&m, 1, 1);
    op_set(&m, 2, 64);
    op(&m, SEVM_OP_ALLOC, 2, 3, 0, 0, 0);
    op(&m, SEVM_OP_MOV, 0, 20, 0, 0, 0);
    loop = (uint32_t)m.code.n;
    if (!strcmp(name, "integer")) {
        op(&m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 4, 20, 4);
        op(&m, SEVM_OP_MATH2, SEVM_M2_XOR, SEVM_T_INT64, 4, 1, 4);
    } else if (!strcmp(name, "call")) {
        op_u32(&m, SEVM_OP_CALL_SYM, 1, 5, 0, 0);
    } else if (!strcmp(name, "memory")) {
        op_mem(&m, SEVM_OP_LOAD, SEVM_T_INT64, 3, 4, 8);
        op_mem(&m, SEVM_OP_STORE, SEVM_T_INT64, 3, 4, 16);
    } else {
        op(&m, SEVM_OP_ALLOC, 2, 6, 0, 0, 0);
        op(&m, SEVM_OP_FREE, 6, 0, 0, 0, 0);
    }
    op(&m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT64, 20, 1, 20);
    op_u32(&m, SEVM_OP_JMP_IF, 20, 0, 0, loop - (uint32_t)m.code.n);
    op_ret(&m, 4);
    if (SEVM_CreateVM(&vm) != SEVM_OK || mod_load(vm, &m, NULL) != SEVM_OK ||
        SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        abort();
    SEVM_SetRegValue_uint64(cpu, 0, n);
    start = clock();
    if (SEVM_Call(cpu, "main") != SEVM_OK)
        abort();
    ns = (double)(clock() - start) * 1e9 / CLOCKS_PER_SEC / (double)n;
    printf("%-8s %8.2f ns/iteration  %8.2f ns/instruction\n", name, ns, ns / instructions);
    SEVM_DestroyVM(vm);
    mod_free(&m);
}

int main(void)
{
    measure("integer", 50000000, 4);
    measure("call", 10000000, 4);
    measure("memory", 50000000, 4);
    measure("alloc", 5000000, 4);
    return 0;
}
