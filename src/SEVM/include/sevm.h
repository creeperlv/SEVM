/* SEVM - Simple Embeddable VM. Public API. See docs/DESIGN.md. */
#ifndef SEVM_H
#define SEVM_H

#include <stddef.h>
#include <stdint.h>

#if defined(SEVM_STATIC)
#  define SEVM_API
#elif defined(_WIN32)
#  if defined(SEVM_BUILD)
#    define SEVM_API __declspec(dllexport)
#  else
#    define SEVM_API __declspec(dllimport)
#  endif
#elif defined(__GNUC__)
#  define SEVM_API __attribute__((visibility("default")))
#else
#  define SEVM_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define SEVM_VERSION_MAJOR 0
#define SEVM_VERSION_MINOR 1
#define SEVM_VERSION_PATCH 0
#define SEVM_ABI_VERSION 1u
#define SEVM_FORMAT_VERSION 1u

/* ---- Status codes ------------------------------------------------------ */

typedef int32_t SEVM_Status;
enum {
    SEVM_OK = 0,
    SEVM_HALTED = 1,
    SEVM_ERR_INVALID_BINARY = 2,
    SEVM_ERR_INVALID_SIGNATURE = 3,
    SEVM_ERR_UNRESOLVED_SYMBOL = 4,
    SEVM_ERR_OUT_OF_BOUNDS = 5,
    SEVM_ERR_READONLY_WRITE = 6,
    SEVM_ERR_TRAP = 7,
    SEVM_YIELDED = 8,
    SEVM_ERR_OUT_OF_MEMORY = 9,
    SEVM_ERR_INVALID_ARGUMENT = 10
};

/* ---- Data types -------------------------------------------------------- */

enum {
    SEVM_T_VOID = 0x00,
    SEVM_T_INT8 = 0x01,
    SEVM_T_INT16 = 0x02,
    SEVM_T_INT32 = 0x03,
    SEVM_T_INT64 = 0x04,
    SEVM_T_UINT8 = 0x05,
    SEVM_T_UINT16 = 0x06,
    SEVM_T_UINT32 = 0x07,
    SEVM_T_UINT64 = 0x08,
    SEVM_T_SINGLE = 0x09,
    SEVM_T_DOUBLE = 0x0A,
    SEVM_T_MEMPTR = 0x0B
};

/* ---- Instructions ------------------------------------------------------ */

enum {
    SEVM_OP_NOP = 0x00,
    SEVM_OP_MATH2 = 0x01,
    SEVM_OP_MATH1 = 0x02,
    SEVM_OP_CVT = 0x03,
    SEVM_OP_HALT = 0x0F,
    SEVM_OP_MOV = 0x10,
    SEVM_OP_SET = 0x11, /* 16 bytes, all others are 8 */
    SEVM_OP_LOAD_SYM = 0x12,
    SEVM_OP_LOAD = 0x13,
    SEVM_OP_STORE = 0x14,
    SEVM_OP_ALLOC = 0x15,
    SEVM_OP_FREE = 0x16,
    SEVM_OP_MEMCPY = 0x17,
    SEVM_OP_REALLOC = 0x18,
    SEVM_OP_CMP = 0x20,
    SEVM_OP_JMP = 0x21,
    SEVM_OP_JMP_IF = 0x22,
    SEVM_OP_CALL_SYM = 0x23,
    SEVM_OP_CALL_PTR = 0x24,
    SEVM_OP_RET = 0x25,
    SEVM_OP_SYSCALL = 0x26,
    SEVM_OP_SYSCALLT = 0x27,
    SEVM_OP_SYSCALLR = 0x28,
    SEVM_OP_SYSCALLRT = 0x29,
    SEVM_OP_EXC = 0x2A
};

/* Operations of SEVM_OP_EXC, and the numbers that a handler gets for traps of the VM. */
enum {
    SEVM_EXC_HANDLER = 1,
    SEVM_EXC_THROW = 2
};
enum {
    SEVM_EXC_NULL_POINTER = 1,
    SEVM_EXC_DIVIDE_BY_ZERO = 2,
    SEVM_EXC_HOST = 3 /* from SEVM_Throw */
};

enum {
    SEVM_M2_ADD = 0x01, SEVM_M2_SUB, SEVM_M2_MUL, SEVM_M2_DIV, SEVM_M2_MOD,
    SEVM_M2_POW, SEVM_M2_ATAN2, SEVM_M2_MAX, SEVM_M2_MIN, SEVM_M2_AND,
    SEVM_M2_OR, SEVM_M2_XOR, SEVM_M2_SHL, SEVM_M2_SHR
};

enum {
    SEVM_M1_NEG = 0x01, SEVM_M1_ABS, SEVM_M1_NOT, SEVM_M1_SQRT, SEVM_M1_SIN,
    SEVM_M1_COS, SEVM_M1_TAN, SEVM_M1_FLOOR, SEVM_M1_CEIL, SEVM_M1_ROUND
};

enum {
    SEVM_CMP_EQ = 0x01, SEVM_CMP_NEQ, SEVM_CMP_LT, SEVM_CMP_LTE,
    SEVM_CMP_GT, SEVM_CMP_GTE
};

/* ---- Binary format ----------------------------------------------------- */

enum {
    SEVM_SYM_NONE = 0,
    SEVM_SYM_LIBRARY = 1,
    SEVM_SYM_FUNCTION = 2,
    SEVM_SYM_GLOBAL = 3,
    SEVM_SYM_NATIVE = 4
};

enum {
    SEVM_SYM_FLAG_LOCAL = 0x0001,
    SEVM_SYM_FLAG_EXPORT = 0x0002,
    SEVM_SYM_FLAG_IMPORT = 0x0004,
    SEVM_SYM_FLAG_ENTRY = 0x0008,
    SEVM_SYM_FLAG_READONLY = 0x0010
};

#define SEVM_SYMBOL_ENTRY_SIZE 32u
#define SEVM_RELOC_ENTRY_SIZE 12u
#define SEVM_NO_INDEX 0xFFFFFFFFu

/* ---- Memory ------------------------------------------------------------ */

#define SEVM_SLOT_NULL 0u
#define SEVM_SLOT_STACK 1u
#define SEVM_SLOT_FIRST_HEAP 2u

#define SEVM_MAKE_PTR(slot, offset) (((uint64_t)(slot) << 32) | (uint32_t)(offset))
#define SEVM_PTR_SLOT(ptr) ((uint32_t)((uint64_t)(ptr) >> 32))
#define SEVM_PTR_OFFSET(ptr) ((uint32_t)(ptr))

/* ---- Garbage collector --------------------------------------------------- */

/* Syscalls that SEVM_EnableGC adds for guests. */
#define SEVM_GC_NAMESPACE 0x00F0u

enum {
    SEVM_GC_ALLOC = 1, SEVM_GC_REALLOC, SEVM_GC_FREE, SEVM_GC_COLLECT, SEVM_GC_ATTACH,
    SEVM_GC_DETACH, SEVM_GC_RESET, SEVM_GC_ADD_ROOTS, SEVM_GC_HANDLE_NEW,
    SEVM_GC_HANDLE_GET, SEVM_GC_HANDLE_FREE, SEVM_GC_CONFIGURE, SEVM_GC_INFO
};

/* ---- Stack traces and exceptions for guests ----------------------------------- */

/* Syscalls that every VM has: the frames of the calling CPU, the text for an address among them, what
 * SEVM_Throw threw, and the report of an exception that nothing catches. */
#define SEVM_TRACE_NAMESPACE 0x00F1u

enum { SEVM_TRACE_FRAMES = 1, SEVM_TRACE_SYMBOL, SEVM_TRACE_THROWN, SEVM_TRACE_UNCAUGHT };

/* ---- Handles and callbacks --------------------------------------------- */

typedef struct SEVM SEVM;
typedef struct SEVMCpu SEVMCpu;
typedef struct SEVMModule SEVMModule;
typedef struct SEVMPin SEVMPin;

/* Handler for syscalls and SYM_NATIVE functions. Any status other than
 * SEVM_OK, SEVM_YIELDED and SEVM_HALTED makes the calling instruction trap. */
typedef SEVM_Status (*SEVM_HostFunc)(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id,
                                     const uint64_t* args, uint8_t arg_count,
                                     uint64_t* ret, void* user);
typedef void (*SEVM_PanicHandler)(SEVMCpu* cpu, SEVM_Status status, const char* message,
                                  void* user);
typedef void (*SEVM_FreeMemHandler)(void* ptr, uint32_t length);
typedef void (*SEVM_ReleaseModuleFunc)(void* user, const void* bytes, size_t length);
typedef SEVM_Status (*SEVM_ModuleResolver)(void* user, const char* name, const void** bytes,
                                           size_t* length, SEVM_ReleaseModuleFunc* release);
/* Returns non-zero if `signature` is valid for `data`. */
typedef int32_t (*SEVM_SignatureVerifier)(void* user, const void* data, size_t data_length,
                                          const void* signature, size_t signature_length);

/* Zero-initialise, set struct_size, then set what is needed. Zero means default.
 * The mutex hooks must be given all together or not at all. Without them only
 * one CPU of the VM may be used at a time. */
typedef struct SEVM_Config {
    uint32_t struct_size;
    uint32_t stack_size;     /* bytes of slot 1; default 65536 */
    uint32_t max_call_depth; /* default 4096 */
    uint32_t reserved;
    void* user;
    void* (*alloc)(void* user, size_t size);
    void (*free)(void* user, void* ptr);
    void* (*mutex_create)(void* user);
    void (*mutex_destroy)(void* user, void* mutex);
    void (*mutex_lock)(void* user, void* mutex);
    void (*mutex_unlock)(void* user, void* mutex);
    size_t memory_limit; /* bytes in blocks of the guest, with their bookkeeping; default unlimited */
    /* For threads that wait for a garbage collection. Both or none, and only together with the
     * hooks above. Called with the mutex locked. `mutex_wait` unlocks it until `mutex_wake` is
     * called for the same mutex, may return early, and locks it again. `mutex_wake` wakes all
     * threads that wait. Without them, waiting threads use time of the processor. */
    void (*mutex_wait)(void* user, void* mutex);
    void (*mutex_wake)(void* user, void* mutex);
} SEVM_Config;

/* ---- VM ---------------------------------------------------------------- */

SEVM_API const char* SEVM_GetVersion(void);
SEVM_API uint32_t SEVM_GetAbiVersion(void);
SEVM_API const char* SEVM_StatusName(SEVM_Status status);

SEVM_API SEVM_Status SEVM_CreateVM(SEVM** out);
SEVM_API SEVM_Status SEVM_CreateVMEx(const SEVM_Config* config, SEVM** out);
/* Destroys remaining CPUs too. No CPU may be running. */
SEVM_API void SEVM_DestroyVM(SEVM* vm);
SEVM_API const char* SEVM_GetLastError(const SEVM* vm);
SEVM_API void SEVM_SetPanicHandler(SEVM* vm, SEVM_PanicHandler handler, void* user);
SEVM_API void SEVM_SetModuleResolverFunc(SEVM* vm, SEVM_ModuleResolver resolver, void* user);
SEVM_API void SEVM_SetSignatureVerifier(SEVM* vm, SEVM_SignatureVerifier verifier, void* user,
                                        int32_t allow_unverified);
/* A NULL handler removes the entry. Call before any CPU runs. */
SEVM_API SEVM_Status SEVM_SetSyscall(SEVM* vm, uint16_t ns_id, uint16_t fn_id,
                                     SEVM_HostFunc handler, void* user);
SEVM_API SEVM_Status SEVM_RegisterNative(SEVM* vm, const char* library, const char* name,
                                         SEVM_HostFunc handler, void* user);
/* Gives guests a garbage collector inside the VM. Call before any CPU runs. Fails with
 * SEVM_ERR_INVALID_ARGUMENT if the library was built without it (SEVM_NO_GC). */
SEVM_API SEVM_Status SEVM_EnableGC(SEVM* vm);
/* Values for `what`; others give 0. */
enum { SEVM_GC_INFO_BYTES = 1, SEVM_GC_INFO_OBJECTS, SEVM_GC_INFO_COLLECTIONS };
SEVM_API uint64_t SEVM_GetGCInfo(SEVM* vm, uint32_t what);
/* A zeroed object, as gc_alloc makes it for guests. May collect first, so give references that only
 * the host holds a handle before the call. SEVM_ERR_OUT_OF_MEMORY does not trap the CPU. */
SEVM_API SEVM_Status SEVM_AllocGCObject(SEVMCpu* cpu, uint64_t layout, size_t size, uint64_t* out);
/* A handle keeps an object alive for the host. 0 if there is no memory left. */
SEVM_API uint32_t SEVM_NewGCHandle(SEVM* vm, uint64_t ptr);
/* The same, but collects and tries again before it gives up. `ptr` needs no other handle for that.
 * SEVM_ERR_OUT_OF_MEMORY does not trap the CPU. */
SEVM_API SEVM_Status SEVM_AllocGCHandle(SEVMCpu* cpu, uint64_t ptr, uint32_t* out);
SEVM_API uint64_t SEVM_GetGCHandle(SEVM* vm, uint32_t handle); /* the object; 0 for an invalid handle */
SEVM_API SEVM_Status SEVM_FreeGCHandle(SEVM* vm, uint32_t handle);
/* Collects now. The CPU traps if data that the guest gave to the collector is invalid. */
SEVM_API SEVM_Status SEVM_CollectGarbage(SEVMCpu* cpu);
/* Does a part of a collection, for hosts that have time to spare now and then. Begins one if the heap has
 * grown half of the way to the next. `work` limits the length: a unit is 10 to 100 ns, but the first step
 * also looks at the stacks and static data. `*active` becomes 0 if there is nothing more to do now. */
SEVM_API SEVM_Status SEVM_StepGC(SEVMCpu* cpu, uint64_t work, int32_t* active);
/* The options of gc_configure. With SEVM_GC_WORK, allocations collect in steps with this much work, too. */
enum { SEVM_GC_STACK_SIZE = 1, SEVM_GC_MINIMUM, SEVM_GC_GROWTH, SEVM_GC_STRESS, SEVM_GC_WORK };
SEVM_API SEVM_Status SEVM_ConfigureGC(SEVM* vm, uint32_t option, uint64_t value);
/* Call this after a trap, before the CPU is used again. Functions that did not return would
 * otherwise keep their variables, and what these refer to. */
SEVM_API SEVM_Status SEVM_ResetGCStack(SEVMCpu* cpu);
/* Every CPU halts at its next safepoint with this exit code. */
SEVM_API void SEVM_RequestStop(SEVM* vm, int64_t exit_code);

/* ---- Modules ----------------------------------------------------------- */

/* `bytes` can be released after the call. `out` may be NULL. */
SEVM_API SEVM_Status SEVM_LoadModule(SEVM* vm, const void* bytes, size_t length, SEVMModule** out);
SEVM_API const char* SEVM_GetModuleName(const SEVMModule* module);
SEVM_API SEVM_Status SEVM_GetEntryPoint(const SEVMModule* module, uint64_t* out_ptr);
/* Finds an exported function or global as "symbol" or "module!symbol". */
SEVM_API SEVM_Status SEVM_FindSymbol(SEVM* vm, const char* name, uint64_t* out_ptr);

/* ---- CPUs and calls ---------------------------------------------------- */

SEVM_API SEVM_Status SEVM_CreateVM_CPU(SEVM* vm, SEVMCpu** out); /* without a stack */
SEVM_API SEVM_Status SEVM_PrepareCall(SEVM* vm, SEVMCpu** out);  /* with the default stack */
SEVM_API SEVM_Status SEVM_PrepareCallEx(SEVM* vm, uint32_t stack_size, SEVMCpu** out);
SEVM_API void SEVM_DestroyVM_CPU(SEVMCpu* cpu);
SEVM_API SEVM* SEVM_GetVM(const SEVMCpu* cpu);
SEVM_API void SEVM_SetUserData(SEVMCpu* cpu, void* data);
SEVM_API void* SEVM_GetUserData(const SEVMCpu* cpu);
SEVM_API const char* SEVM_GetLastErrorCPU(const SEVMCpu* cpu);
/* Only from inside a SEVM_HostFunc: the calling instruction traps with this
 * message. The handler returns the result of this function. */
SEVM_API SEVM_Status SEVM_Trap(SEVMCpu* cpu, SEVM_Status status, const char* message);
/* Only from inside a SEVM_HostFunc: the calling instruction throws an exception that the guest can
 * catch. `type` is the name of its type, such as "System.ArgumentException". If nothing catches it, the
 * call ends with SEVM_ERR_TRAP. The handler returns the result of this function. */
SEVM_API SEVM_Status SEVM_Throw(SEVMCpu* cpu, const char* type, const char* message);
/* The exception that ended the last call, because nothing caught it: from the guest or from SEVM_Throw.
 * NULL if there was none. Valid until the next call on this CPU. Panic handlers can use them too. */
SEVM_API const char* SEVM_GetUncaughtType(const SEVMCpu* cpu);
SEVM_API const char* SEVM_GetUncaughtMessage(const SEVMCpu* cpu);

/* Arguments come from r0-r15 of the host frame (SEVM_SetRegValue_*), the result
 * is in its r0. The CPU is never destroyed by a call. SEVM_OK: finished. */
SEVM_API SEVM_Status SEVM_Call(SEVMCpu* cpu, const char* func_name);
SEVM_API SEVM_Status SEVM_CallPtr(SEVMCpu* cpu, uint64_t func_ptr);
/* Like SEVM_Call, but may return SEVM_YIELDED; continue with SEVM_Run. */
SEVM_API SEVM_Status SEVM_CallCoroutine(SEVMCpu* cpu, const char* func_name);
/* Only from inside a SEVM_HostFunc. Invalidates raw pointers that are not pinned. */
SEVM_API SEVM_Status SEVM_CallNested(SEVMCpu* cpu, uint64_t func_ptr, const uint64_t* args,
                                     uint8_t arg_count, uint64_t* ret);
/* Sets up a call without running it, for SEVM_Step and SEVM_Run. */
SEVM_API SEVM_Status SEVM_BeginCall(SEVMCpu* cpu, uint64_t func_ptr);
/* SEVM_OK: can continue. SEVM_HALTED: finished. SEVM_YIELDED: a handler yielded. */
SEVM_API SEVM_Status SEVM_Step(SEVMCpu* cpu);
SEVM_API SEVM_Status SEVM_Run(SEVMCpu* cpu, uint64_t max_instructions); /* 0: no limit */
SEVM_API int64_t SEVM_GetExitCode(const SEVMCpu* cpu);
/* Writes a NUL-terminated text and returns the full length without the NUL. */
SEVM_API size_t SEVM_GetStackTrace(const SEVMCpu* cpu, char* buffer, size_t capacity);

/* ---- Threads without threads of the system ------------------------------ */

/* The VM can run many guest threads on the one host thread that calls it. Each is a CPU, and they
 * take turns. See "Emulated threads" in docs/DESIGN.md. Zero means default. */
typedef struct SEVM_ThreadConfig {
    uint32_t struct_size;
    uint32_t slice;       /* instructions until the next CPU has its turn; default 1000 */
    uint32_t max_threads; /* that exist at the same time, besides those of the host; default 256 */
    uint32_t reserved;
    void* user;
    /* Nanoseconds of a clock that never goes back. Without it, guests cannot sleep or wait for a time. */
    int64_t (*clock)(void* user);
    /* Called when every thread waits. It may return early. Without it, waiting uses time of the processor. */
    void (*sleep)(void* user, int64_t nanoseconds);
} SEVM_ThreadConfig;

/* Gives guests the syscalls for threads (0x0006) and atomic operations (0x0007), and with a clock
 * nanosleep (0x0005:0x03), as docs/Tools/URT-SYSCALLS.md describes them. `config` may be NULL. Call
 * before any CPU runs. From then on, only one host thread at a time may use the VM, and SEVM_Call and
 * SEVM_CallPtr also run the threads of the guest until the called function returns.
 * Fails with SEVM_ERR_INVALID_ARGUMENT if the library was built without it (SEVM_NO_SCHEDULER). */
SEVM_API SEVM_Status SEVM_EnableEmulatedThreads(SEVM* vm, const SEVM_ThreadConfig* config);
/* Goes round all CPUs with an unfinished call, those of SEVM_BeginCall too, and runs one slice of each.
 * 0 rounds: until all are finished. SEVM_OK: can continue. SEVM_HALTED: nothing is left to run.
 * SEVM_YIELDED: every CPU waits. Any other status: a CPU trapped, see SEVM_GetLastError. */
SEVM_API SEVM_Status SEVM_RunThreads(SEVM* vm, uint64_t rounds);
/* The number that the guest knows this thread by; 0 if it has none yet. */
SEVM_API int32_t SEVM_GetThreadId(const SEVMCpu* cpu);
/* Only from inside a SEVM_HostFunc, for functions that end the whole program: removes all threads that
 * the guest started, and ends the call of the host with this code. Returns SEVM_HALTED, which the
 * handler must return too. */
SEVM_API SEVM_Status SEVM_EndThreads(SEVMCpu* cpu, int64_t exit_code);

/* ---- Registers --------------------------------------------------------- */

/* These use the current frame: the caller's inside a handler, the trapping one
 * after a trap, otherwise the host frame. Setting a register after a trap
 * unwinds to the host frame first. */
SEVM_API void* SEVM_GetRegValuePtr(SEVMCpu* cpu, uint8_t id);

/* ---- Guest memory ------------------------------------------------------ */

SEVM_API uint64_t SEVM_AllocMem(SEVMCpu* cpu, uint32_t size); /* 0 on failure */
SEVM_API uint64_t SEVM_ReAllocMem(SEVMCpu* cpu, uint64_t ptr, uint32_t size);
SEVM_API SEVM_Status SEVM_FreeMem(SEVMCpu* cpu, uint64_t ptr);
SEVM_API uint32_t SEVM_GetMemSize(SEVMCpu* cpu, uint64_t ptr); /* size of the whole slot */
/* Returns the slot id, 0 on failure. The handler runs when the slot is released. */
SEVM_API uint32_t SEVM_MemMap(SEVM* vm, void* ptr, uint32_t length, SEVM_FreeMemHandler handler);
SEVM_API uint32_t SEVM_GetMemSlotCount(SEVMCpu* cpu);
/* Iterates heap, mapped and module slots. Start with 0; 0 marks the end. */
SEVM_API uint32_t SEVM_GetMemNextSlotID(SEVMCpu* cpu, uint32_t current_id);

/* Raw pointers are valid until the handler returns, calls SEVM_CallNested or
 * SEVM_EnterBlocking, or the block is freed. Pin the memory to keep it longer. */
SEVM_API const void* SEVM_GetMemValuePtr(SEVMCpu* cpu, uint64_t ptr);
SEVM_API void* SEVM_GetMemValuePtrMut(SEVMCpu* cpu, uint64_t ptr, uint32_t length);
SEVM_API SEVM_Status SEVM_GetMemValuePtrWrite(SEVMCpu* cpu, uint64_t ptr, uint32_t length,
                                              uint8_t* rec_ptr);
SEVM_API SEVM_Status SEVM_WriteMemValuePtr(SEVMCpu* cpu, uint64_t vmptr, const void* ptr,
                                           uint32_t length);

SEVM_API SEVM_Status SEVM_PinMem(SEVMCpu* cpu, uint64_t ptr, uint32_t length, int32_t writable,
                                 void** out_host, SEVMPin** out_pin);
SEVM_API void SEVM_UnpinMem(SEVMCpu* cpu, SEVMPin* pin);
/* Between these calls the CPU must not touch guest memory except pinned blocks. */
SEVM_API void SEVM_EnterBlocking(SEVMCpu* cpu);
SEVM_API void SEVM_ExitBlocking(SEVMCpu* cpu);

/* ---- Typed access ------------------------------------------------------ */

/* Memory getters return 0 on failure and set SEVM_GetLastErrorCPU. */
#define SEVM_DECLARE_TYPED(name, type)                                                      \
    SEVM_API type SEVM_GetRegValue_##name(SEVMCpu* cpu, uint8_t id);                        \
    SEVM_API void SEVM_SetRegValue_##name(SEVMCpu* cpu, uint8_t id, type value);            \
    SEVM_API type SEVM_GetMemValue_##name(SEVMCpu* cpu, uint64_t ptr);                      \
    SEVM_API SEVM_Status SEVM_SetMemValue_##name(SEVMCpu* cpu, uint64_t ptr, type value);

SEVM_DECLARE_TYPED(int8, int8_t)
SEVM_DECLARE_TYPED(int16, int16_t)
SEVM_DECLARE_TYPED(int32, int32_t)
SEVM_DECLARE_TYPED(int64, int64_t)
SEVM_DECLARE_TYPED(uint8, uint8_t)
SEVM_DECLARE_TYPED(uint16, uint16_t)
SEVM_DECLARE_TYPED(uint32, uint32_t)
SEVM_DECLARE_TYPED(uint64, uint64_t)
SEVM_DECLARE_TYPED(float, float)
SEVM_DECLARE_TYPED(double, double)
#undef SEVM_DECLARE_TYPED

#ifdef __cplusplus
}
#endif

#endif /* SEVM_H */
