using sevmciltcore;

/// <summary>
/// The collector inside the VM. If the host turned it on, every function of this module only forwards its call.
/// A host does that before any CPU runs, so the answer of Exists never changes.
/// </summary>
internal static class Native
{
    private const ushort Collector = 0x00F0;

    [SevmSyscallExists(Collector, 1)] internal static extern bool Exists();

    [SevmSyscall(Collector, 1)] internal static extern MemPtr Alloc(MemPtr layout, ulong size);
    [SevmSyscall(Collector, 2)] internal static extern MemPtr Realloc(MemPtr p, ulong size);
    [SevmSyscall(Collector, 3)] internal static extern void Free(MemPtr p);
    [SevmSyscall(Collector, 4)] internal static extern void Collect();
    [SevmSyscall(Collector, 5)] internal static extern void Attach();
    [SevmSyscall(Collector, 6)] internal static extern void Detach();
    [SevmSyscall(Collector, 7)] internal static extern void Reset();
    [SevmSyscall(Collector, 8)] internal static extern void AddRoots(MemPtr address, MemPtr layout);
    [SevmSyscall(Collector, 9)] internal static extern ulong NewHandle(MemPtr p);
    [SevmSyscall(Collector, 10)] internal static extern MemPtr GetHandle(ulong handle);
    [SevmSyscall(Collector, 11)] internal static extern void FreeHandle(ulong handle);
    [SevmSyscall(Collector, 12)] internal static extern long Configure(long option, ulong value);
    [SevmSyscall(Collector, 13)] internal static extern ulong Info(long what);
}
