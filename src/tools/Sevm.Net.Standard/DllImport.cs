namespace System.Runtime.InteropServices
{
    /// <summary>The transpiler treats this like SevmDllImport.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class DllImportAttribute : System.Attribute
    {
        public string EntryPoint;
        public CallingConvention CallingConvention;
        public DllImportAttribute(string dllName) { }
    }

    /// <summary>All are the same on the 64-bit platforms.</summary>
    public enum CallingConvention { Winapi = 1, Cdecl = 2, StdCall = 3 }
}
