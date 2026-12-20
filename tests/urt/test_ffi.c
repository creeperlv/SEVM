/* Namespace ffi with the real library built from ffi/testlib.c. */
#include "urt_test.h"

#include <math.h>

static uint64_t lib;
enum { I8 = SEVM_T_INT8, I16 = SEVM_T_INT16, I32_ = SEVM_T_INT32, I64_ = SEVM_T_INT64, U8 = SEVM_T_UINT8,
       U16 = SEVM_T_UINT16, U32 = SEVM_T_UINT32, U64 = SEVM_T_UINT64, F32 = SEVM_T_SINGLE, F64 = SEVM_T_DOUBLE,
       P = SEVM_T_MEMPTR, V = SEVM_T_VOID };

static uint64_t text(const char* s) { return bytes(s, strlen(s) + 1); }
static uint64_t types(const uint8_t* t) { return bytes(t, strlen((const char*)t) + 1); }
#define T(...) types((const uint8_t[]){ __VA_ARGS__, 0 })
#define NONE bytes("", 1)
#define BIND(name, result, params) (uint64_t)SYS("ffi.bind_fn", lib, text(name), result, params)
#define CALL(...) SYS("ffi.invoke", __VA_ARGS__)
static uint64_t real(double d) { uint64_t u; memcpy(&u, &d, 8); return u; }
static uint64_t real32(float f) { uint32_t u; memcpy(&u, &f, 4); return u; }

static void test_types(void)
{
    CHECK_EQ(CALL(BIND("add_i8", I8, T(I8, I8)), 100, 100), -56);
    CHECK_EQ(CALL(BIND("add_i16", I16, T(I16, I16)), -2, -3), -5);
    CHECK_EQ(CALL(BIND("add_i32", I32_, T(I32_, I32_)), INT32_MIN, 1), INT32_MIN + 1);
    CHECK_EQ(CALL(BIND("add_i64", I64_, T(I64_, I64_)), INT64_MIN, 5), INT64_MIN + 5);
    CHECK_EQ(CALL(BIND("add_u8", U8, T(U8, U8)), 200, 100), 44);
    CHECK_EQ(CALL(BIND("add_u16", U16, T(U16, U16)), 65535, 3), 2);
    CHECK_EQ(CALL(BIND("add_u32", U32, T(U32, U32)), 0xFFFFFFF0u, 1), 0xFFFFFFF1u);
    CHECK_EQ(CALL(BIND("add_u64", U64, T(U64, U64)), UINT64_MAX, 2), 1);
    CHECK_EQ(CALL(BIND("add_f32", F32, T(F32, F32)), real32(1.5f), real32(-4)), real32(-2.5f));
    CHECK_EQ(CALL(BIND("add_f64", F64, T(F64, F64)), real(0.1), real(0.2)), real(0.1 + 0.2));
    {
        uint64_t count = BIND("count", V, NONE);
        CHECK_EQ(CALL(count), 0);
        CHECK_EQ(CALL(count), 0);
        CHECK_EQ(CALL(BIND("get_count", I32_, NONE)), 2);
    }
}

static void test_many_arguments(void)
{
    uint8_t t[31] = { 0 };
    uint64_t rest = mem(16 * 8);
    double expected = 0;
    int i;
    uint64_t a[16];
    CHECK_EQ(CALL(BIND("sum14", I64_, T(I64_, I32_, I8, U16, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I8)),
                  1, -2, -3, 65535, 5, 6, 7, 8, 9, 10, 11, 12, 13, -14),
             1 - 4 - 9 + 4 * 65535 + 25 + 36 + 49 + 64 + 81 + 100 + 121 + 144 + 169 - 196);

    for (i = 0; i < 15; i++)
        t[i] = i == 1 || i == 14 ? F32 : F64;
    a[0] = BIND("sum15", F64, types(t));
    for (i = 0; i < 14; i++)
        a[i + 1] = i == 1 ? real32(2.5f) : real(i + 1.25);
    a[15] = rest;
    SEVM_SetMemValue_uint64(C, rest, real32(-0.5f));
    for (i = 0; i < 14; i++)
        expected += (i + 1) * (i == 1 ? 2.5 : i + 1.25);
    CHECK_EQ(sys_call("ffi.invoke", 16, a), real(expected - 7.5));

    for (i = 0; i < 30; i++)
        t[i] = i % 2 ? F64 : I32_;
    a[0] = BIND("sum30", F64, types(t));
    expected = 0;
    for (i = 0; i < 30; i++) {
        uint64_t v = i % 2 ? real(i / 2.0) : (uint64_t)(int64_t)-i;
        expected += (i + 1) * (i % 2 ? i / 2.0 : -i);
        if (i < 14)
            a[i + 1] = v;
        else
            SEVM_SetMemValue_uint64(C, rest + (i - 14) * 8, v);
    }
    CHECK_EQ(sys_call("ffi.invoke", 16, a), real(expected));
}

static void test_pointers(void)
{
    uint64_t length = BIND("text_length", I32_, T(P)), s = text("hello"), p, m;
    CHECK_EQ(CALL(length, s), 5);
    CHECK_EQ(CALL(length, s + 2), 3);
    CHECK_EQ(CALL(length, 0), -1);
    CHECK(SEVM_FindSymbol(U.vm, "constant", &p) == SEVM_OK);
    CHECK_EQ(CALL(length, p), 4); /* read-only memory */
    CHECK_EQ(CALL(BIND("reverse", V, T(P, I32_)), s, 5), 0);
    CHECK_STR(host(s, 6), "olleh");
    CHECK_EQ(CALL(BIND("reverse", V, T(P, I32_)), s + 6, 0), 0); /* just behind the data */

    p = CALL(BIND("new_numbers", U64, T(I32_)), 1000);
    CHECK(p != 0);
    m = SYS("ffi.map", p, 4000);
    CHECK_EQ(I32(m + 999 * 4), 999 * 999);
    CHECK_EQ(SEVM_GetMemSize(C, m), 4000);
    CHECK_EQ(SYS("ffi.unmap", m), 0);
    CHECK_EQ(CALL(BIND("delete_numbers", V, T(U64)), p), 0);
    CHECK_EQ(SYS("ffi.map", 0, 10), 0);
    CHECK_EQ(SYS("ffi.map", p, 0), 0);
    CHECK_EQ(SYS("ffi.map", p, 0x100000000), 0);
}

static void test_failures(void)
{
    uint64_t other;
    CHECK_EQ(SYS("ffi.load_lib", text("./no-such-library")), 0);
    CHECK_EQ(BIND("no_such_function", V, NONE), 0);
    CHECK_EQ(BIND("count", P, NONE), 0);
    CHECK_EQ(BIND("count", 99, NONE), 0);
    CHECK_EQ(BIND("count", V, T(12)), 0);
    CHECK_EQ(SYS("ffi.create_closure", 8, 99, NONE), 0);
    CHECK_EQ(SYS("ffi.create_closure", 8, I32_, T(P)), 0);
    other = SYS("ffi.load_lib", text(getenv("TESTLIB")));
    CHECK(other != 0 && other != lib);
    CHECK(SYS("ffi.bind_fn", other, text("count"), V, NONE) != 0);
    CHECK_EQ(SYS("ffi.free_lib", other), 0);
    CHECK_EQ(CALL(BIND("get_count", I32_, NONE)), 2); /* still loaded through `lib` */
}

/* ---- Guest functions called by native code ------------------------------------------------- */

static void guest_code(Mod* m)
{
    int i;
    mod_func(m, "compare"); /* (address, address): maps both, larger numbers first */
    op_set(m, 16, 4);
    op(m, SEVM_OP_MOV, 1, 17, 0, 0, 0);
    op(m, SEVM_OP_MOV, 16, 1, 0, 0, 0);
    op_sys(m, 2, 18, 0x10, 6);
    op(m, SEVM_OP_MOV, 17, 0, 0, 0, 0);
    op_sys(m, 2, 19, 0x10, 6);
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT32, 18, 20, 0);
    op_mem(m, SEVM_OP_LOAD, SEVM_T_INT32, 19, 21, 0);
    op(m, SEVM_OP_FREE, 18, 0, 0, 0, 0);
    op(m, SEVM_OP_FREE, 19, 0, 0, 0, 0);
    op(m, SEVM_OP_MATH2, SEVM_M2_SUB, SEVM_T_INT32, 21, 20, 20);
    op_ret(m, 20);

    mod_func(m, "mixed"); /* ((a0 + a2 + a4 + a6) * 10 + a1 + a3 + a5 + a7) as int8 */
    for (i = 2; i < 8; i++)
        op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, (uint8_t)(i & 1), (uint8_t)i, (uint8_t)(i & 1));
    op_set(m, 16, 10);
    op(m, SEVM_OP_MATH2, SEVM_M2_MUL, SEVM_T_INT64, 0, 16, 0);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 0, 1, 0);
    op(m, SEVM_OP_CVT, SEVM_T_SINGLE, SEVM_T_DOUBLE, 8, 8, 0);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_DOUBLE, 8, 9, 8); /* 9.5 - 10.5 */
    op(m, SEVM_OP_CVT, SEVM_T_DOUBLE, SEVM_T_INT64, 8, 8, 0);
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 0, 8, 0);
    op(m, SEVM_OP_CVT, SEVM_T_INT64, SEVM_T_INT8, 0, 0, 0);
    op_ret(m, 0);

    mod_func(m, "many"); /* a0 + a14 + a15 + a16 + a17 */
    op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 0, 14, 0);
    for (i = 0; i < 3; i++) {
        op_set(m, 16, (uint64_t)i * 8);
        op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_MEMPTR, 15, 16, 17);
        op_mem(m, SEVM_OP_LOAD, SEVM_T_INT64, 17, 18, 0);
        op(m, SEVM_OP_MATH2, SEVM_M2_ADD, SEVM_T_INT64, 0, 18, 0);
    }
    op_ret(m, 0);

    mod_func(m, "half");
    op_set(m, 1, real(0.5));
    op(m, SEVM_OP_MATH2, SEVM_M2_MUL, SEVM_T_DOUBLE, 0, 1, 0);
    op_ret(m, 0);

    mod_func(m, "thread_id"); /* x * 2^32 + thread.self() */
    op_set(m, 16, 32);
    op(m, SEVM_OP_MATH2, SEVM_M2_SHL, SEVM_T_INT64, 0, 16, 17);
    op_sys(m, 0, 18, 6, 4);
    op(m, SEVM_OP_MATH2, SEVM_M2_OR, SEVM_T_INT64, 17, 18, 17);
    op_ret(m, 17);
}

static uint64_t closure(const char* name, int result, uint64_t params)
{
    uint64_t f, p;
    CHECK_EQ(SEVM_FindSymbol(U.vm, name, &f), SEVM_OK);
    p = SYS("ffi.create_closure", f, result, params);
    CHECK(p != 0);
    return p;
}

static void test_closures(void)
{
    uint64_t f, n = mem(400), sort = BIND("sort_numbers", V, T(P, I32_, U64));
    uint32_t slots;
    int32_t i, v = 7;
    for (i = 0; i < 100; i++) {
        v = (v * 1103 + 12345) % 10007;
        SEVM_SetMemValue_int32(C, n + i * 4, v);
    }
    f = closure("compare", I32_, T(U64, U64));
    slots = SEVM_GetMemSlotCount(C);
    CHECK_EQ(CALL(sort, n, 100, f), 0);
    for (i = 1; i < 100; i++)
        CHECK(I32(n + i * 4 - 4) >= I32(n + i * 4));
    CHECK_EQ(SEVM_GetMemSlotCount(C), slots); /* the callbacks leave nothing behind */
    CHECK_EQ(SYS("ffi.free_closure", f), 0);

    f = closure("mixed", I8, T(I8, U8, I16, U16, I32_, U32, I64_, U64, F32, F64));
    CHECK_EQ(CALL(BIND("call_mixed", I32_, T(U64)), f), 115); /* -141 as int8 */
    SYS("ffi.free_closure", f);
    f = closure("many", I64_, T(I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_, I64_,
                                I64_, I64_, I64_, I64_));
    CHECK_EQ(CALL(BIND("call_many", I64_, T(U64)), f), 1 + 15 + 16 + 1000 + 20000);
    SYS("ffi.free_closure", f);
    f = closure("half", F64, T(F64));
    CHECK_EQ(CALL(BIND("apply", F64, T(U64, F64)), f, real(5)), real(3.5));
    SYS("ffi.free_closure", f);
}

static void test_native_threads(void)
{
    uint64_t f = closure("thread_id", I64_, T(I64_)), call = BIND("call_on_thread", I64_, T(U64, I64_));
    uint32_t slots = SEVM_GetMemSlotCount(C);
    int64_t i, r;
    for (i = 1; i < 50; i++) {
        r = CALL(call, f, i);
        CHECK_EQ(r >> 32, i);
        CHECK((r & 0xFFFFFFFF) > 1); /* not the main thread */
    }
    CHECK_EQ(SEVM_GetMemSlotCount(C), slots);
    CHECK_EQ(U.running_threads, 0);
    SYS("ffi.free_closure", f);
    CHECK(U.closures == NULL);
}

static void test_free(void)
{
    uint64_t length = BIND("text_length", I32_, T(P));
    CHECK(length != 0);
    CHECK_EQ(SYS("ffi.free_lib", lib), 0);
}

static void extra(Mod* m)
{
    mod_symbol(m, "constant", SEVM_SYM_GLOBAL, SEVM_SYM_FLAG_EXPORT | SEVM_SYM_FLAG_READONLY, SEVM_NO_INDEX,
               mod_data(m, "four", 5), 5);
    guest_code(m);
}

int main(void)
{
    if (pal_init() < 0)
        return 2;
    extra_code = extra;
    start_urt();
    lib = (uint64_t)SYS("ffi.load_lib", text(getenv("TESTLIB")));
    CHECK(lib != 0);
    RUN(test_types);
    RUN(test_many_arguments);
    RUN(test_pointers);
    RUN(test_failures);
    RUN(test_closures);
    RUN(test_native_threads);
    RUN(test_free);
    stop_urt();
    return TEST_RESULT();
}
