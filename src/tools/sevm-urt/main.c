#include "urt.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static const char usage[] =
    "usage: sevm-urt [options] <program.sevm> [arguments...]\n"
    "  --lib-path <dir>               also look for modules here; can be repeated\n"
    "  --stack-size <bytes>           slot 1 of each thread, default 65536\n"
    "  --max-depth <n>                nested calls, default 4096\n"
    "  --allow-unverified-signature   run signed modules without checking the signature\n"
    "  --allow-ffi                    let programs load and call native libraries\n"
    "  --no-native-gc                 leave garbage collection to sevmgc.sevm\n"
    "  --trace                        print every syscall to stderr\n"
    "  --version\n"
    "  --help\n";

static int fail(const char* what, const char* arg)
{
    fprintf(stderr, "sevm-urt: %s%s\n%s", what, arg, usage);
    return URT_EXIT_USAGE;
}

static int number(const char* s, uint32_t* out)
{
    uint64_t v = 0;
    if (!*s)
        return 0;
    for (; *s; s++) {
        if (*s < '0' || *s > '9' || (v = v * 10 + (uint64_t)(*s - '0')) > UINT32_MAX)
            return 0;
    }
    *out = (uint32_t)v;
    return v != 0;
}

static int run(int argc, char** argv)
{
    urt_options o;
    int i;
    int64_t code = 0;
    memset(&o, 0, sizeof o);
    o.lib_paths = (const char**)calloc((size_t)argc, sizeof *o.lib_paths);
    if (!o.lib_paths)
        return URT_EXIT_USAGE;
    for (i = 1; i < argc && argv[i][0] == '-'; i++) {
        const char *a = argv[i], *value = i + 1 < argc ? argv[i + 1] : "";
        int ok = 1;
        if (!strcmp(a, "--version") || !strcmp(a, "--help")) {
            printf("%s\n", a[2] == 'v' ? urt_version : usage);
            free(o.lib_paths);
            return 0;
        }
        if (!strcmp(a, "--trace"))
            o.trace = pal_trace = 1;
        else if (!strcmp(a, "--no-native-gc"))
            o.no_native_gc = 1;
        else if (!strcmp(a, "--allow-ffi"))
            o.allow_ffi = 1;
        else if (!strcmp(a, "--allow-unverified-signature"))
            o.allow_unverified = 1;
        else if (!strcmp(a, "--lib-path")) {
            ok = *value != 0;
            o.lib_paths[o.lib_path_count++] = value;
            i++;
        } else if (!strcmp(a, "--stack-size")) {
            ok = number(value, &o.stack_size);
            i++;
        } else if (!strcmp(a, "--max-depth")) {
            ok = number(value, &o.max_depth);
            i++;
        } else {
            free(o.lib_paths);
            return fail("unknown option ", a);
        }
        if (!ok) {
            free(o.lib_paths);
            return fail("missing or invalid value for ", a);
        }
    }
    if (i >= argc) {
        free(o.lib_paths);
        return fail("no program given", "");
    }
    if (!urt_run(&o, argv[i], (const char* const*)argv + i + 1, argc - i - 1, &code))
        code = URT_EXIT_USAGE;
    free(o.lib_paths);
    return pal_exit_code(code);
}

int main(int argc, char** argv)
{
    char** args;
    int code;
    if (pal_init() < 0)
        return URT_EXIT_USAGE;
    args = pal_arguments(&argc, argv);
    code = args ? run(argc, args) : URT_EXIT_USAGE;
    if (args != argv)
        pal_free_list(args);
    pal_restore();
    return code;
}
