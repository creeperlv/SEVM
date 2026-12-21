// Also compiled into SevmCore, as internal types. The transpiler knows all of them by name.
using System;

namespace sevmciltcore
{
    /// <summary>The method that a program starts with, if it is not called Main.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmEntryAttribute : Attribute { }

    /// <summary>Other modules and hosts can use this static method or field.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmExportAttribute : Attribute
    {
        public string Name { get; }
        /// <summary>Callers get to the method without a check that the static constructors of the module have run.
        /// For modules whose users call another exported method first.</summary>
        public bool Direct { get; set; }
        public SevmExportAttribute() { }
        public SevmExportAttribute(string name) { Name = name; }
    }

    /// <summary>An extern method or a field that another module exports.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmImportAttribute : Attribute
    {
        public string LibraryName { get; }
        public string Name { get; }
        public SevmImportAttribute(string libraryName) { LibraryName = libraryName; }
        public SevmImportAttribute(string libraryName, string name) { LibraryName = libraryName; Name = name; }
    }

    /// <summary>An extern method that is a syscall of the host. Without numbers, they are its first two parameters.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmSyscallAttribute : Attribute
    {
        public ushort NamespaceId { get; }
        public ushort FunctionId { get; }
        public SevmSyscallAttribute(ushort nsId, ushort fnId) { NamespaceId = nsId; FunctionId = fnId; }
        public SevmSyscallAttribute() { }
    }

    /// <summary>An extern method without parameters that returns whether the host has this syscall, as a bool. Without numbers,
    /// they are its two parameters.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmSyscallExistsAttribute : Attribute
    {
        public ushort NamespaceId { get; }
        public ushort FunctionId { get; }
        public SevmSyscallExistsAttribute(ushort nsId, ushort fnId) { NamespaceId = nsId; FunctionId = fnId; }
        public SevmSyscallExistsAttribute() { }
    }

    /// <summary>An extern method in a native library. Needs a host with FFI.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmDllImportAttribute : Attribute
    {
        public string LibraryName { get; }
        public string EntryPoint { get; set; }
        public SevmDllImportAttribute(string libraryName) { LibraryName = libraryName; }
    }

    /// <summary>The VM rejects writes to this static field. Its value must be a constant.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmReadOnlyAttribute : Attribute { }

    /// <summary>For a ulong or long field. The garbage collector looks for a reference in it: a value from
    /// 0xFFFC_0000_0000_0000 on has the memory id of an object in its low 32 bits.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmTaggedAttribute : Attribute { }

    /// <summary>An extern method that returns its only argument as another type of the same size, without a check.
    /// With it, a MemPtr or a ulong becomes a reference to a class.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmReinterpretAttribute : Attribute { }

    /* The transpiler generates the code of these methods. On .NET they do not exist. */
    /// <summary>The transpiler generates code for this method itself.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
#if SEVMCORE
    internal
#else
    public
#endif
    sealed class SevmIntrinsicAttribute : Attribute { }
}
