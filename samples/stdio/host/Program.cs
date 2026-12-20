// Runs a SEVM program that has fopen, fread, fwrite and fclose, and nothing else.
using System;
using System.IO;
using Sevm;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: host program.sevm");
    return 2;
}

try
{
    using var vm = new SevmVm();
    using var files = new StdioSyscalls(vm);

    // Optional: the message of an error in the guest, such as an index out of range.
    vm.SetSyscall(0x0001, 0x0002, call => throw new SevmException(SevmStatus.Trap,
        call.Cpu.ReadText(call.Argument<ulong>(0), call.Argument<int>(1))));

    SevmModule program = vm.LoadModuleFile(args[0]);
    if (program.EntryPoint == 0)
    {
        Console.Error.WriteLine($"{args[0]} has no Main");
        return 1;
    }
    using SevmCpu cpu = vm.CreateCpu();
    return cpu.Call<int>(program.EntryPoint);
}
catch (SevmException e)
{
    Console.Error.WriteLine($"{e.Message}\n{e.GuestStackTrace}");
    return 1;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
