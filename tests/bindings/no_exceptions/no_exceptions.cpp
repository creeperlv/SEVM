#include "sevm.hpp"
#if __has_include("sevm_bcl.h")
#  include "sevm_bcl.hpp"
#endif
#if SEVM_HPP_EXCEPTIONS
#  error "compiled with exceptions"
#endif

int add_with_sevm(sevm::Vm& vm)
{
    (void)vm.set_syscall(0x100, 1, [](int a) { return a; });
    vm.set_module_resolver([](const std::string&) { return std::nullopt; });
    sevm::Result<sevm::Cpu> cpu = vm.cpu();
    return cpu ? cpu->call<int>("add", 1, 2).value() : 0;
}
