#include "internal.h"

#include <math.h>
#include <string.h>

uint32_t sevm_dtype_size(uint8_t dtype)
{
    static const uint8_t sizes[] = { 0, 1, 2, 4, 8, 1, 2, 4, 8, 4, 8, 8 };
    return dtype < sizeof sizes ? sizes[dtype] : 0;
}

static uint64_t sign_extend(uint64_t v, unsigned bits)
{
    uint64_t sign = (uint64_t)1 << (bits - 1);
    v &= (sign << 1) - 1;
    return (v ^ sign) - sign;
}

uint64_t sevm_canonical(uint8_t dtype, uint64_t v)
{
    switch (dtype) {
    case SEVM_T_INT8: return sign_extend(v, 8);
    case SEVM_T_INT16: return sign_extend(v, 16);
    case SEVM_T_INT32: return sign_extend(v, 32);
    case SEVM_T_UINT8: return v & 0xFFu;
    case SEVM_T_UINT16: return v & 0xFFFFu;
    case SEVM_T_UINT32:
    case SEVM_T_SINGLE: return v & 0xFFFFFFFFu;
    default: return v;
    }
}

static float as_float(uint64_t v)
{
    uint32_t bits = (uint32_t)v;
    float f;
    memcpy(&f, &bits, sizeof f);
    return f;
}
static uint64_t from_float(float f)
{
    uint32_t bits;
    memcpy(&bits, &f, sizeof bits);
    return bits;
}
static double as_double(uint64_t v)
{
    double d;
    memcpy(&d, &v, sizeof d);
    return d;
}
static uint64_t from_double(double d)
{
    uint64_t bits;
    memcpy(&bits, &d, sizeof bits);
    return bits;
}

static int is_signed(uint8_t t)
{
    return t >= SEVM_T_INT8 && t <= SEVM_T_INT64;
}
static int is_integer(uint8_t t)
{
    return t >= SEVM_T_INT8 && t <= SEVM_T_UINT64;
}

/* Two's complement reinterpretation without implementation-defined casts. */
static int64_t to_signed(uint64_t v)
{
    int64_t s;
    memcpy(&s, &v, sizeof s);
    return s;
}

static uint64_t ipow(uint64_t base, uint64_t exponent)
{
    uint64_t result = 1;
    while (exponent) {
        if (exponent & 1)
            result *= base;
        base *= base;
        exponent >>= 1;
    }
    return result;
}

/* l and r are canonical, so signed values can be handled as int64. */
static int int_math2(uint8_t op, uint8_t t, uint64_t l, uint64_t r, uint64_t* out)
{
    unsigned bits = sevm_dtype_size(t) * 8, shift = (unsigned)r & (bits - 1);
    int sgn = is_signed(t);
    uint64_t v;
    switch (op) {
    case SEVM_M2_ADD: v = l + r; break;
    case SEVM_M2_SUB: v = l - r; break;
    case SEVM_M2_MUL: v = l * r; break;
    case SEVM_M2_DIV:
    case SEVM_M2_MOD:
        if (r == 0)
            return 2;
        if (!sgn) {
            v = op == SEVM_M2_DIV ? l / r : l % r;
        } else if (r == UINT64_MAX) { /* -1: avoids the overflow of MIN / -1 */
            v = op == SEVM_M2_DIV ? 0 - l : 0;
        } else {
            int64_t a = to_signed(l), b = to_signed(r);
            v = (uint64_t)(op == SEVM_M2_DIV ? a / b : a % b);
        }
        break;
    case SEVM_M2_POW:
        if (sgn && to_signed(r) < 0) {
            if (l == 0)
                return 2;
            v = l == 1 ? 1 : l == UINT64_MAX ? ((r & 1) ? UINT64_MAX : 1) : 0;
        } else {
            v = ipow(l, r);
        }
        break;
    case SEVM_M2_MAX: v = (sgn ? to_signed(l) > to_signed(r) : l > r) ? l : r; break;
    case SEVM_M2_MIN: v = (sgn ? to_signed(l) < to_signed(r) : l < r) ? l : r; break;
    case SEVM_M2_AND: v = l & r; break;
    case SEVM_M2_OR: v = l | r; break;
    case SEVM_M2_XOR: v = l ^ r; break;
    case SEVM_M2_SHL: v = l << shift; break;
    case SEVM_M2_SHR:
        v = l >> shift;
        if (sgn && (l >> 63) && shift)
            v |= ~(uint64_t)0 << (64 - shift);
        break;
    default: return 0;
    }
    *out = sevm_canonical(t, v);
    return 1;
}

int sevm_math2(uint8_t op, uint8_t t, uint64_t l, uint64_t r, uint64_t* out)
{
    if (is_integer(t))
        return int_math2(op, t, sevm_canonical(t, l), sevm_canonical(t, r), out);
    if (t == SEVM_T_MEMPTR) {
        uint32_t offset = (uint32_t)l;
        if (op == SEVM_M2_ADD)
            offset += (uint32_t)r;
        else if (op == SEVM_M2_SUB)
            offset -= (uint32_t)r;
        else
            return 0;
        *out = (l & 0xFFFFFFFF00000000u) | offset;
        return 1;
    }
    if (t == SEVM_T_DOUBLE) {
        double a = as_double(l), b = as_double(r), v;
        switch (op) {
        case SEVM_M2_ADD: v = a + b; break;
        case SEVM_M2_SUB: v = a - b; break;
        case SEVM_M2_MUL: v = a * b; break;
        case SEVM_M2_DIV: v = a / b; break;
        case SEVM_M2_MOD: v = fmod(a, b); break;
        case SEVM_M2_POW: v = pow(a, b); break;
        case SEVM_M2_ATAN2: v = atan2(a, b); break;
        case SEVM_M2_MAX: v = isnan(a) ? a : isnan(b) ? b : a > b ? a : b; break;
        case SEVM_M2_MIN: v = isnan(a) ? a : isnan(b) ? b : a < b ? a : b; break;
        default: return 0;
        }
        *out = from_double(v);
        return 1;
    }
    if (t == SEVM_T_SINGLE) {
        float a = as_float(l), b = as_float(r), v;
        switch (op) {
        case SEVM_M2_ADD: v = a + b; break;
        case SEVM_M2_SUB: v = a - b; break;
        case SEVM_M2_MUL: v = a * b; break;
        case SEVM_M2_DIV: v = a / b; break;
        case SEVM_M2_MOD: v = fmodf(a, b); break;
        case SEVM_M2_POW: v = powf(a, b); break;
        case SEVM_M2_ATAN2: v = atan2f(a, b); break;
        case SEVM_M2_MAX: v = isnan(a) ? a : isnan(b) ? b : a > b ? a : b; break;
        case SEVM_M2_MIN: v = isnan(a) ? a : isnan(b) ? b : a < b ? a : b; break;
        default: return 0;
        }
        *out = from_float(v);
        return 1;
    }
    return 0;
}

/* Independent of the C rounding mode. */
static double round_even(double v)
{
    double f, diff;
    if (!(fabs(v) < 4503599627370496.0)) /* 2^52: already integral, infinite or NaN */
        return v;
    f = floor(v);
    diff = v - f;
    if (diff > 0.5 || (diff == 0.5 && fmod(f, 2.0) != 0.0))
        f += 1.0;
    return f == 0.0 ? copysign(0.0, v) : f;
}

int sevm_math1(uint8_t op, uint8_t t, uint64_t v, uint64_t* out)
{
    if (is_integer(t)) {
        v = sevm_canonical(t, v);
        switch (op) {
        case SEVM_M1_NEG: v = 0 - v; break;
        case SEVM_M1_ABS: v = is_signed(t) && (v >> 63) ? 0 - v : v; break;
        case SEVM_M1_NOT: v = ~v; break;
        default: return 0;
        }
        *out = sevm_canonical(t, v);
        return 1;
    }
    if (t == SEVM_T_DOUBLE) {
        double d = as_double(v);
        switch (op) {
        case SEVM_M1_NEG: *out = v ^ ((uint64_t)1 << 63); return 1;
        case SEVM_M1_ABS: *out = v & ~((uint64_t)1 << 63); return 1;
        case SEVM_M1_SQRT: d = sqrt(d); break;
        case SEVM_M1_SIN: d = sin(d); break;
        case SEVM_M1_COS: d = cos(d); break;
        case SEVM_M1_TAN: d = tan(d); break;
        case SEVM_M1_FLOOR: d = floor(d); break;
        case SEVM_M1_CEIL: d = ceil(d); break;
        case SEVM_M1_ROUND: d = round_even(d); break;
        default: return 0;
        }
        *out = from_double(d);
        return 1;
    }
    if (t == SEVM_T_SINGLE) {
        float f = as_float(v);
        switch (op) {
        case SEVM_M1_NEG: *out = (v ^ 0x80000000u) & 0xFFFFFFFFu; return 1;
        case SEVM_M1_ABS: *out = v & 0x7FFFFFFFu; return 1;
        case SEVM_M1_SQRT: f = sqrtf(f); break;
        case SEVM_M1_SIN: f = sinf(f); break;
        case SEVM_M1_COS: f = cosf(f); break;
        case SEVM_M1_TAN: f = tanf(f); break;
        case SEVM_M1_FLOOR: f = floorf(f); break;
        case SEVM_M1_CEIL: f = ceilf(f); break;
        case SEVM_M1_ROUND: f = (float)round_even((double)f); break;
        default: return 0;
        }
        *out = from_float(f);
        return 1;
    }
    return 0;
}

static uint64_t float_to_int(double d, uint8_t to)
{
    unsigned bits = sevm_dtype_size(to) * 8;
    if (isnan(d))
        return 0;
    if (is_signed(to)) {
        double limit = ldexp(1.0, (int)bits - 1);
        uint64_t min = ~(uint64_t)0 << (bits - 1);
        if (d >= limit)
            return ~min;
        if (d <= -limit)
            return min;
        return (uint64_t)(int64_t)d;
    }
    if (d <= 0.0)
        return 0;
    if (d >= ldexp(1.0, (int)bits))
        return bits == 64 ? UINT64_MAX : ((uint64_t)1 << bits) - 1;
    return (uint64_t)d;
}

int sevm_convert(uint8_t from, uint8_t to, uint64_t v, uint64_t* out)
{
    if (!sevm_dtype_size(from) || !sevm_dtype_size(to))
        return 0;
    if (from == SEVM_T_MEMPTR)
        from = SEVM_T_UINT64;
    if (to == SEVM_T_MEMPTR)
        to = SEVM_T_UINT64;
    v = sevm_canonical(from, v);
    if (from == SEVM_T_SINGLE || from == SEVM_T_DOUBLE) {
        if (to == from)
            *out = v;
        else if (to == SEVM_T_DOUBLE)
            *out = from_double((double)as_float(v));
        else if (to == SEVM_T_SINGLE)
            *out = from_float((float)as_double(v));
        else
            *out = float_to_int(from == SEVM_T_SINGLE ? (double)as_float(v) : as_double(v), to);
        return 1;
    }
    if (to == SEVM_T_DOUBLE)
        *out = from_double(is_signed(from) ? (double)to_signed(v) : (double)v);
    else if (to == SEVM_T_SINGLE)
        *out = from_float(is_signed(from) ? (float)to_signed(v) : (float)v);
    else
        *out = sevm_canonical(to, v);
    return 1;
}

#define COMPARE(a, b)                               \
    switch (op) {                                   \
    case SEVM_CMP_EQ: *out = (a) == (b); return 1;  \
    case SEVM_CMP_NEQ: *out = (a) != (b); return 1; \
    case SEVM_CMP_LT: *out = (a) < (b); return 1;   \
    case SEVM_CMP_LTE: *out = (a) <= (b); return 1; \
    case SEVM_CMP_GT: *out = (a) > (b); return 1;   \
    case SEVM_CMP_GTE: *out = (a) >= (b); return 1; \
    default: return 0;                              \
    }

int sevm_compare(uint8_t op, uint8_t t, uint64_t l, uint64_t r, uint64_t* out)
{
    if (!sevm_dtype_size(t))
        return 0;
    l = sevm_canonical(t, l);
    r = sevm_canonical(t, r);
    if (is_signed(t)) {
        int64_t a = to_signed(l), b = to_signed(r);
        COMPARE(a, b)
    }
    if (t == SEVM_T_SINGLE) {
        float a = as_float(l), b = as_float(r);
        COMPARE(a, b)
    }
    if (t == SEVM_T_DOUBLE) {
        double a = as_double(l), b = as_double(r);
        COMPARE(a, b)
    }
    COMPARE(l, r)
}
