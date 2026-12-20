// Embeds SEVM in a C++ program. Argument: plugin.sevm
#include <sevm.hpp>

#include <iostream>

int main(int argc, char** argv)
{
    if (argc != 2) {
        std::cerr << "usage: embedding_cpp plugin.sevm\n";
        return 2;
    }
    try {
        sevm::Vm vm = sevm::Vm::create().value();
        std::string name = "plugin";

        // The guest calls this as `log`. An exception from here would end the call of the guest.
        vm.register_native("app", "log", [&name](sevm::CpuView cpu, sevm::Ptr text, std::uint32_t length) {
            std::vector<std::uint8_t> bytes = cpu.read_bytes(text, length).value();
            std::cout << name << ": " << std::string(bytes.begin(), bytes.end()) << "\n";
        }).value();
        vm.load_file(argv[1]).value();
        sevm::Cpu cpu = vm.cpu().value();

        // An array in guest memory.
        sevm::Ptr values = cpu.alloc(3 * 4).value();
        for (std::uint32_t i = 0; i < 3; i++)
            cpu.write(values + i * 4, std::int32_t(i + 1) * 10).value();
        std::int32_t sum = cpu.call<std::int32_t>("sum", values, 3).value();
        std::cout << "sum = " << sum << "\n";
        cpu.free(values).value();

        // An error of the guest does not harm the host.
        if (sevm::Result<std::int32_t> r = cpu.call<std::int32_t>("divide", 1, 0); !r)
            std::cout << "divide failed: " << r.error().message << "\n";
        return 0;
    } catch (const sevm::Exception& e) {
        std::cerr << "error: " << e.what() << "\n";
        return 1;
    }
}
