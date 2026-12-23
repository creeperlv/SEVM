using System;
using System.IO;

namespace Sevm;

/// <summary>The errors that a program gets from a file system. The numbers are those of Linux, on every platform.</summary>
public enum SevmFileError
{
    NotPermitted = 1,
    NotFound = 2,
    IO = 5,
    BadFile = 9,
    OutOfMemory = 12,
    AccessDenied = 13,
    Busy = 16,
    Exists = 17,
    /// <summary>Source and target are in different file systems.</summary>
    CrossDevice = 18,
    NotADirectory = 20,
    IsADirectory = 21,
    Invalid = 22,
    TooManyOpenFiles = 24,
    TooLarge = 27,
    NoSpace = 28,
    NotSeekable = 29,
    ReadOnly = 30,
    BrokenPipe = 32,
    NameTooLong = 36,
    NotImplemented = 38,
    NotEmpty = 39,
    TooManyLinks = 40,
    Overflow = 75,
    NotSupported = 95
}

/// <summary>
/// An error with the number that the guest gets. A file system can throw it, or one of the usual exceptions:
/// <see cref="FileNotFoundException"/>, <see cref="DirectoryNotFoundException"/>, <see cref="UnauthorizedAccessException"/>,
/// <see cref="PathTooLongException"/>, <see cref="NotSupportedException"/>, <see cref="OutOfMemoryException"/>,
/// <see cref="InvalidDataException"/> and <see cref="IOException"/>. All others are bugs of the host: they end the program, and the call fails with them as the
/// inner exception.
/// </summary>
public sealed class SevmFileException : IOException
{
    public SevmFileException(SevmFileError error) : this(error, $"File error {error} ({(int)error})") { }
    public SevmFileException(SevmFileError error, string message) : base(message) => Error = error;

    public SevmFileError Error { get; }

    /// <summary>For code that calls a native function: throws if the result is an error.</summary>
    internal static long Check(long result, string? path = null)
    {
        if (result >= 0)
            return result;
        string what = path == null ? "" : $" with '{path}'";
        throw (SevmFileError)(-result) switch
        {
            SevmFileError.NotFound => new FileNotFoundException($"Could not find '{path}'.", path),
            SevmFileError.AccessDenied => new UnauthorizedAccessException($"Access denied{what}."),
            SevmFileError.NotImplemented => new NotSupportedException($"The file system does not support this{what}."),
            SevmFileError.OutOfMemory => new OutOfMemoryException(),
            _ when result == BclMethods.Fatal => new InvalidOperationException($"A file system failed{what}.", SevmCpu.PendingOnThread),
            SevmFileError error => new SevmFileException(error, $"File error {error} ({(int)error}){what}")
        };
    }

    /// <summary>The result of a function that native code called.</summary>
    internal static long ToResult(Exception e)
    {
        SevmFileError? error = e switch
        {
            SevmFileException f => f.Error,
            FileNotFoundException or DirectoryNotFoundException => SevmFileError.NotFound,
            UnauthorizedAccessException => SevmFileError.AccessDenied,
            PathTooLongException => SevmFileError.NameTooLong,
            NotSupportedException => SevmFileError.NotImplemented,
            OutOfMemoryException => SevmFileError.OutOfMemory,
            IOException io => FromHResult(io.HResult),
            InvalidDataException => SevmFileError.IO,
            _ => null
        };
        if (error is { } known)
            return -(long)known;
        SevmCpu.PendingOnThread = e;
        return BclMethods.Fatal;
    }

    /* .NET gives the codes of Windows with a prefix, and otherwise errno. */
    private static SevmFileError FromHResult(int code) => (uint)code switch
    {
        0x80070050 or 0x800700B7 or 17 => SevmFileError.Exists,
        0x80070091 or 39 or 66 => SevmFileError.NotEmpty, /* Linux and macOS */
        0x80070070 or 0x80070027 or 28 => SevmFileError.NoSpace,
        0x80070020 or 0x80070021 or 16 => SevmFileError.Busy,
        0x80070011 or 18 => SevmFileError.CrossDevice,
        0x80070013 or 30 => SevmFileError.ReadOnly,
        0x8007006D or 0x800700E8 or 32 => SevmFileError.BrokenPipe,
        20 => SevmFileError.NotADirectory,
        21 => SevmFileError.IsADirectory,
        _ => SevmFileError.IO
    };
}
