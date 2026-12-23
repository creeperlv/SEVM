// Runs .NET programs for SEVM, and decides where their files are.
using System;
using System.IO;
using Sevm;

string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sevm-files", "vm");
string instance = Path.Combine(app, "instance"), packed = Path.Combine(app, "packed");
int next = 0;
for (; next + 1 < args.Length && args[next] is "--instance" or "--packed"; next += 2)
    if (args[next] == "--instance")
        instance = args[next + 1];
    else
        packed = args[next + 1];
if (next >= args.Length)
{
    Console.Error.WriteLine("usage: host [--instance directory] [--packed directory] program.sevm [arguments]");
    return 2;
}

try
{
    Directory.CreateDirectory(instance);
    Directory.CreateDirectory(packed);
    using var files = new SevmDirectoryFileSystem(instance);
    using var archive = new SevmDirectoryFileSystem(packed);
    using var temporary = new SevmMemoryFileSystem(limit: 16 << 20);

    var options = new SevmBclOptions { InheritStdio = true };
    options.Mounts["/"] = files;                            // "/test" of the guest is "test" in the directory
    options.Mounts["/packed"] = new GzipFileSystem(archive); // compressed on the disk
    options.Mounts["/tmp"] = temporary;                     // never on a disk
    foreach (string argument in args[(next + 1)..])
        options.Arguments.Add(argument);

    using var vm = new SevmVm();
    vm.EnableGC(); // only for programs that use the garbage collector
    vm.Attach(options);
    SevmModule program = vm.LoadModuleFile(args[next]);
    if (program.EntryPoint == 0)
    {
        Console.Error.WriteLine($"{args[next]} has no Main");
        return 1;
    }
    using SevmCpu cpu = vm.CreateCpu();
    return cpu.Call<int>(program.EntryPoint);
}
catch (SevmException e)
{
    Console.Error.WriteLine($"{e.Message}\n{e.GuestStackTrace}{e.InnerException}");
    return 1;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
