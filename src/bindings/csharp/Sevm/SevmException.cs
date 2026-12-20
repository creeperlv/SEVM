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
}
