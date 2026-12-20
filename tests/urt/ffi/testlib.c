/* A native library for the FFI tests. */
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#include <windows.h>
#define EXPORT __declspec(dllexport)
#else
#include <pthread.h>
#define EXPORT __attribute__((visibility("default")))
#endif

#define ADD(name, type) \
    EXPORT type name(type a, type b); \
    EXPORT type name(type a, type b) { return (type)(a + b); }
ADD(add_i8, int8_t)
ADD(add_i16, int16_t)
ADD(add_i32, int32_t)
ADD(add_i64, int64_t)
ADD(add_u8, uint8_t)
ADD(add_u16, uint16_t)
ADD(add_u32, uint32_t)
ADD(add_u64, uint64_t)
ADD(add_f32, float)
ADD(add_f64, double)

static int32_t counter;
EXPORT void count(void);
EXPORT void count(void) { counter++; }
EXPORT int32_t get_count(void);
EXPORT int32_t get_count(void) { return counter; }

/* 1 * a1 + 2 * a2 + ..., so that a wrong order is noticed */
EXPORT int64_t sum14(int64_t a, int32_t b, int8_t c, uint16_t d, int64_t e, int64_t f, int64_t g,
                     int64_t h, int64_t i, int64_t j, int64_t k, int64_t l, int64_t m, int8_t n);
EXPORT int64_t sum14(int64_t a, int32_t b, int8_t c, uint16_t d, int64_t e, int64_t f, int64_t g,
                     int64_t h, int64_t i, int64_t j, int64_t k, int64_t l, int64_t m, int8_t n)
{
    return a + 2 * b + 3 * c + 4 * d + 5 * e + 6 * f + 7 * g + 8 * h + 9 * i + 10 * j + 11 * k + 12 * l +
           13 * m + 14 * n;
}
EXPORT double sum15(double a, float b, double c, double d, double e, double f, double g, double h,
                    double i, double j, double k, double l, double m, double n, float o);
EXPORT double sum15(double a, float b, double c, double d, double e, double f, double g, double h,
                    double i, double j, double k, double l, double m, double n, float o)
{
    return a + 2 * (double)b + 3 * c + 4 * d + 5 * e + 6 * f + 7 * g + 8 * h + 9 * i + 10 * j + 11 * k +
           12 * l + 13 * m + 14 * n + 15 * (double)o;
}
EXPORT double sum30(int32_t a0, double b0, int32_t a1, double b1, int32_t a2, double b2, int32_t a3,
                    double b3, int32_t a4, double b4, int32_t a5, double b5, int32_t a6, double b6,
                    int32_t a7, double b7, int32_t a8, double b8, int32_t a9, double b9, int32_t a10,
                    double b10, int32_t a11, double b11, int32_t a12, double b12, int32_t a13,
                    double b13, int32_t a14, double b14);
EXPORT double sum30(int32_t a0, double b0, int32_t a1, double b1, int32_t a2, double b2, int32_t a3,
                    double b3, int32_t a4, double b4, int32_t a5, double b5, int32_t a6, double b6,
                    int32_t a7, double b7, int32_t a8, double b8, int32_t a9, double b9, int32_t a10,
                    double b10, int32_t a11, double b11, int32_t a12, double b12, int32_t a13,
                    double b13, int32_t a14, double b14)
{
    return a0 + 2 * b0 + 3 * a1 + 4 * b1 + 5 * a2 + 6 * b2 + 7 * a3 + 8 * b3 + 9 * a4 + 10 * b4 + 11 * a5 +
           12 * b5 + 13 * a6 + 14 * b6 + 15 * a7 + 16 * b7 + 17 * a8 + 18 * b8 + 19 * a9 + 20 * b9 +
           21 * a10 + 22 * b10 + 23 * a11 + 24 * b11 + 25 * a12 + 26 * b12 + 27 * a13 + 28 * b13 +
           29 * a14 + 30 * b14;
}

EXPORT int32_t text_length(const char* s);
EXPORT int32_t text_length(const char* s) { return s ? (int32_t)strlen(s) : -1; }
EXPORT void reverse(char* s, int32_t n);
EXPORT void reverse(char* s, int32_t n)
{
    int32_t i;
    for (i = 0; i < n / 2; i++) {
        char t = s[i];
        s[i] = s[n - 1 - i];
        s[n - 1 - i] = t;
    }
}
EXPORT void split(double value, int64_t* whole, double* rest);
EXPORT void split(double value, int64_t* whole, double* rest)
{
    *whole += (int64_t)value;
    *rest = value - (double)(int64_t)value;
}
EXPORT int32_t* new_numbers(int32_t n);
EXPORT int32_t* new_numbers(int32_t n)
{
    int32_t i, *p = (int32_t*)malloc((size_t)n * sizeof *p);
    for (i = 0; p && i < n; i++)
        p[i] = i * i;
    return p;
}
EXPORT void delete_numbers(int32_t* p);
EXPORT void delete_numbers(int32_t* p) { free(p); }

typedef int32_t (*compare_func)(const void*, const void*);
EXPORT void sort_numbers(int32_t* p, int32_t n, compare_func compare);
EXPORT void sort_numbers(int32_t* p, int32_t n, compare_func compare)
{
    qsort(p, (size_t)n, sizeof *p, compare);
}

typedef int8_t (*mixed_func)(int8_t, uint8_t, int16_t, uint16_t, int32_t, uint32_t, int64_t, uint64_t,
                             float, double);
EXPORT int32_t call_mixed(mixed_func f);
EXPORT int32_t call_mixed(mixed_func f) { return f(-1, 2, -3, 4, -5, 6, -7, 8, 9.5f, -10.5); }

typedef int64_t (*many_func)(int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t,
                             int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t, int64_t);
EXPORT int64_t call_many(many_func f);
EXPORT int64_t call_many(many_func f)
{
    return f(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 1000, 20000);
}

typedef double (*real_func)(double);
EXPORT double apply(real_func f, double x);
EXPORT double apply(real_func f, double x) { return f(x) + 1; }

/* Calls f(x) on a thread of this library, and waits for the result. */
typedef int64_t (*unary_func)(int64_t);
typedef struct job { unary_func f; int64_t x; } job;
#ifdef _WIN32
static DWORD WINAPI work(void* arg)
{
    job* j = (job*)arg;
    j->x = j->f(j->x);
    return 0;
}
#else
static void* work(void* arg)
{
    job* j = (job*)arg;
    j->x = j->f(j->x);
    return NULL;
}
#endif
EXPORT int64_t call_on_thread(unary_func f, int64_t x);
EXPORT int64_t call_on_thread(unary_func f, int64_t x)
{
    job j;
    j.f = f;
    j.x = x;
    {
#ifdef _WIN32
        HANDLE t = CreateThread(NULL, 0, work, &j, 0, NULL);
        WaitForSingleObject(t, INFINITE);
        CloseHandle(t);
#else
        pthread_t t;
        pthread_create(&t, NULL, work, &j);
        pthread_join(t, NULL);
#endif
    }
    return j.x;
}
