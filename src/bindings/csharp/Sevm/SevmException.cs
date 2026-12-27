using System;

namespace Sevm;

/// <summary>The status codes of sevm.h.</summary>
public enum SevmStatus
{
    Ok = 0,
    /// <summary>The guest finished.</summary>
    Halted = 1,
    InvalidBinary = 2,
    InvalidSignature = 3,
    UnresolvedSymbol = 4,
    OutOfBounds = 5,
    ReadOnlyWrite = 6,
    /// <summary>The guest failed, for example with a division by zero.</summary>
    Trap = 7,
    /// <summary>A host function suspended the guest.</summary>
    Yielded = 8,
    OutOfMemory = 9,
    InvalidArgument = 10
}

/// <summary>
/// An error of SEVM or of the guest. A host function can throw it to choose the status; the message of
/// any other exception becomes that of a <see cref="SevmStatus.Trap"/>.
/// </summary>
public sealed class SevmException : Exception
{
    public SevmException(SevmStatus status, string message) : this(status, message, null, null) { }

    internal SevmException(SevmStatus status, string message, string? guestStackTrace, Exception? inner)
        : base(message.Length != 0 ? message : status.ToString(), inner)
    {
        Status = status;
        GuestStackTrace = guestStackTrace ?? "";
    }

    public SevmStatus Status { get; }

    /// <summary>The functions of the guest that were running.</summary>
    public string GuestStackTrace { get; }

    /// <summary>
    /// The full name of the exception that the guest did not catch, such as "System.OutOfMemoryException". null if the call
    /// failed in another way. An exception of <see cref="SevmGuestException"/> has the name that the host gave it.
    /// </summary>
    public string? UncaughtType { get; internal set; }

    /// <summary>Its message, without its name.</summary>
    public string? UncaughtMessage { get; internal set; }
}

/// <summary>
/// A host function throws it to throw an exception in the guest, which can catch it. In a module written in C#, it arrives as
/// a System.HostException. If nothing catches it, the call fails with a <see cref="SevmException"/> whose
/// <see cref="SevmException.UncaughtType"/> is <see cref="TypeName"/>. All other exceptions end the call at once.
/// </summary>
public class SevmGuestException : Exception
{
    /// <param name="typeName">The name that the guest sees, such as "Game.UnknownItemException".</param>
    /// <param name="message">What went wrong.</param>
    public SevmGuestException(string typeName, string message) : base(message ?? "") =>
        TypeName = string.IsNullOrEmpty(typeName) ? throw new ArgumentException("The exception needs a type name.", nameof(typeName)) : typeName;

    public string TypeName { get; }
}
