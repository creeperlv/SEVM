/* The ABI that programs and bindings were compiled against. This file changes only
 * together with SEVM_ABI_VERSION, or when functions are added. */
#include "sevm.h"
#include "sevm_test.h"

#define SAME(name, condition) typedef char name[(condition) ? 1 : -1]

/* ---- Every function with its exact type ---- */

typedef const char* (*type_SEVM_GetVersion)(void);
typedef uint32_t (*type_SEVM_GetAbiVersion)(void);
typedef const char* (*type_SEVM_StatusName)(SEVM_Status);
typedef SEVM_Status (*type_SEVM_CreateVM)(SEVM**);
typedef SEVM_Status (*type_SEVM_CreateVMEx)(const SEVM_Config*, SEVM**);
typedef void (*type_SEVM_DestroyVM)(SEVM*);
typedef const char* (*type_SEVM_GetLastError)(const SEVM*);
typedef void (*type_SEVM_SetPanicHandler)(SEVM*, SEVM_PanicHandler, void*);
typedef void (*type_SEVM_SetModuleResolverFunc)(SEVM*, SEVM_ModuleResolver, void*);
typedef void (*type_SEVM_SetSignatureVerifier)(SEVM*, SEVM_SignatureVerifier, void*, int32_t);
typedef SEVM_Status (*type_SEVM_SetSyscall)(SEVM*, uint16_t, uint16_t, SEVM_HostFunc, void*);
typedef SEVM_Status (*type_SEVM_RegisterNative)(SEVM*, const char*, const char*, SEVM_HostFunc, void*);
typedef SEVM_Status (*type_SEVM_EnableGC)(SEVM*);
typedef SEVM_Status (*type_SEVM_AllocGCObject)(SEVMCpu*, uint64_t, size_t, uint64_t*);
typedef SEVM_Status (*type_SEVM_CollectGarbage)(SEVMCpu*);
typedef SEVM_Status (*type_SEVM_ResetGCStack)(SEVMCpu*);
typedef SEVM_Status (*type_SEVM_StepGC)(SEVMCpu*, uint64_t, int32_t*);
typedef SEVM_Status (*type_SEVM_ConfigureGC)(SEVM*, uint32_t, uint64_t);
typedef SEVM_Status (*type_SEVM_EnableEmulatedThreads)(SEVM*, const SEVM_ThreadConfig*);
typedef SEVM_Status (*type_SEVM_RunThreads)(SEVM*, uint64_t);
typedef int32_t (*type_SEVM_GetThreadId)(const SEVMCpu*);
typedef SEVM_Status (*type_SEVM_EndThreads)(SEVMCpu*, int64_t);
typedef uint64_t (*type_SEVM_GetGCInfo)(SEVM*, uint32_t);
typedef uint32_t (*type_SEVM_NewGCHandle)(SEVM*, uint64_t);
typedef SEVM_Status (*type_SEVM_AllocGCHandle)(SEVMCpu*, uint64_t, uint32_t*);
typedef uint64_t (*type_SEVM_GetGCHandle)(SEVM*, uint32_t);
typedef SEVM_Status (*type_SEVM_FreeGCHandle)(SEVM*, uint32_t);
typedef void (*type_SEVM_RequestStop)(SEVM*, int64_t);
typedef SEVM_Status (*type_SEVM_LoadModule)(SEVM*, const void*, size_t, SEVMModule**);
typedef const char* (*type_SEVM_GetModuleName)(const SEVMModule*);
typedef SEVM_Status (*type_SEVM_GetEntryPoint)(const SEVMModule*, uint64_t*);
typedef SEVM_Status (*type_SEVM_FindSymbol)(SEVM*, const char*, uint64_t*);
typedef SEVM_Status (*type_SEVM_CreateVM_CPU)(SEVM*, SEVMCpu**);
typedef SEVM_Status (*type_SEVM_PrepareCall)(SEVM*, SEVMCpu**);
typedef SEVM_Status (*type_SEVM_PrepareCallEx)(SEVM*, uint32_t, SEVMCpu**);
typedef void (*type_SEVM_DestroyVM_CPU)(SEVMCpu*);
typedef SEVM* (*type_SEVM_GetVM)(const SEVMCpu*);
typedef void (*type_SEVM_SetUserData)(SEVMCpu*, void*);
typedef void* (*type_SEVM_GetUserData)(const SEVMCpu*);
typedef const char* (*type_SEVM_GetLastErrorCPU)(const SEVMCpu*);
typedef SEVM_Status (*type_SEVM_Trap)(SEVMCpu*, SEVM_Status, const char*);
typedef SEVM_Status (*type_SEVM_Throw)(SEVMCpu*, const char*, const char*);
typedef const char* (*type_SEVM_GetUncaughtType)(const SEVMCpu*);
typedef const char* (*type_SEVM_GetUncaughtMessage)(const SEVMCpu*);
typedef SEVM_Status (*type_SEVM_Call)(SEVMCpu*, const char*);
typedef SEVM_Status (*type_SEVM_CallPtr)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_CallCoroutine)(SEVMCpu*, const char*);
typedef SEVM_Status (*type_SEVM_CallNested)(SEVMCpu*, uint64_t, const uint64_t*, uint8_t, uint64_t*);
typedef SEVM_Status (*type_SEVM_BeginCall)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_Step)(SEVMCpu*);
typedef SEVM_Status (*type_SEVM_Run)(SEVMCpu*, uint64_t);
typedef int64_t (*type_SEVM_GetExitCode)(const SEVMCpu*);
typedef size_t (*type_SEVM_GetStackTrace)(const SEVMCpu*, char*, size_t);
typedef void* (*type_SEVM_GetRegValuePtr)(SEVMCpu*, uint8_t);
typedef uint64_t (*type_SEVM_AllocMem)(SEVMCpu*, uint32_t);
typedef uint64_t (*type_SEVM_ReAllocMem)(SEVMCpu*, uint64_t, uint32_t);
typedef SEVM_Status (*type_SEVM_FreeMem)(SEVMCpu*, uint64_t);
typedef uint32_t (*type_SEVM_GetMemSize)(SEVMCpu*, uint64_t);
typedef uint32_t (*type_SEVM_MemMap)(SEVM*, void*, uint32_t, SEVM_FreeMemHandler);
typedef uint32_t (*type_SEVM_GetMemSlotCount)(SEVMCpu*);
typedef uint32_t (*type_SEVM_GetMemNextSlotID)(SEVMCpu*, uint32_t);
typedef const void* (*type_SEVM_GetMemValuePtr)(SEVMCpu*, uint64_t);
typedef void* (*type_SEVM_GetMemValuePtrMut)(SEVMCpu*, uint64_t, uint32_t);
typedef SEVM_Status (*type_SEVM_GetMemValuePtrWrite)(SEVMCpu*, uint64_t, uint32_t, uint8_t*);
typedef SEVM_Status (*type_SEVM_WriteMemValuePtr)(SEVMCpu*, uint64_t, const void*, uint32_t);
typedef SEVM_Status (*type_SEVM_PinMem)(SEVMCpu*, uint64_t, uint32_t, int32_t, void**, SEVMPin**);
typedef void (*type_SEVM_UnpinMem)(SEVMCpu*, SEVMPin*);
typedef void (*type_SEVM_EnterBlocking)(SEVMCpu*);
typedef void (*type_SEVM_ExitBlocking)(SEVMCpu*);
typedef int8_t (*type_SEVM_GetRegValue_int8)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_int8)(SEVMCpu*, uint8_t, int8_t);
typedef int8_t (*type_SEVM_GetMemValue_int8)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_int8)(SEVMCpu*, uint64_t, int8_t);
typedef int16_t (*type_SEVM_GetRegValue_int16)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_int16)(SEVMCpu*, uint8_t, int16_t);
typedef int16_t (*type_SEVM_GetMemValue_int16)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_int16)(SEVMCpu*, uint64_t, int16_t);
typedef int32_t (*type_SEVM_GetRegValue_int32)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_int32)(SEVMCpu*, uint8_t, int32_t);
typedef int32_t (*type_SEVM_GetMemValue_int32)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_int32)(SEVMCpu*, uint64_t, int32_t);
typedef int64_t (*type_SEVM_GetRegValue_int64)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_int64)(SEVMCpu*, uint8_t, int64_t);
typedef int64_t (*type_SEVM_GetMemValue_int64)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_int64)(SEVMCpu*, uint64_t, int64_t);
typedef uint8_t (*type_SEVM_GetRegValue_uint8)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_uint8)(SEVMCpu*, uint8_t, uint8_t);
typedef uint8_t (*type_SEVM_GetMemValue_uint8)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_uint8)(SEVMCpu*, uint64_t, uint8_t);
typedef uint16_t (*type_SEVM_GetRegValue_uint16)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_uint16)(SEVMCpu*, uint8_t, uint16_t);
typedef uint16_t (*type_SEVM_GetMemValue_uint16)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_uint16)(SEVMCpu*, uint64_t, uint16_t);
typedef uint32_t (*type_SEVM_GetRegValue_uint32)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_uint32)(SEVMCpu*, uint8_t, uint32_t);
typedef uint32_t (*type_SEVM_GetMemValue_uint32)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_uint32)(SEVMCpu*, uint64_t, uint32_t);
typedef uint64_t (*type_SEVM_GetRegValue_uint64)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_uint64)(SEVMCpu*, uint8_t, uint64_t);
typedef uint64_t (*type_SEVM_GetMemValue_uint64)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_uint64)(SEVMCpu*, uint64_t, uint64_t);
typedef float (*type_SEVM_GetRegValue_float)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_float)(SEVMCpu*, uint8_t, float);
typedef float (*type_SEVM_GetMemValue_float)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_float)(SEVMCpu*, uint64_t, float);
typedef double (*type_SEVM_GetRegValue_double)(SEVMCpu*, uint8_t);
typedef void (*type_SEVM_SetRegValue_double)(SEVMCpu*, uint8_t, double);
typedef double (*type_SEVM_GetMemValue_double)(SEVMCpu*, uint64_t);
typedef SEVM_Status (*type_SEVM_SetMemValue_double)(SEVMCpu*, uint64_t, double);

static void functions(void)
{
    { type_SEVM_GetVersion f = SEVM_GetVersion; CHECK(f != NULL); }
    { type_SEVM_GetAbiVersion f = SEVM_GetAbiVersion; CHECK(f != NULL); }
    { type_SEVM_StatusName f = SEVM_StatusName; CHECK(f != NULL); }
    { type_SEVM_CreateVM f = SEVM_CreateVM; CHECK(f != NULL); }
    { type_SEVM_CreateVMEx f = SEVM_CreateVMEx; CHECK(f != NULL); }
    { type_SEVM_DestroyVM f = SEVM_DestroyVM; CHECK(f != NULL); }
    { type_SEVM_GetLastError f = SEVM_GetLastError; CHECK(f != NULL); }
    { type_SEVM_SetPanicHandler f = SEVM_SetPanicHandler; CHECK(f != NULL); }
    { type_SEVM_SetModuleResolverFunc f = SEVM_SetModuleResolverFunc; CHECK(f != NULL); }
    { type_SEVM_SetSignatureVerifier f = SEVM_SetSignatureVerifier; CHECK(f != NULL); }
    { type_SEVM_SetSyscall f = SEVM_SetSyscall; CHECK(f != NULL); }
    { type_SEVM_RegisterNative f = SEVM_RegisterNative; CHECK(f != NULL); }
    { type_SEVM_EnableGC f = SEVM_EnableGC; CHECK(f != NULL); }
    { type_SEVM_AllocGCObject f = SEVM_AllocGCObject; CHECK(f != NULL); }
    { type_SEVM_CollectGarbage f = SEVM_CollectGarbage; CHECK(f != NULL); }
    { type_SEVM_ResetGCStack f = SEVM_ResetGCStack; CHECK(f != NULL); }
    { type_SEVM_StepGC f = SEVM_StepGC; CHECK(f != NULL); }
    { type_SEVM_ConfigureGC f = SEVM_ConfigureGC; CHECK(f != NULL); }
    { type_SEVM_EnableEmulatedThreads f = SEVM_EnableEmulatedThreads; CHECK(f != NULL); }
    { type_SEVM_RunThreads f = SEVM_RunThreads; CHECK(f != NULL); }
    { type_SEVM_GetThreadId f = SEVM_GetThreadId; CHECK(f != NULL); }
    { type_SEVM_EndThreads f = SEVM_EndThreads; CHECK(f != NULL); }
    { type_SEVM_GetGCInfo f = SEVM_GetGCInfo; CHECK(f != NULL); }
    { type_SEVM_NewGCHandle f = SEVM_NewGCHandle; CHECK(f != NULL); }
    { type_SEVM_AllocGCHandle f = SEVM_AllocGCHandle; CHECK(f != NULL); }
    { type_SEVM_GetGCHandle f = SEVM_GetGCHandle; CHECK(f != NULL); }
    { type_SEVM_FreeGCHandle f = SEVM_FreeGCHandle; CHECK(f != NULL); }
    { type_SEVM_RequestStop f = SEVM_RequestStop; CHECK(f != NULL); }
    { type_SEVM_LoadModule f = SEVM_LoadModule; CHECK(f != NULL); }
    { type_SEVM_GetModuleName f = SEVM_GetModuleName; CHECK(f != NULL); }
    { type_SEVM_GetEntryPoint f = SEVM_GetEntryPoint; CHECK(f != NULL); }
    { type_SEVM_FindSymbol f = SEVM_FindSymbol; CHECK(f != NULL); }
    { type_SEVM_CreateVM_CPU f = SEVM_CreateVM_CPU; CHECK(f != NULL); }
    { type_SEVM_PrepareCall f = SEVM_PrepareCall; CHECK(f != NULL); }
    { type_SEVM_PrepareCallEx f = SEVM_PrepareCallEx; CHECK(f != NULL); }
    { type_SEVM_DestroyVM_CPU f = SEVM_DestroyVM_CPU; CHECK(f != NULL); }
    { type_SEVM_GetVM f = SEVM_GetVM; CHECK(f != NULL); }
    { type_SEVM_SetUserData f = SEVM_SetUserData; CHECK(f != NULL); }
    { type_SEVM_GetUserData f = SEVM_GetUserData; CHECK(f != NULL); }
    { type_SEVM_GetLastErrorCPU f = SEVM_GetLastErrorCPU; CHECK(f != NULL); }
    { type_SEVM_Trap f = SEVM_Trap; CHECK(f != NULL); }
    { type_SEVM_Throw f = SEVM_Throw; CHECK(f != NULL); }
    { type_SEVM_GetUncaughtType f = SEVM_GetUncaughtType; CHECK(f != NULL); }
    { type_SEVM_GetUncaughtMessage f = SEVM_GetUncaughtMessage; CHECK(f != NULL); }
    { type_SEVM_Call f = SEVM_Call; CHECK(f != NULL); }
    { type_SEVM_CallPtr f = SEVM_CallPtr; CHECK(f != NULL); }
    { type_SEVM_CallCoroutine f = SEVM_CallCoroutine; CHECK(f != NULL); }
    { type_SEVM_CallNested f = SEVM_CallNested; CHECK(f != NULL); }
    { type_SEVM_BeginCall f = SEVM_BeginCall; CHECK(f != NULL); }
    { type_SEVM_Step f = SEVM_Step; CHECK(f != NULL); }
    { type_SEVM_Run f = SEVM_Run; CHECK(f != NULL); }
    { type_SEVM_GetExitCode f = SEVM_GetExitCode; CHECK(f != NULL); }
    { type_SEVM_GetStackTrace f = SEVM_GetStackTrace; CHECK(f != NULL); }
    { type_SEVM_GetRegValuePtr f = SEVM_GetRegValuePtr; CHECK(f != NULL); }
    { type_SEVM_AllocMem f = SEVM_AllocMem; CHECK(f != NULL); }
    { type_SEVM_ReAllocMem f = SEVM_ReAllocMem; CHECK(f != NULL); }
    { type_SEVM_FreeMem f = SEVM_FreeMem; CHECK(f != NULL); }
    { type_SEVM_GetMemSize f = SEVM_GetMemSize; CHECK(f != NULL); }
    { type_SEVM_MemMap f = SEVM_MemMap; CHECK(f != NULL); }
    { type_SEVM_GetMemSlotCount f = SEVM_GetMemSlotCount; CHECK(f != NULL); }
    { type_SEVM_GetMemNextSlotID f = SEVM_GetMemNextSlotID; CHECK(f != NULL); }
    { type_SEVM_GetMemValuePtr f = SEVM_GetMemValuePtr; CHECK(f != NULL); }
    { type_SEVM_GetMemValuePtrMut f = SEVM_GetMemValuePtrMut; CHECK(f != NULL); }
    { type_SEVM_GetMemValuePtrWrite f = SEVM_GetMemValuePtrWrite; CHECK(f != NULL); }
    { type_SEVM_WriteMemValuePtr f = SEVM_WriteMemValuePtr; CHECK(f != NULL); }
    { type_SEVM_PinMem f = SEVM_PinMem; CHECK(f != NULL); }
    { type_SEVM_UnpinMem f = SEVM_UnpinMem; CHECK(f != NULL); }
    { type_SEVM_EnterBlocking f = SEVM_EnterBlocking; CHECK(f != NULL); }
    { type_SEVM_ExitBlocking f = SEVM_ExitBlocking; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_int8 f = SEVM_GetRegValue_int8; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_int8 f = SEVM_SetRegValue_int8; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_int8 f = SEVM_GetMemValue_int8; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_int8 f = SEVM_SetMemValue_int8; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_int16 f = SEVM_GetRegValue_int16; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_int16 f = SEVM_SetRegValue_int16; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_int16 f = SEVM_GetMemValue_int16; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_int16 f = SEVM_SetMemValue_int16; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_int32 f = SEVM_GetRegValue_int32; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_int32 f = SEVM_SetRegValue_int32; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_int32 f = SEVM_GetMemValue_int32; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_int32 f = SEVM_SetMemValue_int32; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_int64 f = SEVM_GetRegValue_int64; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_int64 f = SEVM_SetRegValue_int64; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_int64 f = SEVM_GetMemValue_int64; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_int64 f = SEVM_SetMemValue_int64; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_uint8 f = SEVM_GetRegValue_uint8; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_uint8 f = SEVM_SetRegValue_uint8; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_uint8 f = SEVM_GetMemValue_uint8; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_uint8 f = SEVM_SetMemValue_uint8; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_uint16 f = SEVM_GetRegValue_uint16; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_uint16 f = SEVM_SetRegValue_uint16; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_uint16 f = SEVM_GetMemValue_uint16; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_uint16 f = SEVM_SetMemValue_uint16; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_uint32 f = SEVM_GetRegValue_uint32; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_uint32 f = SEVM_SetRegValue_uint32; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_uint32 f = SEVM_GetMemValue_uint32; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_uint32 f = SEVM_SetMemValue_uint32; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_uint64 f = SEVM_GetRegValue_uint64; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_uint64 f = SEVM_SetRegValue_uint64; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_uint64 f = SEVM_GetMemValue_uint64; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_uint64 f = SEVM_SetMemValue_uint64; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_float f = SEVM_GetRegValue_float; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_float f = SEVM_SetRegValue_float; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_float f = SEVM_GetMemValue_float; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_float f = SEVM_SetMemValue_float; CHECK(f != NULL); }
    { type_SEVM_GetRegValue_double f = SEVM_GetRegValue_double; CHECK(f != NULL); }
    { type_SEVM_SetRegValue_double f = SEVM_SetRegValue_double; CHECK(f != NULL); }
    { type_SEVM_GetMemValue_double f = SEVM_GetMemValue_double; CHECK(f != NULL); }
    { type_SEVM_SetMemValue_double f = SEVM_SetMemValue_double; CHECK(f != NULL); }
}

/* ---- Callbacks ---- */

static SEVM_Status my_SEVM_HostFunc(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args, uint8_t arg_count, uint64_t* ret, void* user);
static void my_SEVM_PanicHandler(SEVMCpu* cpu, SEVM_Status status, const char* message, void* user);
static void my_SEVM_FreeMemHandler(void* ptr, uint32_t length);
static void my_SEVM_ReleaseModuleFunc(void* user, const void* bytes, size_t length);
static SEVM_Status my_SEVM_ModuleResolver(void* user, const char* name, const void** bytes, size_t* length, SEVM_ReleaseModuleFunc* release);
static int32_t my_SEVM_SignatureVerifier(void* user, const void* data, size_t data_length, const void* signature, size_t signature_length);

static void callbacks(void)
{
    { SEVM_HostFunc f = my_SEVM_HostFunc; CHECK(f != NULL); }
    { SEVM_PanicHandler f = my_SEVM_PanicHandler; CHECK(f != NULL); }
    { SEVM_FreeMemHandler f = my_SEVM_FreeMemHandler; CHECK(f != NULL); }
    { SEVM_ReleaseModuleFunc f = my_SEVM_ReleaseModuleFunc; CHECK(f != NULL); }
    { SEVM_ModuleResolver f = my_SEVM_ModuleResolver; CHECK(f != NULL); }
    { SEVM_SignatureVerifier f = my_SEVM_SignatureVerifier; CHECK(f != NULL); }
}

static SEVM_Status my_SEVM_HostFunc(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args, uint8_t arg_count, uint64_t* ret, void* user)
{
    (void)cpu; (void)ns_id; (void)fn_id; (void)args; (void)arg_count; (void)ret; (void)user;
    return 0;
}
static void my_SEVM_PanicHandler(SEVMCpu* cpu, SEVM_Status status, const char* message, void* user)
{
    (void)cpu; (void)status; (void)message; (void)user;
}
static void my_SEVM_FreeMemHandler(void* ptr, uint32_t length)
{
    (void)ptr; (void)length;
}
static void my_SEVM_ReleaseModuleFunc(void* user, const void* bytes, size_t length)
{
    (void)user; (void)bytes; (void)length;
}
static SEVM_Status my_SEVM_ModuleResolver(void* user, const char* name, const void** bytes, size_t* length, SEVM_ReleaseModuleFunc* release)
{
    (void)user; (void)name; (void)bytes; (void)length; (void)release;
    return 0;
}
static int32_t my_SEVM_SignatureVerifier(void* user, const void* data, size_t data_length, const void* signature, size_t signature_length)
{
    (void)user; (void)data; (void)data_length; (void)signature; (void)signature_length;
    return 0;
}

/* ---- Layout ---- */

#define P sizeof(void*)
#define FIELD(name, at) SAME(at_##name, offsetof(SEVM_Config, name) == (at))
FIELD(struct_size, 0);
FIELD(stack_size, 4);
FIELD(max_call_depth, 8);
FIELD(reserved, 12);
FIELD(user, 16 + 0 * P);
FIELD(alloc, 16 + 1 * P);
FIELD(free, 16 + 2 * P);
FIELD(mutex_create, 16 + 3 * P);
FIELD(mutex_destroy, 16 + 4 * P);
FIELD(mutex_lock, 16 + 5 * P);
FIELD(mutex_unlock, 16 + 6 * P);
FIELD(memory_limit, 16 + 7 * P);
FIELD(mutex_wait, 16 + 8 * P);
FIELD(mutex_wake, 16 + 9 * P);
SAME(config_size, sizeof(SEVM_Config) == 16 + 10 * P);
SAME(threads_slice, offsetof(SEVM_ThreadConfig, slice) == 4);
SAME(threads_max, offsetof(SEVM_ThreadConfig, max_threads) == 8);
SAME(threads_user, offsetof(SEVM_ThreadConfig, user) == 16);
SAME(threads_clock, offsetof(SEVM_ThreadConfig, clock) == 16 + P);
SAME(threads_sleep, offsetof(SEVM_ThreadConfig, sleep) == 16 + 2 * P);
SAME(threads_size, sizeof(SEVM_ThreadConfig) == 16 + 3 * P);
SAME(status_size, sizeof(SEVM_Status) == 4);

/* ---- Constants ---- */

SAME(value_SEVM_OK, SEVM_OK == 0);
SAME(value_SEVM_HALTED, SEVM_HALTED == 1);
SAME(value_SEVM_ERR_INVALID_BINARY, SEVM_ERR_INVALID_BINARY == 2);
SAME(value_SEVM_ERR_INVALID_SIGNATURE, SEVM_ERR_INVALID_SIGNATURE == 3);
SAME(value_SEVM_ERR_UNRESOLVED_SYMBOL, SEVM_ERR_UNRESOLVED_SYMBOL == 4);
SAME(value_SEVM_ERR_OUT_OF_BOUNDS, SEVM_ERR_OUT_OF_BOUNDS == 5);
SAME(value_SEVM_ERR_READONLY_WRITE, SEVM_ERR_READONLY_WRITE == 6);
SAME(value_SEVM_ERR_TRAP, SEVM_ERR_TRAP == 7);
SAME(value_SEVM_YIELDED, SEVM_YIELDED == 8);
SAME(value_SEVM_ERR_OUT_OF_MEMORY, SEVM_ERR_OUT_OF_MEMORY == 9);
SAME(value_SEVM_ERR_INVALID_ARGUMENT, SEVM_ERR_INVALID_ARGUMENT == 10);
SAME(value_SEVM_T_VOID, SEVM_T_VOID == 0);
SAME(value_SEVM_T_INT8, SEVM_T_INT8 == 1);
SAME(value_SEVM_T_INT16, SEVM_T_INT16 == 2);
SAME(value_SEVM_T_INT32, SEVM_T_INT32 == 3);
SAME(value_SEVM_T_INT64, SEVM_T_INT64 == 4);
SAME(value_SEVM_T_UINT8, SEVM_T_UINT8 == 5);
SAME(value_SEVM_T_UINT16, SEVM_T_UINT16 == 6);
SAME(value_SEVM_T_UINT32, SEVM_T_UINT32 == 7);
SAME(value_SEVM_T_UINT64, SEVM_T_UINT64 == 8);
SAME(value_SEVM_T_SINGLE, SEVM_T_SINGLE == 9);
SAME(value_SEVM_T_DOUBLE, SEVM_T_DOUBLE == 10);
SAME(value_SEVM_T_MEMPTR, SEVM_T_MEMPTR == 11);
SAME(value_SEVM_OP_NOP, SEVM_OP_NOP == 0);
SAME(value_SEVM_OP_MATH2, SEVM_OP_MATH2 == 1);
SAME(value_SEVM_OP_MATH1, SEVM_OP_MATH1 == 2);
SAME(value_SEVM_OP_CVT, SEVM_OP_CVT == 3);
SAME(value_SEVM_OP_HALT, SEVM_OP_HALT == 15);
SAME(value_SEVM_OP_MOV, SEVM_OP_MOV == 16);
SAME(value_SEVM_OP_SET, SEVM_OP_SET == 17);
SAME(value_SEVM_OP_LOAD_SYM, SEVM_OP_LOAD_SYM == 18);
SAME(value_SEVM_OP_LOAD, SEVM_OP_LOAD == 19);
SAME(value_SEVM_OP_STORE, SEVM_OP_STORE == 20);
SAME(value_SEVM_OP_ALLOC, SEVM_OP_ALLOC == 21);
SAME(value_SEVM_OP_FREE, SEVM_OP_FREE == 22);
SAME(value_SEVM_OP_MEMCPY, SEVM_OP_MEMCPY == 23);
SAME(value_SEVM_OP_REALLOC, SEVM_OP_REALLOC == 24);
SAME(value_SEVM_OP_CMP, SEVM_OP_CMP == 32);
SAME(value_SEVM_OP_JMP, SEVM_OP_JMP == 33);
SAME(value_SEVM_OP_JMP_IF, SEVM_OP_JMP_IF == 34);
SAME(value_SEVM_OP_CALL_SYM, SEVM_OP_CALL_SYM == 35);
SAME(value_SEVM_OP_CALL_PTR, SEVM_OP_CALL_PTR == 36);
SAME(value_SEVM_OP_RET, SEVM_OP_RET == 37);
SAME(value_SEVM_OP_SYSCALL, SEVM_OP_SYSCALL == 38);
SAME(value_SEVM_OP_SYSCALLT, SEVM_OP_SYSCALLT == 39);
SAME(value_SEVM_OP_SYSCALLR, SEVM_OP_SYSCALLR == 40);
SAME(value_SEVM_OP_SYSCALLRT, SEVM_OP_SYSCALLRT == 41);
SAME(value_SEVM_OP_EXC, SEVM_OP_EXC == 42);
SAME(value_SEVM_EXC_HANDLER, SEVM_EXC_HANDLER == 1);
SAME(value_SEVM_EXC_THROW, SEVM_EXC_THROW == 2);
SAME(value_SEVM_EXC_NULL_POINTER, SEVM_EXC_NULL_POINTER == 1);
SAME(value_SEVM_EXC_DIVIDE_BY_ZERO, SEVM_EXC_DIVIDE_BY_ZERO == 2);
SAME(value_SEVM_EXC_HOST, SEVM_EXC_HOST == 3);
SAME(value_SEVM_TRACE_NAMESPACE, SEVM_TRACE_NAMESPACE == 0xF1);
SAME(value_SEVM_TRACE_FRAMES, SEVM_TRACE_FRAMES == 1);
SAME(value_SEVM_TRACE_SYMBOL, SEVM_TRACE_SYMBOL == 2);
SAME(value_SEVM_TRACE_THROWN, SEVM_TRACE_THROWN == 3);
SAME(value_SEVM_TRACE_UNCAUGHT, SEVM_TRACE_UNCAUGHT == 4);
SAME(value_SEVM_M2_ADD, SEVM_M2_ADD == 1);
SAME(value_SEVM_M2_SUB, SEVM_M2_SUB == 2);
SAME(value_SEVM_M2_MUL, SEVM_M2_MUL == 3);
SAME(value_SEVM_M2_DIV, SEVM_M2_DIV == 4);
SAME(value_SEVM_M2_MOD, SEVM_M2_MOD == 5);
SAME(value_SEVM_M2_POW, SEVM_M2_POW == 6);
SAME(value_SEVM_M2_ATAN2, SEVM_M2_ATAN2 == 7);
SAME(value_SEVM_M2_MAX, SEVM_M2_MAX == 8);
SAME(value_SEVM_M2_MIN, SEVM_M2_MIN == 9);
SAME(value_SEVM_M2_AND, SEVM_M2_AND == 10);
SAME(value_SEVM_M2_OR, SEVM_M2_OR == 11);
SAME(value_SEVM_M2_XOR, SEVM_M2_XOR == 12);
SAME(value_SEVM_M2_SHL, SEVM_M2_SHL == 13);
SAME(value_SEVM_M2_SHR, SEVM_M2_SHR == 14);
SAME(value_SEVM_M1_NEG, SEVM_M1_NEG == 1);
SAME(value_SEVM_M1_ABS, SEVM_M1_ABS == 2);
SAME(value_SEVM_M1_NOT, SEVM_M1_NOT == 3);
SAME(value_SEVM_M1_SQRT, SEVM_M1_SQRT == 4);
SAME(value_SEVM_M1_SIN, SEVM_M1_SIN == 5);
SAME(value_SEVM_M1_COS, SEVM_M1_COS == 6);
SAME(value_SEVM_M1_TAN, SEVM_M1_TAN == 7);
SAME(value_SEVM_M1_FLOOR, SEVM_M1_FLOOR == 8);
SAME(value_SEVM_M1_CEIL, SEVM_M1_CEIL == 9);
SAME(value_SEVM_M1_ROUND, SEVM_M1_ROUND == 10);
SAME(value_SEVM_CMP_EQ, SEVM_CMP_EQ == 1);
SAME(value_SEVM_CMP_NEQ, SEVM_CMP_NEQ == 2);
SAME(value_SEVM_CMP_LT, SEVM_CMP_LT == 3);
SAME(value_SEVM_CMP_LTE, SEVM_CMP_LTE == 4);
SAME(value_SEVM_CMP_GT, SEVM_CMP_GT == 5);
SAME(value_SEVM_CMP_GTE, SEVM_CMP_GTE == 6);
SAME(value_SEVM_SYM_NONE, SEVM_SYM_NONE == 0);
SAME(value_SEVM_SYM_LIBRARY, SEVM_SYM_LIBRARY == 1);
SAME(value_SEVM_SYM_FUNCTION, SEVM_SYM_FUNCTION == 2);
SAME(value_SEVM_SYM_GLOBAL, SEVM_SYM_GLOBAL == 3);
SAME(value_SEVM_SYM_NATIVE, SEVM_SYM_NATIVE == 4);
SAME(value_SEVM_SYM_FLAG_LOCAL, SEVM_SYM_FLAG_LOCAL == 1);
SAME(value_SEVM_SYM_FLAG_EXPORT, SEVM_SYM_FLAG_EXPORT == 2);
SAME(value_SEVM_SYM_FLAG_IMPORT, SEVM_SYM_FLAG_IMPORT == 4);
SAME(value_SEVM_SYM_FLAG_ENTRY, SEVM_SYM_FLAG_ENTRY == 8);
SAME(value_SEVM_SYM_FLAG_READONLY, SEVM_SYM_FLAG_READONLY == 16);
SAME(value_symbol_size, SEVM_SYMBOL_ENTRY_SIZE == 32);
SAME(value_reloc_size, SEVM_RELOC_ENTRY_SIZE == 12);
SAME(value_no_index, SEVM_NO_INDEX == 0xFFFFFFFFu);
SAME(value_gc, SEVM_GC_NAMESPACE == 0xF0 && SEVM_GC_ALLOC == 1 && SEVM_GC_REALLOC == 2 && SEVM_GC_FREE == 3 &&
     SEVM_GC_COLLECT == 4 && SEVM_GC_ATTACH == 5 && SEVM_GC_DETACH == 6 && SEVM_GC_RESET == 7 &&
     SEVM_GC_ADD_ROOTS == 8 && SEVM_GC_HANDLE_NEW == 9 && SEVM_GC_HANDLE_GET == 10 &&
     SEVM_GC_HANDLE_FREE == 11 && SEVM_GC_CONFIGURE == 12 && SEVM_GC_INFO == 13);
SAME(value_slots, SEVM_SLOT_NULL == 0 && SEVM_SLOT_STACK == 1 && SEVM_SLOT_FIRST_HEAP == 2);
SAME(value_pointer, SEVM_MAKE_PTR(3, 5) == 0x300000005u);
SAME(value_abi, SEVM_ABI_VERSION == 1 && SEVM_FORMAT_VERSION == 1);

int main(void)
{
    CHECK_EQ(SEVM_GetAbiVersion(), 1);
    RUN(functions);
    RUN(callbacks);
    return TEST_RESULT();
}
