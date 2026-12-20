#include "sevm_build.h"
#include "sevm_test.h"

#include <math.h>

/* Runs single instructions through the real interpreter. Every opcode, operation
 * and data type combination is a two-instruction function in one module. */
static SEVM* vm;
static SEVMCpu* cpu;
static uint64_t code_ptr;
static SEVM_Status last;
static Mod m;

static uint64_t bits_d(double d) { uint64_t v; memcpy(&v, &d, 8); return v; }
static uint64_t bits_f(float f) { uint32_t v; memcpy(&v, &f, 4); return v; }
static double d_of(uint64_t v) { double d; memcpy(&d, &v, 8); return d; }
static float f_of(uint64_t v) { uint32_t b = (uint32_t)v; float f; memcpy(&f, &b, 4); return f; }

static uint64_t run(int offset, uint64_t l, uint64_t r)
{
    SEVM_SetRegValue_uint64(cpu, 0, l);
    SEVM_SetRegValue_uint64(cpu, 1, r);
    last = SEVM_CallPtr(cpu, code_ptr + (uint32_t)offset);
    return last == SEVM_OK ? SEVM_GetRegValue_uint64(cpu, 0) : 0xBADBADBADu;
}

enum { OPS2 = 17, OPS1 = 13, OPSC = 9, TYPES = 14 };
static int at2(int o, int t) { return (o * TYPES + t) * 16; }
static int at1(int o, int t) { return at2(OPS2, 0) + (o * TYPES + t) * 16; }
static int atc(int o, int t) { return at1(OPS1, 0) + (o * TYPES + t) * 16; }
static int atv(int from, int to) { return atc(OPSC, 0) + (from * TYPES + to) * 16; }

static uint64_t m2(int o, int t, uint64_t l, uint64_t r) { return run(at2(o, t), l, r); }
static uint64_t m1(int o, int t, uint64_t v) { return run(at1(o, t), v, 0); }
static uint64_t cmp(int o, int t, uint64_t l, uint64_t r) { return run(atc(o, t), l, r); }
static uint64_t cvt(int from, int to, uint64_t v) { return run(atv(from, to), v, 0); }

static void build(void)
{
    int o, t;
    m.name = "math";
    for (o = 0; o < OPS2; o++)
        for (t = 0; t < TYPES; t++) { op(&m, SEVM_OP_MATH2, o, t, 0, 1, 2); op_ret(&m, 2); }
    for (o = 0; o < OPS1; o++)
        for (t = 0; t < TYPES; t++) { op(&m, SEVM_OP_MATH1, o, t, 0, 2, 0); op_ret(&m, 2); }
    for (o = 0; o < OPSC; o++)
        for (t = 0; t < TYPES; t++) { op(&m, SEVM_OP_CMP, o, t, 0, 1, 2); op_ret(&m, 2); }
    for (o = 0; o < TYPES; o++)
        for (t = 0; t < TYPES; t++) { op(&m, SEVM_OP_CVT, o, t, 0, 2, 0); op_ret(&m, 2); }
    mod_symbol(&m, "start", SEVM_SYM_FUNCTION, SEVM_SYM_FLAG_EXPORT, SEVM_NO_INDEX, 0, 0);
    CHECK_EQ(mod_load(vm, &m, NULL), SEVM_OK);
    CHECK_EQ(SEVM_FindSymbol(vm, "start", &code_ptr), SEVM_OK);
}

#define I(v) ((uint64_t)(int64_t)(v))

static void legality_matrix(void)
{
    int o, t;
    for (o = 0; o < OPS2; o++)
        for (t = 0; t < TYPES; t++) {
            int integer = t >= 1 && t <= 8, flt = t == 9 || t == 10, ptr = t == 11;
            int legal = (integer && o >= 1 && o <= 14 && o != SEVM_M2_ATAN2) ||
                        (flt && o >= 1 && o <= SEVM_M2_MIN) || (ptr && (o == 1 || o == 2));
            m2(o, t, 3, 1);
            CHECK_EQ(last, legal ? SEVM_OK : SEVM_ERR_TRAP);
        }
    for (o = 0; o < OPS1; o++)
        for (t = 0; t < TYPES; t++) {
            int legal = (t >= 1 && t <= 8 && o >= 1 && o <= 3) ||
                        ((t == 9 || t == 10) && o >= 1 && o <= 10 && o != SEVM_M1_NOT);
            m1(o, t, 1);
            CHECK_EQ(last, legal ? SEVM_OK : SEVM_ERR_TRAP);
        }
    for (o = 0; o < OPSC; o++)
        for (t = 0; t < TYPES; t++) {
            cmp(o, t, 1, 1);
            CHECK_EQ(last, o >= 1 && o <= 6 && t >= 1 && t <= 11 ? SEVM_OK : SEVM_ERR_TRAP);
        }
    for (o = 0; o < TYPES; o++)
        for (t = 0; t < TYPES; t++) {
            cvt(o, t, 1);
            CHECK_EQ(last, o >= 1 && o <= 11 && t >= 1 && t <= 11 ? SEVM_OK : SEVM_ERR_TRAP);
        }
}

static void integers(void)
{
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_INT32, 0x7FFFFFFF, 1), I(INT32_MIN));
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_UINT8, 250, 10), 4);
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_INT8, 127, 1), I(-128));
    CHECK_EQ(m2(SEVM_M2_SUB, SEVM_T_UINT32, 0, 1), 0xFFFFFFFFu);
    CHECK_EQ(m2(SEVM_M2_MUL, SEVM_T_UINT16, 0xFFFF, 0xFFFF), 1);
    CHECK_EQ(m2(SEVM_M2_MUL, SEVM_T_INT64, I(-3), 7), I(-21));
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_UINT8, 0xFF01, 0xAA02), 3); /* only the low bytes count */
    CHECK_EQ(m2(SEVM_M2_DIV, SEVM_T_INT32, I(-7), 2), I(-3));
    CHECK_EQ(m2(SEVM_M2_MOD, SEVM_T_INT32, I(-7), 2), I(-1));
    CHECK_EQ(m2(SEVM_M2_DIV, SEVM_T_UINT32, I(-7), 2), 0x7FFFFFFCu);
    CHECK_EQ(m2(SEVM_M2_DIV, SEVM_T_INT64, I(INT64_MIN), I(-1)), I(INT64_MIN));
    CHECK_EQ(m2(SEVM_M2_MOD, SEVM_T_INT64, I(INT64_MIN), I(-1)), 0);
    CHECK_EQ(m2(SEVM_M2_DIV, SEVM_T_INT8, I(-128), I(-1)), I(-128));
    m2(SEVM_M2_DIV, SEVM_T_INT32, 1, 0);
    CHECK_EQ(last, SEVM_ERR_TRAP);
    CHECK_STR(SEVM_GetLastErrorCPU(cpu), "integer division by zero");
    m2(SEVM_M2_MOD, SEVM_T_UINT64, 1, 0);
    CHECK_EQ(last, SEVM_ERR_TRAP);
    CHECK_EQ(m2(SEVM_M2_POW, SEVM_T_INT32, I(-2), 5), I(-32));
    CHECK_EQ(m2(SEVM_M2_POW, SEVM_T_UINT64, 3, 40), 12157665459056928801u);
    CHECK_EQ(m2(SEVM_M2_POW, SEVM_T_INT32, 5, I(-1)), 0);
    CHECK_EQ(m2(SEVM_M2_POW, SEVM_T_INT32, I(-1), I(-3)), I(-1));
    CHECK_EQ(m2(SEVM_M2_POW, SEVM_T_INT32, I(-1), I(-4)), 1);
    m2(SEVM_M2_POW, SEVM_T_INT32, 0, I(-1));
    CHECK_EQ(last, SEVM_ERR_TRAP);
    CHECK_EQ(m2(SEVM_M2_MAX, SEVM_T_INT16, I(-5), 3), 3);
    CHECK_EQ(m2(SEVM_M2_MAX, SEVM_T_UINT16, I(-5), 3), 0xFFFB);
    CHECK_EQ(m2(SEVM_M2_MIN, SEVM_T_INT64, I(-5), 3), I(-5));
    CHECK_EQ(m2(SEVM_M2_SHL, SEVM_T_INT32, 1, 31), I(INT32_MIN));
    CHECK_EQ(m2(SEVM_M2_SHL, SEVM_T_INT32, 1, 33), 2);
    CHECK_EQ(m2(SEVM_M2_SHL, SEVM_T_UINT8, 0x81, 1), 2);
    CHECK_EQ(m2(SEVM_M2_SHR, SEVM_T_INT32, I(-8), 1), I(-4));
    CHECK_EQ(m2(SEVM_M2_SHR, SEVM_T_UINT32, I(-8), 1), 0x7FFFFFFCu);
    CHECK_EQ(m2(SEVM_M2_SHR, SEVM_T_INT64, I(-8), 64), I(-8));
    CHECK_EQ(m2(SEVM_M2_XOR, SEVM_T_UINT64, 0xF0, 0xFF), 0x0F);
    CHECK_EQ(m2(SEVM_M2_AND, SEVM_T_INT32, I(-1), 0xF0), 0xF0);
    CHECK_EQ(m2(SEVM_M2_OR, SEVM_T_INT8, 0x80, 1), I(-127));
    CHECK_EQ(m1(SEVM_M1_NEG, SEVM_T_INT32, I(INT32_MIN)), I(INT32_MIN));
    CHECK_EQ(m1(SEVM_M1_NEG, SEVM_T_UINT8, 1), 255);
    CHECK_EQ(m1(SEVM_M1_ABS, SEVM_T_INT16, I(-300)), 300);
    CHECK_EQ(m1(SEVM_M1_ABS, SEVM_T_UINT32, I(-1)), 0xFFFFFFFFu);
    CHECK_EQ(m1(SEVM_M1_NOT, SEVM_T_UINT16, 0x00FF), 0xFF00);
}

static void pointers(void)
{
    uint64_t p = SEVM_MAKE_PTR(7, 100);
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_MEMPTR, p, 20), SEVM_MAKE_PTR(7, 120));
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_MEMPTR, p, I(-20)), SEVM_MAKE_PTR(7, 80));
    CHECK_EQ(m2(SEVM_M2_SUB, SEVM_T_MEMPTR, p, 101), SEVM_MAKE_PTR(7, 0xFFFFFFFFu));
    CHECK_EQ(m2(SEVM_M2_SUB, SEVM_T_INT64, SEVM_MAKE_PTR(7, 4), SEVM_MAKE_PTR(7, 10)), I(-6));
    CHECK_EQ(cmp(SEVM_CMP_LT, SEVM_T_MEMPTR, SEVM_MAKE_PTR(7, 4), SEVM_MAKE_PTR(0xFFFFFFFFu, 0)), 1);
}

static void floats(void)
{
    CHECK(d_of(m2(SEVM_M2_DIV, SEVM_T_DOUBLE, bits_d(1), bits_d(0))) == HUGE_VAL);
    CHECK(d_of(m2(SEVM_M2_MOD, SEVM_T_DOUBLE, bits_d(-7.5), bits_d(2))) == -1.5);
    CHECK(d_of(m2(SEVM_M2_POW, SEVM_T_DOUBLE, bits_d(2), bits_d(-2))) == 0.25);
    CHECK(fabs(d_of(m2(SEVM_M2_ATAN2, SEVM_T_DOUBLE, bits_d(1), bits_d(1))) - 0.78539816339744831) < 1e-15);
    CHECK(isnan(d_of(m2(SEVM_M2_MAX, SEVM_T_DOUBLE, bits_d(1), bits_d((double)NAN)))));
    CHECK(isnan(f_of(m2(SEVM_M2_MIN, SEVM_T_SINGLE, bits_f(NAN), bits_f(1)))));
    CHECK(f_of(m2(SEVM_M2_ADD, SEVM_T_SINGLE, bits_f(0.1f), bits_f(0.2f))) == 0.1f + 0.2f);
    CHECK_EQ(m2(SEVM_M2_ADD, SEVM_T_SINGLE, bits_f(-1), bits_f(-1)) >> 32, 0);
    CHECK(d_of(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(0.5))) == 0.0);
    CHECK(d_of(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(1.5))) == 2.0);
    CHECK(d_of(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(2.5))) == 2.0);
    CHECK(d_of(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(-3.5))) == -4.0);
    CHECK(d_of(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(0.49999999999999994))) == 0.0);
    CHECK_EQ(m1(SEVM_M1_ROUND, SEVM_T_DOUBLE, bits_d(-0.25)), bits_d(-0.0));
    CHECK(f_of(m1(SEVM_M1_ROUND, SEVM_T_SINGLE, bits_f(2.5f))) == 2.0f);
    CHECK_EQ(m1(SEVM_M1_NEG, SEVM_T_DOUBLE, bits_d(0.0)), bits_d(-0.0));
    CHECK(f_of(m1(SEVM_M1_ABS, SEVM_T_SINGLE, bits_f(-2.0f))) == 2.0f);
    CHECK(f_of(m1(SEVM_M1_SQRT, SEVM_T_SINGLE, bits_f(9.0f))) == 3.0f);
    CHECK(d_of(m1(SEVM_M1_FLOOR, SEVM_T_DOUBLE, bits_d(-1.5))) == -2.0);
    CHECK(d_of(m1(SEVM_M1_CEIL, SEVM_T_DOUBLE, bits_d(1.25))) == 2.0);
    CHECK(fabs(d_of(m1(SEVM_M1_SIN, SEVM_T_DOUBLE, bits_d(1))) - 0.8414709848078965) < 1e-15);
    CHECK(fabs(d_of(m1(SEVM_M1_COS, SEVM_T_DOUBLE, bits_d(1))) - 0.5403023058681398) < 1e-15);
    CHECK(fabs(d_of(m1(SEVM_M1_TAN, SEVM_T_DOUBLE, bits_d(1))) - 1.5574077246549023) < 1e-15);
    CHECK_EQ(cmp(SEVM_CMP_EQ, SEVM_T_DOUBLE, bits_d(0.0), bits_d(-0.0)), 1);
    CHECK_EQ(cmp(SEVM_CMP_EQ, SEVM_T_DOUBLE, bits_d((double)NAN), bits_d((double)NAN)), 0);
    CHECK_EQ(cmp(SEVM_CMP_NEQ, SEVM_T_SINGLE, bits_f(NAN), bits_f(NAN)), 1);
    CHECK_EQ(cmp(SEVM_CMP_GTE, SEVM_T_DOUBLE, bits_d((double)NAN), bits_d(1)), 0);
    CHECK_EQ(cmp(SEVM_CMP_LT, SEVM_T_SINGLE, bits_f(1), bits_f(2)), 1);
}

static void comparisons(void)
{
    CHECK_EQ(cmp(SEVM_CMP_LT, SEVM_T_INT32, I(-1), 1), 1);
    CHECK_EQ(cmp(SEVM_CMP_LT, SEVM_T_UINT32, I(-1), 1), 0);
    CHECK_EQ(cmp(SEVM_CMP_GT, SEVM_T_UINT64, I(-1), 1), 1);
    CHECK_EQ(cmp(SEVM_CMP_LTE, SEVM_T_INT8, 5, 5), 1);
    CHECK_EQ(cmp(SEVM_CMP_EQ, SEVM_T_INT8, 0x105, 5), 1);
}

static void conversions(void)
{
    CHECK_EQ(cvt(SEVM_T_INT32, SEVM_T_UINT8, I(-1)), 255);
    CHECK_EQ(cvt(SEVM_T_UINT8, SEVM_T_INT8, 200), I(-56));
    CHECK_EQ(cvt(SEVM_T_INT8, SEVM_T_UINT64, I(-1)), UINT64_MAX);
    CHECK_EQ(cvt(SEVM_T_UINT32, SEVM_T_INT64, 0xFFFFFFFFu), 0xFFFFFFFFu);
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_INT32, bits_d(-1.9)), I(-1));
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_INT32, bits_d(1e20)), INT32_MAX);
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_INT32, bits_d(-1e20)), I(INT32_MIN));
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_INT64, bits_d(HUGE_VAL)), INT64_MAX);
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_INT64, bits_d(-9223372036854775808.0)), I(INT64_MIN));
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_UINT64, bits_d(1e30)), UINT64_MAX);
    CHECK_EQ(cvt(SEVM_T_DOUBLE, SEVM_T_UINT64, bits_d(9223372036854775808.0)), (uint64_t)1 << 63);
    CHECK_EQ(cvt(SEVM_T_SINGLE, SEVM_T_UINT8, bits_f(-3)), 0);
    CHECK_EQ(cvt(SEVM_T_SINGLE, SEVM_T_INT16, bits_f(NAN)), 0);
    CHECK(d_of(cvt(SEVM_T_INT64, SEVM_T_DOUBLE, I(-5))) == -5.0);
    CHECK(d_of(cvt(SEVM_T_UINT64, SEVM_T_DOUBLE, UINT64_MAX)) == 18446744073709551616.0);
    CHECK(f_of(cvt(SEVM_T_UINT64, SEVM_T_SINGLE, 16777217)) == 16777216.0f);
    CHECK(d_of(cvt(SEVM_T_SINGLE, SEVM_T_DOUBLE, bits_f(0.5f))) == 0.5);
    CHECK(f_of(cvt(SEVM_T_DOUBLE, SEVM_T_SINGLE, bits_d(0.1))) == 0.1f);
    CHECK_EQ(cvt(SEVM_T_MEMPTR, SEVM_T_UINT64, SEVM_MAKE_PTR(3, 4)), SEVM_MAKE_PTR(3, 4));
}

int main(void)
{
    SEVM_CreateVM(&vm);
    SEVM_PrepareCall(vm, &cpu);
    build();
    RUN(legality_matrix);
    RUN(integers);
    RUN(pointers);
    RUN(floats);
    RUN(comparisons);
    RUN(conversions);
    SEVM_DestroyVM(vm);
    mod_free(&m);
    return TEST_RESULT();
}
