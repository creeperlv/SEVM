using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Sevm;

/// <summary>What a program finds in its VM. Everything that is not set here does not exist for it.</summary>
public sealed class SevmBclOptions
{
    /// <summary>
    /// File systems by the path where the guest finds them, such as "/" or "/tmp". The longest match wins. Without any, the
    /// program finds no files.
    /// </summary>
    public IDictionary<string, SevmFileSystem> Mounts { get; } = new Dictionary<string, SevmFileSystem>(StringComparer.Ordinal);

    /// <summary>The current directory at first.</summary>
    public string Directory { get; set; } = "/";

    /// <summary>For Main.</summary>
    public IList<string> Arguments { get; } = [];

    /// <summary>The environment variables. Changes by the program stay in its VM.</summary>
    public IDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Standard input. The VM does not close these three streams.</summary>
    public Stream? In { get; set; }
    /// <summary>Standard output.</summary>
    public Stream? Out { get; set; }
    /// <summary>Standard error.</summary>
    public Stream? Error { get; set; }

    /// <summary>Standard streams that are not set are those of this process, instead of closed.</summary>
    public bool InheritStdio { get; set; }

    /// <summary>Allows sockets, with all networks that this process can reach.</summary>
    public bool AllowNetwork { get; set; }

    /// <summary>Allows starting programs and sending signals, with all rights of this process.</summary>
    public bool AllowProcesses { get; set; }

    /// <summary>
    /// Threads for the program, which take turns, see <see cref="SevmVm.EnableEmulatedThreads"/>. A thread that waits for a file or a
    /// socket holds up all others.
    /// </summary>
    public bool EmulatedThreads { get; set; }
}

/// <summary>
/// The native part of the .NET library for guests: System.Console, System.IO, System.Environment and so on of
/// Sevm.Net.Standard work in a VM after <see cref="Attach"/>.
/// </summary>
public static unsafe class SevmBcl
{
    /// <summary>
    /// Gives the VM the syscalls of the library. Call it before any CPU runs. The VM keeps the file systems until it ends,
    /// and then closes the files that the program left open.
    /// </summary>
    /// <exception cref="ArgumentException">A path or variable in the options is not valid.</exception>
    public static void Attach(this SevmVm vm, SevmBclOptions options)
    {
        if (vm == null)
            throw new ArgumentNullException(nameof(vm));
        if (options == null)
            throw new ArgumentNullException(nameof(options));
        uint abi = BclMethods.SEVMBcl_GetAbiVersion();
        if (abi != BclMethods.AbiVersion)
            throw new NotSupportedException($"The native SEVM.Bcl library has ABI version {abi}, but this package needs {BclMethods.AbiVersion}.");

        using var memory = new NativeTexts();
        KeyValuePair<string, SevmFileSystem>[] places = [.. options.Mounts];
        FileSystemHandle[] tables = [.. places.Select(p => (p.Value ?? throw new ArgumentException($"There is no file system for {p.Key}.", nameof(options))).Table)];
        var config = new NativeConfig
        {
            StructSize = (uint)sizeof(NativeConfig),
            Flags = (options.InheritStdio ? 1u : 0) | (options.AllowNetwork ? 2u : 0) | (options.AllowProcesses ? 4u : 0) | (options.EmulatedThreads ? 8u : 0),
            MountCount = (uint)places.Length,
            Directory = memory.Add(options.Directory),
            Args = memory.AddList(options.Arguments),
            Env = memory.AddList(options.Environment.Select(v => v.Key.IndexOf('=') < 0 ? $"{v.Key}={v.Value}"
                : throw new ArgumentException($"'{v.Key}' is not a name for a variable.", nameof(options))))
        };
        var mounts = new NativeMount[places.Length];
        int held = 0;
        IntPtr bcl = IntPtr.Zero;
        var status = SevmStatus.InvalidArgument;
        try
        {
            for (; held < places.Length; held++)
            {
                byte* path = memory.Add(places[held].Key);
                bool added = false;
                tables[held].DangerousAddRef(ref added);
                mounts[held] = new NativeMount { Path = path, Fs = tables[held].DangerousGetHandle() };
            }
            /* Nothing can fail from here on, so the library closes these. */
            config.In = Standard(options.In);
            config.Out = Standard(options.Out);
            config.Error = Standard(options.Error);
            fixed (NativeMount* m = mounts)
            {
                config.Mounts = m;
                status = BclMethods.SEVMBcl_Attach(vm.Handle, &config, &bcl);
            }
        }
        finally
        {
            if (status != SevmStatus.Ok)
                for (int i = 0; i < held; i++)
                    tables[i].DangerousRelease();
        }
        if (status == SevmStatus.InvalidArgument)
            throw new ArgumentException("A mount, the directory or a variable is not valid. Paths must be absolute, without '.', '..' and a '/' at the end.", nameof(options));
        if (status != SevmStatus.Ok)
            throw new SevmException(status, "cannot attach SEVM.Bcl");
        IntPtr attached = bcl;
        vm.Handle.AddRelease(() =>
        {
            BclMethods.SEVMBcl_Free(attached);
            foreach (FileSystemHandle table in tables)
                table.DangerousRelease();
            GC.KeepAlive(places); /* the tables refer to their objects weakly */
        });
    }

    private static NativeFile Standard(Stream? stream) =>
        stream == null ? default : OpenStream.ToNative(new OpenStream(stream, null, "", false, false));

    private sealed class NativeTexts : IDisposable
    {
        private readonly List<IntPtr> blocks = [];

        private IntPtr Allocate(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            blocks.Add(p);
            return p;
        }

        public byte* Add(string text)
        {
            if (text != null && text.IndexOf('\0') >= 0)
                throw new ArgumentException("A text in the options contains NUL.");
            byte[] bytes = Text.ToNative(text!);
            IntPtr p = Allocate(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            return (byte*)p;
        }

        public byte** AddList(IEnumerable<string> texts)
        {
            string[] all = [.. texts];
            var list = (byte**)Allocate((all.Length + 1) * sizeof(byte*));
            for (int i = 0; i < all.Length; i++)
                list[i] = Add(all[i]);
            list[all.Length] = null;
            return list;
        }

        public void Dispose()
        {
            foreach (IntPtr p in blocks)
                Marshal.FreeHGlobal(p);
        }
    }
}
