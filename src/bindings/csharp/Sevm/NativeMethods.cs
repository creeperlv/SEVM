using System;
using System.Runtime.InteropServices;

namespace Sevm;

/* Callbacks. Their delegates are static and live forever. */
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate SevmStatus HostFunc(IntPtr cpu, ushort nsId, ushort fnId, ulong* args, byte argCount, ulong* ret, IntPtr user);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate void PanicHandler(IntPtr cpu, SevmStatus status, byte* message, IntPtr user);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate void FreeMemHandler(void* ptr, uint length);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate void ReleaseModuleFunc(IntPtr user, void* bytes, nuint length);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate SevmStatus ModuleResolver(IntPtr user, byte* name, void** bytes, nuint* length, IntPtr* release);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal unsafe delegate int SignatureVerifier(IntPtr user, void* data, nuint dataLength, void* signature, nuint signatureLength);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate IntPtr MutexCreate(IntPtr user);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void MutexAction(IntPtr user, IntPtr mutex);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate long ThreadClock(IntPtr user);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void ThreadSleep(IntPtr user, long nanoseconds);

/// <summary>SEVM_ThreadConfig.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeThreadConfig
{
    public uint StructSize, Slice, MaxThreads, Reserved;
    public IntPtr User, Clock, Sleep;
}

/// <summary>Every function of sevm.h. A test compares them with the header.</summary>
internal static unsafe class NativeMethods
{
    private const string Library = "sevm";
    private const CallingConvention Cdecl = CallingConvention.Cdecl;
    internal const uint AbiVersion = 1;

    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetVersion();
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetAbiVersion();
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_StatusName(SevmStatus status);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CreateVM(IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CreateVMEx(SevmConfig* config, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_DestroyVM(IntPtr vm);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetLastError(VmHandle vm);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetPanicHandler(VmHandle vm, IntPtr handler, void* user);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetModuleResolverFunc(VmHandle vm, IntPtr resolver, void* user);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetSignatureVerifier(VmHandle vm, IntPtr verifier, void* user, int allowUnverified);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetSyscall(VmHandle vm, ushort nsId, ushort fnId, IntPtr handler, void* user);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_RegisterNative(VmHandle vm, byte* library, byte* name, IntPtr handler, void* user);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_EnableGC(VmHandle vm);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_EnableEmulatedThreads(VmHandle vm, NativeThreadConfig* config);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_RunThreads(VmHandle vm, ulong rounds);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern int SEVM_GetThreadId(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_EndThreads(CpuHandle cpu, long exitCode);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_GetGCInfo(VmHandle vm, uint what);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_AllocGCObject(CpuHandle cpu, ulong layout, nuint size, ulong* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_NewGCHandle(VmHandle vm, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_AllocGCHandle(CpuHandle cpu, ulong ptr, uint* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_GetGCHandle(VmHandle vm, uint handle);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_FreeGCHandle(VmHandle vm, uint handle);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CollectGarbage(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_ResetGCStack(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_StepGC(CpuHandle cpu, ulong work, int* active);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_ConfigureGC(VmHandle vm, uint option, ulong value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_RequestStop(VmHandle vm, long exitCode);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_LoadModule(VmHandle vm, void* bytes, nuint length, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetModuleName(IntPtr module);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_GetEntryPoint(IntPtr module, ulong* outPtr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_FindSymbol(VmHandle vm, byte* name, ulong* outPtr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CreateVM_CPU(VmHandle vm, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_PrepareCall(VmHandle vm, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_PrepareCallEx(VmHandle vm, uint stackSize, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_DestroyVM_CPU(IntPtr cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern IntPtr SEVM_GetVM(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetUserData(CpuHandle cpu, void* data);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void* SEVM_GetUserData(IntPtr cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetLastErrorCPU(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_Trap(IntPtr cpu, SevmStatus status, byte* message);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_Throw(IntPtr cpu, byte* type, byte* message);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetUncaughtType(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte* SEVM_GetUncaughtMessage(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_Call(CpuHandle cpu, byte* funcName);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CallPtr(CpuHandle cpu, ulong funcPtr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CallCoroutine(CpuHandle cpu, byte* funcName);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_CallNested(CpuHandle cpu, ulong funcPtr, ulong* args, byte argCount, ulong* ret);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_BeginCall(CpuHandle cpu, ulong funcPtr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_Step(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_Run(CpuHandle cpu, ulong maxInstructions);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVM_GetExitCode(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern nuint SEVM_GetStackTrace(CpuHandle cpu, byte* buffer, nuint capacity);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void* SEVM_GetRegValuePtr(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_AllocMem(CpuHandle cpu, uint size);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_ReAllocMem(CpuHandle cpu, ulong ptr, uint size);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_FreeMem(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetMemSize(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_MemMap(VmHandle vm, void* ptr, uint length, IntPtr handler);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetMemSlotCount(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetMemNextSlotID(CpuHandle cpu, uint currentId);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void* SEVM_GetMemValuePtr(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void* SEVM_GetMemValuePtrMut(CpuHandle cpu, ulong ptr, uint length);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_GetMemValuePtrWrite(CpuHandle cpu, ulong ptr, uint length, byte* recPtr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_WriteMemValuePtr(CpuHandle cpu, ulong vmptr, void* ptr, uint length);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_PinMem(CpuHandle cpu, ulong ptr, uint length, int writable, void** outHost, IntPtr* outPin);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_UnpinMem(CpuHandle cpu, IntPtr pin);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_EnterBlocking(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_ExitBlocking(CpuHandle cpu);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern sbyte SEVM_GetRegValue_int8(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_int8(CpuHandle cpu, byte id, sbyte value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern sbyte SEVM_GetMemValue_int8(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_int8(CpuHandle cpu, ulong ptr, sbyte value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern short SEVM_GetRegValue_int16(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_int16(CpuHandle cpu, byte id, short value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern short SEVM_GetMemValue_int16(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_int16(CpuHandle cpu, ulong ptr, short value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern int SEVM_GetRegValue_int32(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_int32(CpuHandle cpu, byte id, int value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern int SEVM_GetMemValue_int32(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_int32(CpuHandle cpu, ulong ptr, int value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVM_GetRegValue_int64(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_int64(CpuHandle cpu, byte id, long value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVM_GetMemValue_int64(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_int64(CpuHandle cpu, ulong ptr, long value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte SEVM_GetRegValue_uint8(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_uint8(CpuHandle cpu, byte id, byte value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern byte SEVM_GetMemValue_uint8(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_uint8(CpuHandle cpu, ulong ptr, byte value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ushort SEVM_GetRegValue_uint16(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_uint16(CpuHandle cpu, byte id, ushort value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ushort SEVM_GetMemValue_uint16(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_uint16(CpuHandle cpu, ulong ptr, ushort value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetRegValue_uint32(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_uint32(CpuHandle cpu, byte id, uint value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVM_GetMemValue_uint32(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_uint32(CpuHandle cpu, ulong ptr, uint value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_GetRegValue_uint64(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_uint64(CpuHandle cpu, byte id, ulong value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern ulong SEVM_GetMemValue_uint64(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_uint64(CpuHandle cpu, ulong ptr, ulong value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern float SEVM_GetRegValue_float(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_float(CpuHandle cpu, byte id, float value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern float SEVM_GetMemValue_float(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_float(CpuHandle cpu, ulong ptr, float value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern double SEVM_GetRegValue_double(CpuHandle cpu, byte id);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVM_SetRegValue_double(CpuHandle cpu, byte id, double value);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern double SEVM_GetMemValue_double(CpuHandle cpu, ulong ptr);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVM_SetMemValue_double(CpuHandle cpu, ulong ptr, double value);
}
