#include "sevm_build.h"
#include "sevm_test.h"

static SEVM* vm;
static SEVMCpu* cpu;

static void slots(void)
{
    uint64_t p = SEVM_AllocMem(cpu, 100), q, e;
    uint32_t i, id, count = 0;
    CHECK_EQ(p, SEVM_MAKE_PTR(SEVM_SLOT_FIRST_HEAP, 0));
    CHECK_EQ(SEVM_GetMemSize(cpu, p), 100);
    for (i = 0; i < 100; i++)
        CHECK_EQ(SEVM_GetMemValue_uint8(cpu, p + i), 0);
    e = SEVM_AllocMem(cpu, 0);
    CHECK(e != 0);
    CHECK_EQ(SEVM_GetMemSize(cpu, e), 0);
    CHECK(SEVM_GetMemValuePtr(cpu, e) != NULL);
    CHECK(SEVM_GetMemValuePtrMut(cpu, e, 1) == NULL);
    CHECK_EQ(SEVM_GetMemSlotCount(cpu), 2);
    for (id = 0; (id = SEVM_GetMemNextSlotID(cpu, id)) != 0;)
        count++;
    CHECK_EQ(count, 2);
    CHECK_EQ(SEVM_FreeMem(cpu, e), SEVM_OK);
    CHECK_EQ(SEVM_FreeMem(cpu, e), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_FreeMem(cpu, p + 1), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_FreeMem(cpu, 0), SEVM_OK);
    CHECK_EQ(SEVM_FreeMem(cpu, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0)), SEVM_ERR_OUT_OF_BOUNDS);
    q = SEVM_AllocMem(cpu, 1);
    CHECK(q != e); /* ids are not reused at once */
    SEVM_FreeMem(cpu, q);
    SEVM_FreeMem(cpu, p);
    for (i = 0; i < 5000; i++) {
        uint64_t x = SEVM_AllocMem(cpu, 8);
        CHECK(x != 0 && SEVM_GetMemValue_uint64(cpu, x) == 0);
        SEVM_SetMemValue_uint64(cpu, x, i);
        SEVM_FreeMem(cpu, x);
    }
    CHECK(SEVM_PTR_SLOT(SEVM_AllocMem(cpu, 1)) < 1100); /* but they are reused */
    CHECK_EQ(SEVM_GetMemSlotCount(cpu), 1);
}

static void bounds(void)
{
    uint64_t p = SEVM_AllocMem(cpu, 16);
    uint8_t b[16];
    CHECK_EQ(SEVM_SetMemValue_int64(cpu, p + 8, -5), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValue_int64(cpu, p + 8), -5);
    CHECK_EQ(SEVM_SetMemValue_int64(cpu, p + 9, 1), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_GetMemValuePtrWrite(cpu, p, 16, b), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValuePtrWrite(cpu, p, 17, b), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_GetMemValuePtrWrite(cpu, p + 16, 0, b), SEVM_OK);
    CHECK_EQ(SEVM_GetMemValuePtrWrite(cpu, p + 17, 0, b), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK_EQ(SEVM_WriteMemValuePtr(cpu, p + 0xFFFFFFFFu, "x", 1), SEVM_ERR_OUT_OF_BOUNDS);
    /* Null traps whatever the offset is. */
    CHECK(SEVM_GetMemValuePtr(cpu, 0) == NULL);
    CHECK(SEVM_GetMemValuePtr(cpu, 4096) == NULL);
    CHECK_EQ(SEVM_SetMemValue_float(cpu, SEVM_MAKE_PTR(1, 0), 1.5f), SEVM_OK);
    CHECK(SEVM_GetMemValue_float(cpu, SEVM_MAKE_PTR(1, 0)) == 1.5f);
    CHECK_EQ(SEVM_GetMemSize(cpu, SEVM_MAKE_PTR(1, 0)), 65536);
    CHECK_EQ(SEVM_SetMemValue_int8(cpu, SEVM_MAKE_PTR(1, 65535), 1), SEVM_OK);
    CHECK_EQ(SEVM_SetMemValue_int16(cpu, SEVM_MAKE_PTR(1, 65535), 1), SEVM_ERR_OUT_OF_BOUNDS);
    SEVM_FreeMem(cpu, p);
    CHECK_EQ(SEVM_SetMemValue_int8(cpu, p, 1), SEVM_ERR_OUT_OF_BOUNDS);
}

static void reallocate(void)
{
    uint64_t p = SEVM_AllocMem(cpu, 4), q;
    SEVM_SetMemValue_uint32(cpu, p, 0x11223344);
    q = SEVM_ReAllocMem(cpu, p, 8);
    CHECK_EQ(q, p);
    CHECK_EQ(SEVM_GetMemValue_uint64(cpu, p), 0x11223344);
    CHECK_EQ(SEVM_ReAllocMem(cpu, p, 2), p);
    CHECK_EQ(SEVM_GetMemSize(cpu, p), 2);
    CHECK_EQ(SEVM_GetMemValue_uint16(cpu, p), 0x3344);
    CHECK_EQ(SEVM_ReAllocMem(cpu, p + 1, 8), 0);
    CHECK_EQ(SEVM_ReAllocMem(cpu, SEVM_MAKE_PTR(1, 0), 8), 0);
    q = SEVM_ReAllocMem(cpu, 0, 8);
    CHECK(q != 0 && q != p);
    SEVM_FreeMem(cpu, p);
    SEVM_FreeMem(cpu, q);
}

static int released;
static void on_release(void* ptr, uint32_t length)
{
    CHECK_EQ(length, 5);
    CHECK_STR((const char*)ptr, "text");
    released++;
}

static void mapping(void)
{
    static char text[] = "text";
    uint32_t a = SEVM_MemMap(vm, text, 5, on_release), b;
    CHECK(a >= SEVM_SLOT_FIRST_HEAP);
    CHECK_EQ(SEVM_GetMemValue_uint8(cpu, SEVM_MAKE_PTR(a, 1)), 'e');
    CHECK_EQ(SEVM_ReAllocMem(cpu, SEVM_MAKE_PTR(a, 0), 8), 0);
    CHECK_EQ(SEVM_FreeMem(cpu, SEVM_MAKE_PTR(a, 0)), SEVM_OK);
    CHECK_EQ(released, 1);
    b = SEVM_MemMap(vm, text, 5, on_release);
    CHECK(b != 0);
    CHECK_EQ(SEVM_MemMap(vm, NULL, 5, on_release), 0);
    /* b is released by SEVM_DestroyVM, see main */
}

static void pins(void)
{
    uint64_t p = SEVM_AllocMem(cpu, 8);
    void* host;
    SEVMPin *pin, *stack_pin;
    CHECK_EQ(SEVM_PinMem(cpu, p, 9, 1, &host, &pin), SEVM_ERR_OUT_OF_BOUNDS);
    CHECK(host == NULL && pin == NULL);
    CHECK_EQ(SEVM_PinMem(cpu, p, 8, 1, &host, &pin), SEVM_OK);
    SEVM_FreeMem(cpu, p);
    memset(host, 0x5A, 8); /* still valid: ASan would complain otherwise */
    SEVM_UnpinMem(cpu, pin);
    CHECK_EQ(SEVM_PinMem(cpu, SEVM_MAKE_PTR(1, 8), 8, 1, &host, &stack_pin), SEVM_OK);
    CHECK(host != NULL && stack_pin == NULL);
    SEVM_UnpinMem(cpu, stack_pin);
}

int main(void)
{
    SEVM_CreateVM(&vm);
    SEVM_PrepareCall(vm, &cpu);
    RUN(slots);
    RUN(bounds);
    RUN(reallocate);
    RUN(mapping);
    RUN(pins);
    SEVM_DestroyVM(vm);
    CHECK_EQ(released, 2);
    return TEST_RESULT();
}
