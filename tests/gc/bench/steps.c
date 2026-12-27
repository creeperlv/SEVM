/* How long the steps of a collection take. Not a test: gc_bench_steps [objects] [work] */
#include "sevm.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

static double now(void)
{
    struct timespec t;
    timespec_get(&t, TIME_UTC);
    return (double)t.tv_sec * 1e9 + (double)t.tv_nsec;
}

static int compare(const void* a, const void* b)
{
    double x = *(const double*)a, y = *(const double*)b;
    return (x > y) - (x < y);
}

static void report(const char* what, double* times, int count, double work)
{
    double sum = 0;
    int i;
    qsort(times, (size_t)count, sizeof *times, compare);
    for (i = 0; i < count; i++)
        sum += times[i];
    if (count)
        printf("%-10s %5d steps, for each unit: %6.1f ns, median %6.1f; step at 99 %%: %7.1f us, longest %7.1f us\n", what,
               count, sum / count / work, times[count / 2] / work, times[count * 99 / 100] / 1000, times[count - 1] / 1000);
}

int main(int argc, char** argv)
{
    uint32_t count = argc > 1 ? (uint32_t)atoi(argv[1]) : 100000, x = 1, i;
    uint64_t work = argc > 2 ? (uint64_t)atoi(argv[2]) : 1000, layout, table, *p;
    static double marking[1000000], sweeping[1000000];
    int marks = 0, sweeps = 0, round;
    double whole;
    int32_t active = 1;
    SEVM* vm;
    SEVMCpu* cpu;
    if (SEVM_CreateVM(&vm) != SEVM_OK || SEVM_EnableGC(vm) != SEVM_OK || SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        return 1;
    SEVM_ConfigureGC(vm, SEVM_GC_MINIMUM, UINT64_C(1) << 40); /* only when asked */
    layout = SEVM_AllocMem(cpu, 20);
    SEVM_SetMemValue_uint32(cpu, layout + 4, 1); /* an array of references */
    SEVM_SetMemValue_uint32(cpu, layout + 12, 8);
    p = (uint64_t*)calloc(count, sizeof *p);
    if (!p || SEVM_AllocGCObject(cpu, layout, (size_t)count * 8, &table) != SEVM_OK || !SEVM_NewGCHandle(vm, table))
        return 1;
    for (round = 0; round < 2; round++) {
        /* 3 for each place, in any order: one stays, with a reference to another one */
        for (i = 0; i < count * 3; i++) {
            uint32_t at = (x = x * 1664525u + 1013904223u, (uint32_t)(((uint64_t)x * count) >> 32));
            uint64_t o;
            if (SEVM_AllocGCObject(cpu, layout, 16, &o) != SEVM_OK)
                return 1;
            SEVM_SetMemValue_uint64(cpu, o, SEVM_GetMemValue_uint64(cpu, table + (uint64_t)((at * 7u) % count) * 8));
            SEVM_SetMemValue_uint64(cpu, o + 8, 0);
            if (p[at])
                SEVM_SetMemValue_uint64(cpu, p[at], 0); /* no long lists */
            p[at] = o;
            SEVM_SetMemValue_uint64(cpu, table + (uint64_t)at * 8, o);
        }
        if (round == 0) {
            whole = now();
            if (SEVM_CollectGarbage(cpu) != SEVM_OK)
                return 1;
            printf("whole collection: %.1f ms, %u objects in use\n", (now() - whole) / 1e6,
                   (unsigned)SEVM_GetGCInfo(vm, SEVM_GC_INFO_OBJECTS));
        }
    }
    SEVM_ConfigureGC(vm, SEVM_GC_MINIMUM, 1);
    for (i = 0; active && i < 1000000; i++) {
        uint64_t before = SEVM_GetGCInfo(vm, SEVM_GC_INFO_OBJECTS);
        double from = now(), time;
        if (SEVM_StepGC(cpu, work, &active) != SEVM_OK)
            return 1;
        time = now() - from;
        if (SEVM_GetGCInfo(vm, SEVM_GC_INFO_OBJECTS) == before)
            marking[marks++] = time;
        else
            sweeping[sweeps++] = time;
    }
    report("marking", marking, marks, (double)work);
    report("releasing", sweeping, sweeps, (double)work);
    SEVM_DestroyVM(vm);
    free(p);
    return 0;
}
