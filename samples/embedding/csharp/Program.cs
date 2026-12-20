// Embeds SEVM in a .NET program. Argument: plugin.sevm
using System;
using Sevm;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: embedding plugin.sevm");
    return 2;
}

using var vm = new SevmVm();
string name = "plugin";

// The guest calls this as `log`. An exception from here would end the call of the guest.
vm.RegisterNative("app", "log", call =>
{
    string text = call.Cpu.ReadText(call.Argument<ulong>(0), call.Argument<int>(1));
    Console.WriteLine($"{name}: {text}");
});
vm.LoadModuleFile(args[0]);
using SevmCpu cpu = vm.CreateCpu();

// An array in guest memory.
ulong values = cpu.Allocate(3 * 4);
for (uint i = 0; i < 3; i++)
    cpu.Write(values + i * 4, (int)(i + 1) * 10);
Console.WriteLine($"sum = {cpu.Call<int>("sum", values, 3)}");
cpu.Free(values);

// An error of the guest does not harm the host.
try
{
    cpu.Call("divide", 1, 0);
}
catch (SevmException e)
{
    Console.WriteLine($"divide failed: {e.Message}");
}
return 0;
