using System;
using System.Collections.Generic;
using System.IO;
using Sevm;

/// <summary>
/// The syscalls fopen, fread, fwrite and fclose, with the arguments and results of the functions in BSD's stdio.h.
/// The standard streams are files, as on BSD: /dev/stdin, /dev/stdout and /dev/stderr, on every operating system.
/// </summary>
/// <remarks>The guest can open every file that this process can. To restrict it, check the path in Open.</remarks>
internal sealed class StdioSyscalls : IDisposable
{
    public const ushort Namespace = 0x0100; // The first one that is free for hosts.

    // The numbers of read, write, open and close on BSD.
    public const ushort FRead = 3, FWrite = 4, FOpen = 5, FClose = 6;

    private const int Eof = -1;

    private sealed record OpenFile(Stream Stream, bool Append);

    // A FILE* of the guest is only a number, so it cannot reach memory of the host. 0 is NULL.
    private readonly Dictionary<ulong, OpenFile> files = [];
    private ulong last;

    public StdioSyscalls(SevmVm vm)
    {
        vm.SetSyscall(Namespace, FOpen, Open);
        vm.SetSyscall(Namespace, FRead, Read);
        vm.SetSyscall(Namespace, FWrite, Write);
        vm.SetSyscall(Namespace, FClose, Close);
    }

    /// <summary>Closes what the guest left open.</summary>
    public void Dispose()
    {
        foreach (OpenFile file in files.Values)
            file.Stream.Dispose();
        files.Clear();
    }

    // FILE *fopen(const char *path, const char *mode): NULL after an error
    private void Open(SevmCall call)
    {
        string path = call.Cpu.ReadCString(call.Argument<ulong>(0));
        string mode = call.Cpu.ReadCString(call.Argument<ulong>(1));
        OpenFile? file;
        try
        {
            file = Open(path, mode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            file = null;
        }
        if (file == null)
        {
            call.Return(0UL);
            return;
        }
        files.Add(++last, file);
        call.Return(last);
    }

    private static OpenFile? Open(string path, string mode)
    {
        // b changes nothing, because all files are binary. It may stand before or after +.
        (FileMode Mode, FileAccess Access)? how = mode.Replace("b", "") switch
        {
            "r" => (FileMode.Open, FileAccess.Read),
            "r+" => (FileMode.Open, FileAccess.ReadWrite),
            "w" => (FileMode.Create, FileAccess.Write),
            "w+" => (FileMode.Create, FileAccess.ReadWrite),
            "a" => (FileMode.OpenOrCreate, FileAccess.Write),
            "a+" => (FileMode.OpenOrCreate, FileAccess.ReadWrite),
            _ => null
        };
        if (how is not var (fileMode, access))
            return null;
        Stream? stream = (path, access) switch
        {
            // Buffered, so that a guest can read single bytes. It still gets each line as soon as it is there.
            ("/dev/stdin", FileAccess.Read) => new BufferedStream(Console.OpenStandardInput()),
            ("/dev/stdout", FileAccess.Write) => Console.OpenStandardOutput(),
            ("/dev/stderr", FileAccess.Write) => Console.OpenStandardError(),
            ("/dev/stdin" or "/dev/stdout" or "/dev/stderr", _) => null,
            _ => new FileStream(path, fileMode, access, FileShare.ReadWrite | FileShare.Delete)
        };
        if (stream == null)
            return null;
        bool append = mode[0] == 'a' && stream.CanSeek;
        if (append)
            stream.Seek(0, SeekOrigin.End);
        return new OpenFile(stream, append);
    }

    // size_t fread(void *ptr, size_t size, size_t nmemb, FILE *stream): fewer than nmemb at the end or after an error
    private void Read(SevmCall call)
    {
        Stream stream = File(call, 3).Stream;
        if (!TryGetLength(call, out ulong size, out uint length) || !stream.CanRead)
            return; // The result is 0.

        // Direct access to the memory of the guest. This fails if the range is not inside one block.
        using SevmPin memory = call.Cpu.Pin(call.Argument<ulong>(0), length, writable: true);
        int done = 0;
        try
        {
            for (int n = 1; n > 0 && done < length; done += n)
                n = stream.Read(memory.Span[done..]);
        }
        catch (IOException)
        {
            // What was read until here counts.
        }
        call.Return((ulong)done / size);
    }

    // size_t fwrite(const void *ptr, size_t size, size_t nmemb, FILE *stream): fewer than nmemb after an error
    private void Write(SevmCall call)
    {
        OpenFile file = File(call, 3);
        if (!TryGetLength(call, out ulong size, out uint length) || !file.Stream.CanWrite)
            return;
        using SevmPin memory = call.Cpu.Pin(call.Argument<ulong>(0), length, writable: false);
        try
        {
            if (file.Append)
                file.Stream.Seek(0, SeekOrigin.End);
            file.Stream.Write(memory.Span);
            call.Return(length / size);
        }
        catch (IOException)
        {
            // The result is 0.
        }
    }

    // int fclose(FILE *stream): 0, or EOF after an error. The stream is closed in both cases.
    private void Close(SevmCall call)
    {
        OpenFile file = File(call, 0);
        files.Remove(call.Argument<ulong>(0));
        try
        {
            file.Stream.Dispose();
        }
        catch (IOException)
        {
            call.Return(Eof);
        }
    }

    // In C, a wrong FILE* is undefined behaviour. Here it ends the guest.
    private OpenFile File(SevmCall call, int argument) =>
        files.TryGetValue(call.Argument<ulong>(argument), out OpenFile? file) ? file
            : throw new SevmException(SevmStatus.InvalidArgument, "the stream is not open");

    // Arguments 1 and 2 are the size and number of the elements. False if there is nothing to do.
    private static bool TryGetLength(SevmCall call, out ulong size, out uint length)
    {
        size = call.Argument<ulong>(1);
        ulong count = call.Argument<ulong>(2);
        length = 0;
        if (size == 0 || count == 0)
            return false;
        if (count > int.MaxValue / size)
            throw new SevmException(SevmStatus.OutOfBounds, "the buffer is too large");
        length = (uint)(size * count);
        return true;
    }
}
