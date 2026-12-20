/* Minimal test harness: CHECK records failures, TEST_MAIN_END returns them. */
#ifndef SEVM_TEST_H
#define SEVM_TEST_H
#include <stdio.h>
#include <string.h>

static int t_failures;
static int t_checks;

#define CHECK(cond)                                                             \
    do {                                                                        \
        t_checks++;                                                             \
        if (!(cond)) {                                                          \
            t_failures++;                                                       \
            fprintf(stderr, "%s:%d: CHECK failed: %s\n", __FILE__, __LINE__, #cond); \
        }                                                                       \
    } while (0)

#define CHECK_EQ(actual, expected)                                              \
    do {                                                                        \
        long long t_a = (long long)(actual), t_e = (long long)(expected);       \
        t_checks++;                                                             \
        if (t_a != t_e) {                                                       \
            t_failures++;                                                       \
            fprintf(stderr, "%s:%d: %s is %lld, expected %lld\n", __FILE__, __LINE__, \
                    #actual, t_a, t_e);                                         \
        }                                                                       \
    } while (0)

#define CHECK_STR(actual, expected)                                             \
    do {                                                                        \
        const char* t_a = (actual);                                             \
        const char* t_e = (expected);                                           \
        t_checks++;                                                             \
        if (strcmp(t_a, t_e) != 0) {                                            \
            t_failures++;                                                       \
            fprintf(stderr, "%s:%d: %s is \"%s\", expected \"%s\"\n", __FILE__, \
                    __LINE__, #actual, t_a, t_e);                               \
        }                                                                       \
    } while (0)

#define RUN(test)                                                               \
    do {                                                                        \
        int t_before = t_failures;                                              \
        test();                                                                 \
        printf("%s %s\n", t_failures == t_before ? "ok  " : "FAIL", #test);     \
    } while (0)

#define TEST_RESULT()                                                           \
    (printf("%d checks, %d failures\n", t_checks, t_failures), t_failures ? 1 : 0)
#endif
