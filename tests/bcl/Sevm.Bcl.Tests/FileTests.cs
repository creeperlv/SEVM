using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

namespace Sevm.Bcl.Tests;

/// <summary>Files at both sides, with the program of samples/files as the guest.</summary>
public sealed class FileTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("sevm-bcl-").FullName;
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void Threads()
    {
        using var without = new SevmVm();
        without.Attach(new SevmBclOptions());
        Assert.Throws<SevmException>(() => without.RunThreads());
        using var with = new SevmVm();
        with.Attach(new SevmBclOptions { EmulatedThreads = true });
        Assert.Equal(SevmStatus.Halted, with.RunThreads());
    }

    private static int Run(SevmBclOptions options)
    {
        using var vm = new SevmVm();
        vm.Attach(options);
        SevmModule program = vm.LoadModuleFile(Path.Combine(AppContext.BaseDirectory, "files_visits.sevm"));
        using SevmCpu cpu = vm.CreateCpu();
        return cpu.Call<int>(program.EntryPoint);
    }

    private static SevmBclOptions Options(SevmFileSystem root, Stream output, string name = "Ada")
    {
        var o = new SevmBclOptions { Out = output };
        o.Mounts["/"] = root;
        o.Mounts["/tmp"] = new SevmMemoryFileSystem();
        o.Mounts["/packed"] = new SevmMemoryFileSystem();
        o.Arguments.Add(name);
        return o;
    }

    [Fact]
    public void AProgramUsesFilesOfTheHost()
    {
        using var files = new SevmDirectoryFileSystem(directory);
        using var store = new SevmMemoryFileSystem(1 << 20);
        var output = new MemoryStream();
        var options = Options(files, output, "Zoë");
        options.Mounts["/packed"] = new GzipFileSystem(store);
        Assert.Equal(0, Run(options));
        Assert.Equal("1 visits, the last one by Zoë\n40000 bytes in /packed/report.txt\n/ has 2 directories and 1 file\n",
            Encoding.UTF8.GetString(output.ToArray())); /* and the stream is still open */
        Assert.Equal("visit 1: Zoë\n", File.ReadAllText(Path.Combine(directory, "test")));

        byte[] packed = store.ReadAllBytes("/report.txt");
        Assert.InRange(packed.Length, 20, 1000);
        using var reader = new StreamReader(new GZipStream(new MemoryStream(packed), CompressionMode.Decompress));
        Assert.Equal(string.Concat(Enumerable.Repeat("same line\n", 4000)), reader.ReadToEnd());
    }

    /// <summary>Throws what a test wants.</summary>
    private sealed class Failing(Func<Exception> make) : SevmFileSystem
    {
        public override Stream Open(string path, SevmOpenFlags flags, int permissions) => throw make();
    }

    [Fact]
    public void ExceptionsBecomeErrorsOfTheGuest()
    {
        var e = Assert.Throws<SevmException>(() => Run(Options(new Failing(() => new UnauthorizedAccessException()), Stream.Null)));
        Assert.Contains("Unhandled exception. System.UnauthorizedAccessException: Access denied to the path '", e.Message);
        Assert.Null(e.InnerException);

        /* A bug of the host is not hidden. */
        e = Assert.Throws<SevmException>(() => Run(Options(new Failing(() => new InvalidOperationException("bug")), Stream.Null)));
        Assert.Equal("bug", Assert.IsType<InvalidOperationException>(e.InnerException).Message);
        /* and does not appear again */
        e = Assert.Throws<SevmException>(() => Run(Options(new Failing(() => new UnauthorizedAccessException()), Stream.Null)));
        Assert.Null(e.InnerException);
    }

    public static TheoryData<Exception, SevmFileError> Errors => new()
    {
        { new SevmFileException(SevmFileError.TooManyLinks), SevmFileError.TooManyLinks },
        { new FileNotFoundException(), SevmFileError.NotFound }, { new DirectoryNotFoundException(), SevmFileError.NotFound },
        { new UnauthorizedAccessException(), SevmFileError.AccessDenied }, { new PathTooLongException(), SevmFileError.NameTooLong },
        { new NotSupportedException(), SevmFileError.NotImplemented }, { new OutOfMemoryException(), SevmFileError.OutOfMemory },
        { new InvalidDataException(), SevmFileError.IO }, { new IOException(), SevmFileError.IO },
        { new IOException("", unchecked((int)0x80070070)), SevmFileError.NoSpace }, { new IOException("", 28), SevmFileError.NoSpace }
    };

    [Theory, MemberData(nameof(Errors), DisableDiscoveryEnumeration = true)]
    public void ErrorNumbers(Exception e, SevmFileError error) => Assert.Equal(-(long)error, SevmFileException.ToResult(e));

    [Fact]
    public void ErrorsOfTheSystemHaveTheirNumbers()
    {
        string file = Path.Combine(directory, "file");
        File.WriteAllText(file, "");
        var e = Assert.ThrowsAny<Exception>(() => new FileStream(file, FileMode.CreateNew));
        Assert.Equal(-(long)SevmFileError.Exists, SevmFileException.ToResult(e));
        e = Assert.ThrowsAny<Exception>(() => Directory.Delete(directory));
        Assert.Equal(-(long)SevmFileError.NotEmpty, SevmFileException.ToResult(e));
    }

    public static TheoryData<bool> Both => [false, true];

    /// <summary>The functions of the native file systems from .NET.</summary>
    [Theory, MemberData(nameof(Both))]
    public void NativeFileSystems(bool memory)
    {
        using SevmNativeFileSystem fs = memory ? new SevmMemoryFileSystem() : new SevmDirectoryFileSystem(directory);
        fs.CreateDirectory("/d", 0x1ED);
        fs.WriteAllText("/d/a", "héllo");
        Assert.Equal("héllo", fs.ReadAllText("/d/a"));
        string longName = new('n', 200);
        fs.WriteAllBytes("/d/" + longName, []);
        Assert.Equal(["a", longName], fs.List("/d").Order());
        Assert.Empty(fs.ReadAllBytes("/d/" + longName));

        SevmFileInfo info = fs.GetInfo("/d/a", true);
        Assert.Equal((SevmFileType.File, 6L), (info.Type, info.Size));
        Assert.InRange(info.LastWrite, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.Equal(SevmFileType.Directory, fs.GetInfo("/d", true).Type);
        var time = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
        fs.SetTimes("/d/a", time, time);
        Assert.Equal(time, fs.GetInfo("/d/a", false).LastWrite);
        fs.SetPermissions("/d/a", 0x1A4);
        fs.Rename("/d/a", "/b");

        using (Stream s = fs.Open("/b", SevmOpenFlags.ReadWrite, 0))
        {
            Assert.Equal((true, true, true, 6L, 0L), (s.CanRead, s.CanWrite, s.CanSeek, s.Length, s.Position));
            s.Seek(-1, SeekOrigin.End);
            s.Write([1, 2, 3], 1, 2);
            Assert.Equal((7L, 7L), (s.Length, s.Position));
            s.SetLength(2);
            Assert.Equal((2L, 2L), (s.Length, s.Position));
            s.Position = 0;
            var bytes = new byte[5];
            Assert.Equal(2, s.Read(bytes, 1, 4));
            Assert.Equal(new byte[] { 0, (byte)'h', 0xC3, 0, 0 }, bytes);
            Assert.Equal(0, s.Read(bytes, 0, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Read(bytes, 3, 3));
            s.Dispose();
            Assert.False(s.CanRead);
            Assert.Throws<ObjectDisposedException>(() => s.Length);
        }
        Assert.Throws<FileNotFoundException>(() => fs.ReadAllBytes("/none"));
        Assert.Throws<FileNotFoundException>(() => fs.GetInfo("/none", true));
        Assert.Equal(SevmFileError.NotEmpty, Assert.Throws<SevmFileException>(() => fs.DeleteDirectory("/d")).Error);
        var link = Record.Exception(() => fs.CreateSymbolicLink("a", "/l"));
        Assert.Equal(-(long)(memory ? SevmFileError.NotImplemented : SevmFileError.NotPermitted), SevmFileException.ToResult(link!));
        Assert.Throws<ArgumentException>(() => fs.ReadAllBytes("/d/../b"));
        fs.DeleteFile("/d/" + longName);
        fs.DeleteDirectory("/d");
        fs.DeleteFile("/b");
        Assert.Empty(fs.List("/"));
    }

    [Fact]
    public void LimitsOfTheNativeFileSystems()
    {
        using var small = new SevmMemoryFileSystem(1000);
        Assert.Equal(SevmFileError.NoSpace, Assert.Throws<SevmFileException>(() => small.WriteAllBytes("/a", new byte[2000])).Error);
        using var readOnly = new SevmDirectoryFileSystem(directory, readOnly: true);
        Assert.Equal(SevmFileError.ReadOnly, Assert.Throws<SevmFileException>(() => readOnly.WriteAllBytes("/a", [])).Error);
        Assert.Throws<DirectoryNotFoundException>(() => new SevmDirectoryFileSystem(Path.Combine(directory, "none")));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SevmMemoryFileSystem(-1));
    }

    [Fact]
    public void GzipFilesCanBeChanged()
    {
        using var store = new SevmMemoryFileSystem();
        var fs = new GzipFileSystem(store);
        fs.WriteAllText("/a", new string('x', 100_000));
        Assert.True(store.GetInfo("/a", true).Size < 1000);
        Assert.Equal(100_000, fs.GetInfo("/a", true).Size);
        using (Stream s = fs.Open("/a", SevmOpenFlags.ReadWrite, 0))
        {
            s.Position = 10;
            s.WriteByte((byte)'y');
            s.SetLength(12);
        }
        Assert.Equal("xxxxxxxxxxyx", fs.ReadAllText("/a"));
        using (Stream s = fs.Open("/a", SevmOpenFlags.Read, 0))
            Assert.False(s.CanWrite);
        store.WriteAllText("/a", "not gzip");
        Assert.Throws<InvalidDataException>(() => fs.ReadAllBytes("/a"));
    }

    [Fact]
    public void WrongOptions()
    {
        void Fails(Action<SevmBclOptions> change)
        {
            using var fs = new SevmMemoryFileSystem();
            var output = new MemoryStream();
            var o = Options(fs, output);
            change(o);
            using var vm = new SevmVm();
            Assert.ThrowsAny<ArgumentException>(() => vm.Attach(o));
            Assert.True(output.CanWrite);
        }
        Fails(o => o.Mounts["relative"] = o.Mounts["/"]);
        Fails(o => o.Mounts["/a/../b"] = o.Mounts["/"]);
        Fails(o => o.Mounts["/x"] = null!);
        Fails(o => o.Directory = "x");
        Fails(o => o.Directory = null!);
        Fails(o => o.Environment["a=b"] = "");
        Fails(o => o.Arguments.Add("a\0b"));
    }

    [Fact]
    public void AVmKeepsItsFileSystems()
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (SevmVm, WeakReference) Create()
        {
            var fs = new GzipFileSystem(new SevmMemoryFileSystem());
            var vm = new SevmVm();
            vm.Attach(Options(fs, new MemoryStream()));
            return (vm, new WeakReference(fs));
        }
        static void Collect()
        {
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        var (vm, fs) = Create();
        Collect();
        Assert.True(fs.IsAlive);
        SevmModule program = vm.LoadModuleFile(Path.Combine(AppContext.BaseDirectory, "files_visits.sevm"));
        using (SevmCpu cpu = vm.CreateCpu())
            Assert.Equal(0, cpu.Call<int>(program.EntryPoint));
        vm.Dispose();
        vm = null!;
        Collect();
        Assert.False(fs.IsAlive);
    }
}
