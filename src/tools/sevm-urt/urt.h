/* Internal interface of sevm-urt. */
#ifndef SEVM_URT_H
#define SEVM_URT_H

#include "pal/pal.h"
#include "sevm.h"

#define URT_EXIT_TRAP 134
#define URT_EXIT_USAGE 126
#define URT_MAX_HOLDS 8

typedef struct urt urt;
typedef struct urt_thread urt_thread;
typedef struct urt_call urt_call;

/* Returns the result, or anything after urt_trap. */
typedef int64_t (*urt_func)(urt_call* c);

typedef struct urt_syscall {
    uint16_t ns, fn;
    uint8_t argc; /* URT_ANY_ARGC: not checked */
    const char* name;
    urt_func func;
} urt_syscall;
#define URT_ANY_ARGC 255

typedef struct urt_options {
    const char** lib_paths;
    size_t lib_path_count;
    uint32_t stack_size, max_depth;
    int trace, allow_ffi, allow_unverified, no_native_gc;
} urt_options;

/* ---- Descriptors ------------------------------------------------------------ */

typedef struct urt_file {
    int refs; /* protected by urt.files_lock */
    pal_file* pal;
    pal_mutex* dir_lock; /* directories: serialises readdir */
    pal_text pending;    /* directories: a name that did not fit */
} urt_file;

/* ---- Objects with handles --------------------------------------------------------- */

typedef enum { OBJ_ANY, OBJ_THREAD, OBJ_MUTEX, OBJ_COND, OBJ_RWLOCK, OBJ_SEM, OBJ_TLS,
               OBJ_LIBRARY, OBJ_FUNCTION } obj_kind;

typedef struct urt_object {
    obj_kind kind;
    int32_t handle;
    uint32_t users; /* calls working with it now, protected by urt.objects_lock */
} urt_object;

#define URT_TLS_INITIAL 16
typedef struct urt_tls_value {
    int32_t key;
    uint64_t value;
} urt_tls_value;

struct urt_thread {
    urt_object object;
    urt* u;
    SEVMCpu* cpu;
    int64_t result;
    int done, detached, joining; /* protected by urt.threads_lock */
    uint32_t native_calls;       /* guest code called back by native code */
    urt_tls_value* tls;          /* only used by the thread itself */
    uint32_t tls_count;
};

struct urt {
    SEVM* vm;
    urt_options options;
    const char* const* args; /* of the guest */
    int arg_count;
    char* program_dir;

    pal_mutex* files_lock;
    urt_file** files;
    uint32_t file_count;

    pal_mutex* objects_lock;
    struct urt_slot {
        urt_object* object;
        uint32_t generation, next_free;
    }* slots;
    uint32_t slot_count, free_slot;

    pal_mutex* threads_lock;
    pal_cond* threads_changed;
    uint32_t running_threads; /* besides the main thread */
    urt_thread* main_thread;

    pal_mutex* die_lock; /* only the first trap is reported */
    pal_mutex* env_lock;
    pal_mutex* children_lock;
    struct urt_child* children;
    struct urt_closure* closures; /* protected by objects_lock */
};

/* One running syscall. Everything it holds is released after the handler. */
struct urt_call {
    SEVMCpu* cpu;
    urt* u;
    urt_thread* self;
    const uint64_t* a;
    uint8_t argc;
    uint8_t blocking;
    uint8_t halt; /* end this thread with the result as its value */
    SEVM_Status status; /* not SEVM_OK: trapped */
    int64_t err;        /* what to return after a helper failed */
    int pin_count, mem_count, file_count;
    SEVMPin* pins[URT_MAX_HOLDS];
    void* mem[URT_MAX_HOLDS];
    urt_file* files[URT_MAX_HOLDS];
};

/* ---- host.c --------------------------------------------------------------------------- */

int urt_run(const urt_options* options, const char* program, const char* const* args, int arg_count,
            int64_t* exit_code);
/* The parts of urt_run: `u` is zeroed except for options, args and program_dir.
 * Returns 0 if memory is short. urt_free is needed in any case. */
int urt_init(urt* u);
void urt_free(urt* u);
/* Prints the message and the stack trace, then ends the process. */
void urt_die(SEVMCpu* cpu, SEVM_Status status, const char* message);

extern const urt_syscall urt_core_calls[], urt_io_calls[], urt_fs_calls[], urt_process_calls[],
    urt_time_calls[], urt_thread_calls[], urt_atomic_calls[], urt_net_calls[], urt_info_calls[],
    urt_ffi_calls[];
extern const char urt_version[];

/* ---- guestmem.c ------------------------------------------------------------------------- */
/* Helpers returning a pointer give NULL on failure: return c->err then. */

int64_t urt_trap(urt_call* c, const char* format, ...);
const void* urt_in(urt_call* c, uint64_t ptr, uint64_t length);
void* urt_out(urt_call* c, uint64_t ptr, uint64_t length);
/* Argument i is the pointer, i + 1 the length. The result is NUL-terminated. */
const char* urt_string(urt_call* c, int i);
const char* urt_string_at(urt_call* c, uint64_t ptr, uint64_t length);
/* Argument i is the buffer, i + 1 the capacity. Returns the result of the syscall. */
int64_t urt_out_string(urt_call* c, int i, const char* s, size_t n);
/* The same for the result of a PAL function. Frees the text. */
int64_t urt_out_text(urt_call* c, int i, int64_t result, pal_text* t);
void* urt_keep(urt_call* c, void* malloced); /* freed after the call; NULL stays NULL */
void urt_block(urt_call* c);
void urt_unblock(urt_call* c);
void urt_release(urt_call* c);

static inline uint32_t urt_rd32(const uint8_t* p)
{
    return (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24;
}
static inline uint64_t urt_rd64(const uint8_t* p)
{
    return (uint64_t)urt_rd32(p + 4) << 32 | urt_rd32(p);
}
static inline void urt_wr16(uint8_t* p, uint16_t v)
{
    p[0] = (uint8_t)v;
    p[1] = (uint8_t)(v >> 8);
}
static inline void urt_wr32(uint8_t* p, uint32_t v)
{
    urt_wr16(p, (uint16_t)v);
    urt_wr16(p + 2, (uint16_t)(v >> 16));
}
static inline void urt_wr64(uint8_t* p, uint64_t v)
{
    urt_wr32(p, (uint32_t)v);
    urt_wr32(p + 4, (uint32_t)(v >> 32));
}

/* ---- fdtable.c ------------------------------------------------------------------------------ */

int urt_files_init(urt* u);
void urt_files_free(urt* u);
/* The file stays open until the call ends, even if another thread closes it. */
pal_file* urt_file_of(urt_call* c, uint64_t fd);
urt_file* urt_file_get(urt_call* c, uint64_t fd);
urt_file* urt_file_ref(urt* u, uint64_t fd); /* release with urt_file_unref; NULL: none */
/* Takes ownership of `f`, also on failure. Returns the descriptor. */
int64_t urt_file_add(urt* u, pal_file* f);
int64_t urt_file_close(urt* u, uint64_t fd);
int64_t urt_file_dup(urt* u, uint64_t fd);
int64_t urt_file_dup2(urt* u, uint64_t from, uint64_t to);
void urt_file_unref(urt* u, urt_file* f);

/* ---- objects.c --------------------------------------------------------------------------------- */

int32_t urt_object_add(urt* u, urt_object* o, obj_kind kind); /* handle or -errno */
urt_object* urt_object_use(urt* u, uint64_t handle, obj_kind kind); /* NULL: no such object */
void urt_object_done(urt* u, urt_object* o);
/* Takes it out of the table. -U_EINVAL: none, -U_EBUSY: in use by another call. */
int urt_object_remove(urt* u, uint64_t handle, obj_kind kind, urt_object** out);
urt_object* urt_object_any(urt* u); /* any remaining one, for the cleanup */

/* ---- sys_thread.c, sys_process.c, sys_ffi.c ------------------------------------------------------------------ */

urt_thread* urt_thread_new(urt* u, SEVMCpu* cpu, int* error);
void urt_thread_free(urt_thread* t);
void urt_objects_free(urt* u);
void urt_children_free(urt* u);
void urt_library_free(urt_object* o); /* sys_ffi.c, also for functions */

#endif
