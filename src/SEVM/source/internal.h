#ifndef SEVM_INTERNAL_H
#define SEVM_INTERNAL_H

#include "sevm.h"
#include "sevm_atomic.h"

#define SEVM_DEFAULT_STACK_SIZE 65536u
#define SEVM_DEFAULT_MAX_DEPTH 4096u
#define SEVM_ERROR_SIZE 384
#define SEVM_QUANTUM 1024u /* instructions between safepoints */

/* ---- Little-endian access to unaligned bytes ---------------------------- */

static inline uint16_t sevm_rd16(const uint8_t* p)
{
    return (uint16_t)(p[0] | (uint16_t)(p[1] << 8));
}
static inline uint32_t sevm_rd32(const uint8_t* p)
{
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24);
}
static inline uint64_t sevm_rd64(const uint8_t* p)
{
    return (uint64_t)sevm_rd32(p) | ((uint64_t)sevm_rd32(p + 4) << 32);
}
static inline void sevm_wr16(uint8_t* p, uint16_t v)
{
    p[0] = (uint8_t)v;
    p[1] = (uint8_t)(v >> 8);
}
static inline void sevm_wr32(uint8_t* p, uint32_t v)
{
    sevm_wr16(p, (uint16_t)v);
    sevm_wr16(p + 2, (uint16_t)(v >> 16));
}
static inline void sevm_wr64(uint8_t* p, uint64_t v)
{
    sevm_wr32(p, (uint32_t)v);
    sevm_wr32(p + 4, (uint32_t)(v >> 32));
}

/* ---- Memory table -------------------------------------------------------- */

typedef enum { SEVM_KIND_HEAP, SEVM_KIND_MAPPED, SEVM_KIND_CODE, SEVM_KIND_DATA } sevm_kind;

/* Immutable while published, except `pins`, the retirement fields and `mark`,
 * which are only touched with the VM lock held. */
struct SEVMPin {
    uint8_t* base;
    uint32_t size;
    uint32_t slot;
    sevm_kind kind;
#ifndef SEVM_NO_GC
    uint32_t mark; /* 0: the collector does not own the block */
#endif
    SEVMModule* module; /* CODE and DATA */
    union {
        SEVM_FreeMemHandler handler; /* MAPPED */
        uint64_t layout;             /* HEAP with a mark: MemPtr */
    } u;
    uint32_t pins;
    uint32_t epoch;
    int retired;
    int release_slot; /* the id becomes free together with the memory */
    SEVMPin* next_retired; /* the collector uses it for published blocks */
#ifndef SEVM_NO_GC
    SEVMPin* prev_found; /* the other direction of the collector's list */
    int found;           /* marked, but its references were not all followed */
#endif
};
typedef struct SEVMPin sevm_block;

#define SEVM_LEAF_BITS 10u
#define SEVM_MID_BITS 12u
#define SEVM_ROOT_BITS 10u
#define SEVM_LEAF_SIZE (1u << SEVM_LEAF_BITS)
#define SEVM_MID_SIZE (1u << SEVM_MID_BITS)
#define SEVM_ROOT_SIZE (1u << SEVM_ROOT_BITS)

typedef struct {
    sevm_block* blocks[SEVM_LEAF_SIZE];
    uint32_t next_free[SEVM_LEAF_SIZE];
} sevm_leaf;
typedef struct {
    sevm_leaf* leaves[SEVM_MID_SIZE];
} sevm_mid;

/* ---- Modules -------------------------------------------------------------- */

typedef struct {
    uint32_t start, end;
} sevm_range;

typedef struct sevm_native sevm_native;

typedef struct {
    const char* name;
    uint16_t type;
    uint16_t flags;
    uint32_t lib_index;
    uint64_t offset; /* at rest */
    uint64_t size;
    uint64_t address; /* resolved MemPtr; 0 for libraries and natives */
    SEVMModule* target;
    const sevm_native* native;
} sevm_symbol;

struct SEVMModule {
    SEVM* vm;
    char* name;
    uint8_t* code;
    uint32_t code_length;
    uint8_t* data;
    uint32_t data_length;
    uint8_t* names; /* host-owned copy of the data section holding symbol names */
    sevm_symbol* symbols;
    uint32_t symbol_count;
    uint8_t* relocs;
    uint32_t reloc_count;
    sevm_range* readonly;
    uint32_t readonly_count;
    uint32_t code_slot, data_slot;
    uint32_t entry_symbol;
    SEVMModule* next;
};

/* ---- VM and CPU ------------------------------------------------------------ */

typedef struct {
    uint32_t key; /* ns << 16 | fn; 0 is never valid because ns 0 is reserved */
    SEVM_HostFunc handler;
    void* user;
} sevm_syscall;

struct sevm_native {
    char* library;
    char* name;
    SEVM_HostFunc handler;
    void* user;
    sevm_native* next;
};

/* ---- Garbage collector ------------------------------------------------------- */

#ifndef SEVM_NO_GC
/* What a block costs besides its bytes, roughly. */
#define SEVM_GC_OVERHEAD 64u

typedef struct {
    uint64_t address, layout;
} sevm_root;
typedef struct {
    uint64_t value;
    uint32_t next, used;
} sevm_handle;

typedef enum { SEVM_GC_IDLE, SEVM_GC_MARKING, SEVM_GC_SWEEPING } sevm_gc_phase;

/* Guarded by the VM lock. */
typedef struct {
    int enabled;   /* never changes while a CPU runs */
    uint32_t mark; /* of objects that the last collection found, and of new ones */
    sevm_gc_phase phase;
    uint32_t marking;    /* atomic, written while no other CPU runs: stores need sevm_gc_overwrite */
    sevm_block* found;   /* linked by next_retired and prev_found */
    sevm_block* partial; /* an object that is not in the list, because it is looked at now */
    uint64_t partial_at; /* its next element, or UINT64_MAX for the beginning */
    uint32_t sweep_slot;
    uint64_t work;     /* of each step inside of an allocation; 0: they collect in one go */
    uint64_t debt;     /* bytes allocated since the last step */
    uint64_t finish_at; /* a collection in progress must not let the heap grow further */
    uint64_t base;     /* bytes that the last collection found in use */
    uint64_t fresh;    /* bytes of objects that are newer than the collection in progress */
    int stress;
    uint32_t stopping; /* atomic, written under the lock: all CPUs wait until this is 0 */
    uint64_t bytes, objects, collections; /* bytes: with SEVM_GC_OVERHEAD */
    uint64_t threshold, minimum, growth, stack_size;
    sevm_root* roots;
    uint32_t root_count, root_capacity;
    sevm_handle* handles;
    uint32_t handle_count, handle_capacity, free_handle;
} sevm_gc;
#endif

typedef struct sevm_frame sevm_frame;
struct sevm_frame {
    uint64_t r[256];
    SEVMModule* module; /* NULL: host frame */
    uint32_t pc;
    uint8_t ret_reg;
    uint8_t barrier; /* RET leaves the current interpreter loop */
    uint8_t handler_reg;
    uint32_t handler; /* where an exception continues, plus 1; 0: nowhere */
    uint32_t depth;
    sevm_frame* prev;
    sevm_frame* next; /* cached frame, reused by the next call */
};

/* THROWING: from SEVM_Throw until the host function returns. */
typedef enum { SEVM_CPU_IDLE, SEVM_CPU_ACTIVE, SEVM_CPU_TRAPPED, SEVM_CPU_THROWING } sevm_cpu_state;

/* The last exception of the host, or one that nothing caught. */
typedef struct {
    char* text; /* type and message, each with a NUL; NULL if there was none */
    size_t type_length, message_length;
    int uncaught;
} sevm_thrown;

#ifndef SEVM_NO_SCHEDULER
/* Emulated threads, see sched.c. */
typedef struct sevm_object sevm_object;
typedef struct sevm_wait {
    uint8_t kind;    /* 0: does not wait */
    uint8_t granted; /* it is over */
    uint32_t count;  /* of a recursive mutex that a condition gives back */
    sevm_object *on, *mutex;
    uint64_t since;
    int64_t deadline;
    int64_t result;
    uint64_t out; /* join: where the result goes */
} sevm_wait;

typedef struct sevm_tls {
    int32_t key;
    uint64_t value;
} sevm_tls;

typedef struct sevm_threads {
    int enabled;
    SEVM_ThreadConfig config;
    struct sevm_object_slot {
        sevm_object* object;
        uint32_t generation, next_free;
    }* slots;
    uint32_t slot_count, free_slot;
    uint32_t count; /* threads of the guest that did not end */
    uint64_t next_wait;
    SEVMCpu* cursor; /* the next one in the current round */
    uint32_t loops;  /* that are running, one inside of the other */
    int ending;
    int64_t end_code;
} sevm_threads;
#endif

struct SEVMCpu {
    SEVM* vm;
    sevm_frame* host;
    sevm_frame* frame;
    uint8_t* stack;
    uint32_t stack_size;
    sevm_cpu_state state;
    uint32_t run_depth;      /* nested interpreter loops */
    uint32_t observed_epoch; /* guarded by the VM lock */
    int running;             /* guarded by the VM lock: may hold raw pointers */
    int blocking;
    int no_yield;
    uint64_t nested_result;
    int64_t exit_code;
    SEVM_Status status;
    void* user;
    sevm_thrown thrown;
#ifndef SEVM_NO_GC
    uint64_t gc_stack; /* MemPtr of the shadow stack; written under the VM lock */
    /* Guarded by the VM lock. */
    int parked;  /* waits for a collection, without raw pointers */
    int in_call; /* its frames are complete, and their registers can have references */
#endif
#ifndef SEVM_NO_SCHEDULER
    uint64_t serial;     /* grows along the list of CPUs, never used again */
    sevm_object* thread; /* NULL: a CPU of the host that never needed an id */
    int guest_thread;    /* belongs to the scheduler */
    sevm_wait wait;
    sevm_tls* tls;
    uint32_t tls_count;
#endif
    SEVMCpu *prev, *next;
    char error[SEVM_ERROR_SIZE];
};

struct SEVM {
    SEVM_Config config;
    void* mutex;
    sevm_mid* root[SEVM_ROOT_SIZE];
    uint32_t next_slot;
    uint32_t free_head, free_tail, free_count;
    uint32_t slot_count;
    size_t memory_used; /* cost of the heap blocks; guarded by the lock */
    uint32_t module_slot_floor; /* lowest id used by modules */
    uint32_t epoch;             /* atomic read, written under the lock */
    sevm_block* retired;
    SEVMModule *modules, *modules_tail;
    SEVMCpu *cpus, *last_cpu;
    sevm_syscall* syscalls;
    uint32_t syscall_capacity, syscall_used;
    sevm_native* natives;
    SEVM_PanicHandler panic;
    void* panic_user;
    SEVM_ModuleResolver resolver;
    void* resolver_user;
    SEVM_SignatureVerifier verifier;
    void* verifier_user;
    int allow_unverified;
    uint32_t stop; /* atomic */
    int64_t stop_code;
#ifndef SEVM_NO_GC
    sevm_gc gc;
#endif
#ifndef SEVM_NO_SCHEDULER
    sevm_threads threads;
    uint64_t next_serial;
#endif
    char error[SEVM_ERROR_SIZE];
};

/* vm.c */
void* sevm_alloc(SEVM* vm, size_t size);
void* sevm_calloc(SEVM* vm, size_t size);
void sevm_free(SEVM* vm, void* ptr);
void sevm_lock(SEVM* vm);
void sevm_unlock(SEVM* vm);
SEVM_Status sevm_vm_error(SEVM* vm, SEVM_Status status, const char* format, ...);
SEVM_Status sevm_cpu_error(SEVMCpu* cpu, SEVM_Status status, const char* format, ...);
SEVM_Status sevm_add_trace(SEVM* vm);
const sevm_syscall* sevm_find_syscall(const SEVM* vm, uint32_t key);

/* memory.c */
/* Returns the host address of [ptr, ptr + length) or NULL with *status set. */
uint8_t* sevm_access(SEVMCpu* cpu, uint64_t ptr, uint64_t length, int write, SEVM_Status* status);
sevm_block* sevm_lookup(const SEVM* vm, uint32_t slot);
SEVM_Status sevm_publish(SEVM* vm, uint32_t slot, sevm_kind kind, uint8_t* base, uint32_t size,
                         SEVMModule* module, SEVM_FreeMemHandler handler);
void sevm_withdraw_now(SEVM* vm, uint32_t slot);
uint64_t sevm_mem_alloc(SEVM* vm, uint64_t size);
/* `cpu` (may be NULL) holds no raw guest pointers at this moment. */
SEVM_Status sevm_mem_free(SEVM* vm, SEVMCpu* cpu, uint64_t ptr);
SEVM_Status sevm_mem_realloc(SEVM* vm, SEVMCpu* cpu, uint64_t ptr, uint64_t size, uint64_t* out);
#ifndef SEVM_NO_GC
/* Lock held. Returns 0 if the block would exceed the memory limit. */
int sevm_charge(SEVM* vm, uint64_t size);
/* After sevm_charge, without the lock. The block belongs to the collector. */
uint64_t sevm_mem_alloc_charged(SEVM* vm, uint64_t size, uint64_t layout);
/* Lock held. Retires objects without the current mark, from gc.sweep_slot on, until all are done or
 * `*work` is used up. The result goes to sevm_release after unlocking. */
sevm_block* sevm_sweep(SEVM* vm, SEVMCpu* cpu, uint64_t* work);
/* gc.c. Lock held. While objects are being marked, call this before `length` bytes of an object change. */
void sevm_gc_overwrite(SEVM* vm, sevm_block* b, uint64_t offset, uint64_t length);
/* The same before an object goes, and when `to` takes the place of `from`. */
void sevm_gc_forget(SEVM* vm, sevm_block* b);
void sevm_gc_replace(SEVM* vm, sevm_block* from, sevm_block* to);
void sevm_release(SEVM* vm, sevm_block* list);
/* Lock held, but free while waiting. The CPU holds no raw guest pointers, and all its references are
 * in registers or in guest memory. After the first two, no other CPU stops the rest. */
void sevm_await_collection(SEVMCpu* cpu);
void sevm_stop_others(SEVMCpu* cpu);
void sevm_continue_others(SEVM* vm);
#define SEVM_STOPPING(vm) sevm_load_u32(&(vm)->gc.stopping)
#else
#define SEVM_STOPPING(vm) 0
#endif
void sevm_safepoint(SEVMCpu* cpu);
void sevm_set_running(SEVMCpu* cpu, int running);
void sevm_memory_destroy(SEVM* vm);

/* loader.c */
void sevm_module_destroy(SEVMModule* module);

/* ops_math.c: return 0 if the combination is illegal, 2 for a division by zero */
int sevm_math2(uint8_t op, uint8_t dtype, uint64_t l, uint64_t r, uint64_t* out);
int sevm_math1(uint8_t op, uint8_t dtype, uint64_t v, uint64_t* out);
int sevm_convert(uint8_t from, uint8_t to, uint64_t v, uint64_t* out);
int sevm_compare(uint8_t op, uint8_t dtype, uint64_t l, uint64_t r, uint64_t* out);
uint64_t sevm_canonical(uint8_t dtype, uint64_t v);
uint32_t sevm_dtype_size(uint8_t dtype); /* 0 for void and invalid codes */

/* interp.c */
SEVM_Status sevm_trap(SEVMCpu* cpu, SEVM_Status status, const char* format, ...);
SEVM_Status sevm_push_frame(SEVMCpu* cpu, SEVMModule* module, uint32_t pc, const uint64_t* args,
                            uint32_t arg_count, uint8_t ret_reg, uint8_t barrier);
SEVM_Status sevm_interpret(SEVMCpu* cpu, uint64_t limit);
void sevm_unwind(SEVMCpu* cpu);
/* exceptions.c. SEVM_OK: go on with the current frame and its pc, otherwise the CPU trapped. */
SEVM_Status sevm_exception(SEVMCpu* cpu, const uint8_t* ip);
SEVM_Status sevm_access_failed(SEVMCpu* cpu, SEVM_Status s, const char* what, uint64_t ptr, uint64_t length);
SEVM_Status sevm_call_failed(SEVMCpu* cpu, uint64_t ptr);
SEVM_Status sevm_math2_failed(SEVMCpu* cpu, const uint8_t* ip, int result);
/* After a host function that left the CPU trapped or throwing. */
SEVM_Status sevm_host_failed(SEVMCpu* cpu);
/* Copies both texts. Returns 0 without memory. */
int sevm_set_thrown(SEVMCpu* cpu, const char* type, size_t type_length, const char* message,
                    size_t message_length, int uncaught);
SEVM_Status sevm_finish(SEVMCpu* cpu, uint64_t value); /* SEVM_HALTED */
/* Runs the loop with the CPU marked as running. 0: no limit. */
SEVM_Status sevm_run(SEVMCpu* cpu, uint64_t limit, int no_yield);

#ifndef SEVM_NO_SCHEDULER
/* sched.c */
/* Runs a call that has begun, and the threads of the guest, until it ends. */
SEVM_Status sevm_run_with_threads(SEVMCpu* cpu);
int sevm_ready(SEVMCpu* cpu);           /* 0: it still waits */
void sevm_stop_waiting(SEVMCpu* cpu);   /* the call is given up */
void sevm_thread_gone(SEVMCpu* cpu);    /* before it leaves the list */
void sevm_threads_destroy(SEVM* vm);    /* after all CPUs */
#endif

#endif
