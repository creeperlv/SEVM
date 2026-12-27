#include "urt.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static const char usage[] =
    "usage: sevm-urt [options] <program.sevm> [arguments...]\n"
    "  --lib-path <dir>               also look for modules here; can be repeated\n"
    "  --stack-size <bytes>           slot 1 of each thread, default 65536\n"
    "  --max-depth <n>                nested calls, default 4096\n"
    "  --root <dir>                   the program sees this directory as /, and no other files\n"
    "  --mount <path>=<dir>           also this directory, as <path>; can be repeated\n"
    "  --memory <path>                files at <path> are only in memory; can be repeated\n"
    "  --emulate-threads              threads take turns on one thread of the system\n"
    "  --gc-work <n>                  collect garbage in steps with this much work, such as 1000\n"
    "  --allow-unverified-signature   run signed modules without checking the signature\n"
    "  --allow-ffi                    let programs load and call native libraries\n"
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

/* The places for files that the options describe. */
typedef struct places {
    SEVMBcl_Mount* mounts;
    char** paths; /* of the options, to free */
    uint32_t count;
} places;

static int64_t add_place(places* p, const char* option, const char* value)
{
    const char* directory = option[2] == 'm' && option[3] == 'e' ? NULL : value;
    size_t n = strlen(value);
    SEVMBcl_FileSystem* fs = NULL;
    char* path;
    int64_t r;
    if (!strcmp(option, "--mount")) {
        directory = strchr(value, '=');
        if (!directory)
            return -U_EINVAL;
        n = (size_t)(directory++ - value);
    } else if (directory) {
        value = "/";
        n = 1;
    }
    path = (char*)malloc(n + 1);
    if (!path)
        return -U_ENOMEM;
    memcpy(path, value, n);
    path[n] = 0;
    r = directory ? SEVMBcl_NewDirectoryFileSystem(directory, 0, &fs) : SEVMBcl_NewMemoryFileSystem(0, &fs);
    if (r < 0) {
        free(path);
        return r;
    }
    p->paths[p->count] = path;
    p->mounts[p->count].path = path;
    p->mounts[p->count++].fs = fs;
    return 0;
}

static void free_places(places* p)
{
    while (p->count) {
        SEVMBcl_FreeFileSystem((SEVMBcl_FileSystem*)(uintptr_t)p->mounts[--p->count].fs);
        free(p->paths[p->count]);
    }
    free(p->mounts);
    free(p->paths);
}

static int run_options(int argc, char** argv, urt_options* o, places* p)
{
    int i;
    int64_t code = 0, r;
    for (i = 1; i < argc && argv[i][0] == '-'; i++) {
        const char *a = argv[i], *value = i + 1 < argc ? argv[i + 1] : "";
        int ok = 1;
        if (!strcmp(a, "--version") || !strcmp(a, "--help")) {
            printf("%s\n", a[2] == 'v' ? urt_version : usage);
            return 0;
        }
        if (!strcmp(a, "--trace"))
            o->trace = pal_trace = 1;
        else if (!strcmp(a, "--emulate-threads"))
            o->emulate_threads = 1;
        else if (!strcmp(a, "--allow-ffi"))
            o->allow_ffi = 1;
        else if (!strcmp(a, "--allow-unverified-signature"))
            o->allow_unverified = 1;
        else if (!strcmp(a, "--lib-path")) {
            ok = *value != 0;
            o->lib_paths[o->lib_path_count++] = value;
            i++;
        } else if (!strcmp(a, "--stack-size")) {
            ok = number(value, &o->stack_size);
            i++;
        } else if (!strcmp(a, "--max-depth")) {
            ok = number(value, &o->max_depth);
            i++;
        } else if (!strcmp(a, "--gc-work")) {
            ok = number(value, &o->gc_work);
            i++;
        } else if (!strcmp(a, "--root") || !strcmp(a, "--mount") || !strcmp(a, "--memory")) {
            r = *value ? add_place(p, a, value) : -U_EINVAL;
            if (r < 0 && r != -U_EINVAL) {
                fprintf(stderr, "sevm-urt: cannot use %s for %s (error %d)\n", value, a, (int)-r);
                return URT_EXIT_USAGE;
            }
            ok = r == 0;
            i++;
        } else {
            return fail("unknown option ", a);
        }
        if (!ok)
            return fail("missing or invalid value for ", a);
    }
    if (i >= argc)
        return fail("no program given", "");
    if (p->count && o->allow_ffi) /* native code sees everything */
        return fail("--allow-ffi cannot be used with ", "--root, --mount and --memory");
    if (o->emulate_threads && o->allow_ffi) /* native code can start threads and call back */
        return fail("--allow-ffi cannot be used with ", "--emulate-threads");
    o->mounts = p->mounts;
    o->mount_count = p->count;
    o->no_processes = p->count != 0;
    r = urt_check_mounts(p->mounts, p->count);
    if (r < 0)
        return fail("--mount and --memory need different paths like /data", "");
    return urt_run(o, argv[i], (const char* const*)argv + i + 1, argc - i - 1, &code) ? pal_exit_code(code)
                                                                                    : URT_EXIT_USAGE;
}

static int run(int argc, char** argv)
{
    urt_options o;
    places p;
    int code = URT_EXIT_USAGE;
    memset(&o, 0, sizeof o);
    memset(&p, 0, sizeof p);
    o.lib_paths = (const char**)calloc((size_t)argc, sizeof *o.lib_paths);
    p.mounts = (SEVMBcl_Mount*)calloc((size_t)argc, sizeof *p.mounts);
    p.paths = (char**)calloc((size_t)argc, sizeof *p.paths);
    if (o.lib_paths && p.mounts && p.paths)
        code = run_options(argc, argv, &o, &p);
    free_places(&p);
    free(o.lib_paths);
    return code;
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
