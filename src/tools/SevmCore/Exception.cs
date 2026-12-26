using sevmciltcore;

namespace System
{
    public class Exception
    {
        private readonly string message;
        private readonly Exception inner;

        public Exception() { }
        public Exception(string message) { this.message = message; }
        public Exception(string message, Exception innerException)
        {
            this.message = message;
            inner = innerException;
        }

        public Exception InnerException => inner;
        public virtual string Message => message ?? "Exception of type '" + base.ToString() + "' was thrown.";

        public virtual Exception GetBaseException()
        {
            Exception e = this;
            while (e.InnerException != null)
                e = e.InnerException;
            return e;
        }

        public override string ToString()
        {
            string text = base.ToString(), said = Message;
            if (!string.IsNullOrEmpty(said))
                text = text + ": " + said;
            return inner == null ? text : text + "\n ---> " + inner.ToString() + "\n   --- End of inner exception stack trace ---";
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

    internal static partial class SevmRuntime
    {
        /* What the VM throws, see EXC in docs/INSTRUCTIONS.md. */
        private const ulong DivideByZero = 2;

        [SevmReinterpret] private static extern object AsObject(MemPtr p);
        [SevmReinterpret] private static extern Exception AsException(MemPtr p);

        /// <summary>Every `throw` calls this. The transpiler turns the one in here into the instruction, and into a call of
        /// Unhandled after it, which only runs if there is no handler.</summary>
        internal static void Throw(MemPtr e) { throw AsException(e); }

        /// <summary>`throw;`, and an exception that no `catch` of a `try` wants.</summary>
        internal static void Rethrow(MemPtr e) =>
            Throw(AsObject(e) is Runtime.CompilerServices.RuntimeWrappedException w ? w.Wrapped : e);

        /// <summary>Makes an exception of this module from what a handler receives.</summary>
        internal static MemPtr Caught(MemPtr e)
        {
            ulong value = (ulong)e;
            if (value < DivideByZero) /* 0 is `throw null` */
                return Memory.AddressOf(new NullReferenceException());
            if (value == DivideByZero)
                return Memory.AddressOf(new DivideByZeroException());
            if (value >> 32 != 0 && AsObject(e) is Exception)
                return e;
            return Memory.AddressOf(new Runtime.CompilerServices.RuntimeWrappedException(e));
        }

        internal static void Unhandled(MemPtr e)
        {
            Exception x = AsException(Caught(e));
            string text = x is OutOfMemoryException
                ? "Unhandled exception. System.OutOfMemoryException: Insufficient memory to continue the execution of the program." /* needs no memory */
                : "Unhandled exception. " + x.ToString();
            while (true)
                Panic(text);
        }

        /// <summary>There is no memory for the OutOfMemoryException.</summary>
        internal static void NoMemory() => Panic("System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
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
