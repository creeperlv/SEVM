using sevmciltcore;

namespace System
{
    public class Exception
    {
        private readonly string message;
        private readonly Exception inner;
        internal string Trace; /* code addresses of 8 bytes instead of text, from the frame that threw outwards */
        internal bool Again; /* thrown again, or passed on by a `try` that did not want it */

        public Exception() { }
        public Exception(string message) { this.message = message; }
        public Exception(string message, Exception innerException)
        {
            this.message = message;
            inner = innerException;
        }

        public Exception InnerException => inner;
        public virtual string Message => message ?? "Exception of type '" + base.ToString() + "' was thrown.";

        /// <summary>What reports call the type.</summary>
        internal virtual string TypeText() => base.ToString();

        /// <summary>A line for each method, from the `throw` outwards. null before the first `throw`, and in a VM without traces.</summary>
        public virtual string StackTrace => SevmRuntime.TraceText(Trace);

        public virtual Exception GetBaseException()
        {
            Exception e = this;
            while (e.InnerException != null)
                e = e.InnerException;
            return e;
        }

        public override string ToString()
        {
            string text = TypeText(), said = Message;
            if (!string.IsNullOrEmpty(said))
                text = text + ": " + said;
            if (inner != null)
                text = text + "\n ---> " + inner.ToString() + "\n   --- End of inner exception stack trace ---";
            string trace = StackTrace;
            return trace == null ? text : text + "\n" + trace;
        }
    }

    public class SystemException : Exception
    {
        public SystemException() : base("System error.") { }
        public SystemException(string message) : base(message) { }
        public SystemException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class ApplicationException : Exception
    {
        public ApplicationException() : base("Error in the application.") { }
        public ApplicationException(string message) : base(message) { }
        public ApplicationException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class ArgumentException : SystemException
    {
        private readonly string name;

        public ArgumentException() : base("Value does not fall within the expected range.") { }
        public ArgumentException(string message) : base(message) { }
        public ArgumentException(string message, Exception innerException) : base(message, innerException) { }
        public ArgumentException(string message, string paramName) : base(message) { name = paramName; }
        public ArgumentException(string message, string paramName, Exception innerException) : base(message, innerException) { name = paramName; }

        public virtual string ParamName => name;
        public override string Message => string.IsNullOrEmpty(name) ? base.Message : base.Message + " (Parameter '" + name + "')";
    }

    public class ArgumentNullException : ArgumentException
    {
        private const string Text = "Value cannot be null.";

        public ArgumentNullException() : base(Text) { }
        public ArgumentNullException(string paramName) : base(Text, paramName) { }
        public ArgumentNullException(string message, Exception innerException) : base(message, innerException) { }
        public ArgumentNullException(string paramName, string message) : base(message, paramName) { }
    }

    public class ArgumentOutOfRangeException : ArgumentException
    {
        private const string Text = "Specified argument was out of the range of valid values.";
        private readonly object actual;
        private readonly string shown = ""; /* made here, because `Message` would bring the ToString of all classes into every program */

        public ArgumentOutOfRangeException() : base(Text) { }
        public ArgumentOutOfRangeException(string paramName) : base(Text, paramName) { }
        public ArgumentOutOfRangeException(string message, Exception innerException) : base(message, innerException) { }
        public ArgumentOutOfRangeException(string paramName, string message) : base(message, paramName) { }
        public ArgumentOutOfRangeException(string paramName, object actualValue, string message) : base(message, paramName)
        {
            actual = actualValue;
            if (actualValue != null)
                shown = "\nActual value was " + actualValue.ToString() + ".";
        }

        public virtual object ActualValue => actual;
        public override string Message => base.Message + shown;
    }

    public class ArithmeticException : SystemException
    {
        public ArithmeticException() : base("Overflow or underflow in the arithmetic operation.") { }
        public ArithmeticException(string message) : base(message) { }
        public ArithmeticException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class DivideByZeroException : ArithmeticException
    {
        public DivideByZeroException() : base("Attempted to divide by zero.") { }
        public DivideByZeroException(string message) : base(message) { }
        public DivideByZeroException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class OverflowException : ArithmeticException
    {
        public OverflowException() : base("Arithmetic operation resulted in an overflow.") { }
        public OverflowException(string message) : base(message) { }
        public OverflowException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class FormatException : SystemException
    {
        public FormatException() : base("One of the identified items was in an invalid format.") { }
        public FormatException(string message) : base(message) { }
        public FormatException(string message, Exception innerException) : base(message, innerException) { }
    }

    public sealed class IndexOutOfRangeException : SystemException
    {
        public IndexOutOfRangeException() : base("Index was outside the bounds of the array.") { }
        public IndexOutOfRangeException(string message) : base(message) { }
        public IndexOutOfRangeException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class InvalidCastException : SystemException
    {
        public InvalidCastException() : base("Specified cast is not valid.") { }
        public InvalidCastException(string message) : base(message) { }
        public InvalidCastException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class InvalidOperationException : SystemException
    {
        public InvalidOperationException() : base("Operation is not valid due to the current state of the object.") { }
        public InvalidOperationException(string message) : base(message) { }
        public InvalidOperationException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class NotImplementedException : SystemException
    {
        public NotImplementedException() : base("The method or operation is not implemented.") { }
        public NotImplementedException(string message) : base(message) { }
        public NotImplementedException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class NotSupportedException : SystemException
    {
        public NotSupportedException() : base("Specified method is not supported.") { }
        public NotSupportedException(string message) : base(message) { }
        public NotSupportedException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class NullReferenceException : SystemException
    {
        public NullReferenceException() : base("Object reference not set to an instance of an object.") { }
        public NullReferenceException(string message) : base(message) { }
        public NullReferenceException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class OutOfMemoryException : SystemException
    {
        public OutOfMemoryException() : base("Insufficient memory to continue the execution of the program.") { }
        public OutOfMemoryException(string message) : base(message) { }
        public OutOfMemoryException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class TimeoutException : SystemException
    {
        public TimeoutException() : base("The operation has timed out.") { }
        public TimeoutException(string message) : base(message) { }
        public TimeoutException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>A function of the host threw it, with SEVM_Throw. The type that the host names does not have to exist here, so
    /// only `catch` for this class or for Exception gets it.</summary>
    public sealed class HostException : Exception
    {
        private readonly string name;

        internal HostException(string typeName, string message) : base(message) { name = typeName; }

        /// <summary>The name of the type that the host gave, such as "Game.UnknownItemException".</summary>
        public string TypeName => name;
        internal override string TypeText() => name;
    }

    internal static partial class SevmRuntime
    {
        /* What the VM throws, see EXC in docs/INSTRUCTIONS.md. */
        private const ulong DivideByZero = 2, FromHost = 3;

        [SevmReinterpret] private static extern object AsObject(MemPtr p);
        [SevmReinterpret] private static extern Exception AsException(MemPtr p);

        [SevmSyscall(0x00F1, 0x01)] private static extern long Frames(MemPtr buffer, long count);
        [SevmSyscall(0x00F1, 0x02)] private static extern long Symbol(MemPtr address, MemPtr buffer, long length);
        [SevmSyscall(0x00F1, 0x03)] private static extern long Thrown(long part, MemPtr buffer, long length);
        [SevmSyscall(0x00F1, 0x04)] private static extern void Uncaught(MemPtr type, long typeLength, MemPtr message, long messageLength);
        [SevmSyscallExists(0x00F1, 0x01)] private static extern bool HasFrames();
        [SevmSyscallExists(0x00F1, 0x04)] private static extern bool HasUncaught();
        private const int MaxFrames = 32;
        private const int OwnFrames = 2; /* Record, and Throw or Caught */

        /// <summary>Notes where an exception is thrown. Without memory, it has no trace.</summary>
        private static void Record(Exception x)
        {
            x.Trace = null;
            x.Again = false;
            if (!HasFrames())
                return;
            MemPtr s = Memory.AllocData((MaxFrames + OwnFrames) * 8 + 5);
            if (Memory.IsNull(s))
                return;
            long n = Frames(s + 4, MaxFrames + OwnFrames);
            Memory.Store(s, (int)(n < MaxFrames + OwnFrames ? n : MaxFrames + OwnFrames) * 8);
            x.Trace = Memory.AsString(s);
        }

        internal static string TraceText(string trace)
        {
            if (trace == null)
                return null;
            string text = "";
            for (int i = OwnFrames * 8; i < trace.Length; i += 8)
            {
                MemPtr address = Memory.LoadMemPtr(Memory.DataOf(trace) + i);
                int length = (int)Symbol(address, default(MemPtr), 0);
                MemPtr line = string.Allocate(length);
                Symbol(address, line + 4, length);
                text = text + (i == OwnFrames * 8 ? "   at " : "\n   at ") + Memory.AsString(line);
            }
            return text;
        }

        /// <summary>Every `throw` calls this.</summary>
        internal static void Throw(MemPtr e)
        {
            if ((ulong)e >> 32 != 0 && AsObject(e) is Exception x)
                Record(x);
            Raise(e);
        }

        /// <summary>The transpiler turns this `throw` into the instruction, and into a call of Unhandled after it, which only
        /// runs if there is no handler.</summary>
        private static void Raise(MemPtr e) { throw AsException(e); }

        /// <summary>`throw;`, and an exception that no `catch` of a `try` wants.</summary>
        internal static void Rethrow(MemPtr e)
        {
            if (AsObject(e) is Runtime.CompilerServices.RuntimeWrappedException w)
                Raise(w.Wrapped);
            AsException(e).Again = true;
            Raise(e);
        }

        /// <summary>The type (0) or the message (1) of what SEVM_Throw threw.</summary>
        private static string ThrownText(int part)
        {
            int length = (int)Thrown(part, default(MemPtr), 0);
            MemPtr s = string.Allocate(length);
            Thrown(part, s + 4, length);
            return Memory.AsString(s);
        }

        /// <summary>Makes an exception of this module from what a handler receives. For one of the VM, the trace begins at the
        /// method with the handler, because the frames inside of it are gone.</summary>
        internal static MemPtr Caught(MemPtr e)
        {
            ulong value = (ulong)e;
            if (value < DivideByZero) /* 0 is `throw null` */
            {
                Exception x = new NullReferenceException();
                Record(x);
                return Memory.AddressOf(x);
            }
            if (value == DivideByZero)
            {
                Exception x = new DivideByZeroException();
                Record(x);
                return Memory.AddressOf(x);
            }
            if (value == FromHost)
            {
                Exception x = new HostException(ThrownText(0), ThrownText(1));
                Record(x);
                return Memory.AddressOf(x);
            }
            if (value >> 32 != 0 && AsObject(e) is Exception)
                return e;
            return Memory.AddressOf(new Runtime.CompilerServices.RuntimeWrappedException(e));
        }

        internal static void Unhandled(MemPtr e)
        {
            Exception x = AsException(Caught(e));
            if (!x.Again)
                x.Trace = null; /* all frames still exist, so the host shows them */
            if (x is OutOfMemoryException)
                NoMemory();
            string text = "Unhandled exception. " + x.ToString();
            Report(x.TypeText(), x.Message ?? "");
            while (true)
                Panic(text);
        }

        /// <summary>Tells the host about an exception that nothing catches, before the panic.</summary>
        private static void Report(string type, string message)
        {
            if (HasUncaught())
                Uncaught(Memory.DataOf(type), type.Length, Memory.DataOf(message), message.Length);
        }

        /// <summary>Nothing catches an OutOfMemoryException, or there is no memory for it. This needs none.</summary>
        internal static void NoMemory()
        {
            Report("System.OutOfMemoryException", "Insufficient memory to continue the execution of the program.");
            while (true)
                Panic("Unhandled exception. System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
        }
        internal static void OutOfMemory() => throw new OutOfMemoryException();
        internal static void IndexOutOfRange() => throw new IndexOutOfRangeException();
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>Stands for an exception of another module, whose types are not those of this one.</summary>
    public sealed class RuntimeWrappedException : Exception
    {
        internal readonly MemPtr Wrapped;
        internal RuntimeWrappedException(MemPtr wrapped) : base("An exception of another module") { Wrapped = wrapped; }
    }
}
