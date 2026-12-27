// The C++ wrapper. Arguments: guest.sevm, helper.sevm, other.sevm
#include "sevm.hpp"
#include "sevm_test.h"

#include <atomic>
#include <chrono>
#include <thread>

using namespace sevm;

static std::string guest_path, helper_path, module_path;

#define CHECK_OK(result)                                                        \
    do {                                                                        \
        auto&& r_ = (result);                                                   \
        if (!r_.ok())                                                           \
            std::fprintf(stderr, "error: %s\n", r_.error().message.c_str());    \
        CHECK(r_.ok());                                                         \
    } while (0)
#define CHECK_ERROR(result, expected, text)                                     \
    do {                                                                        \
        auto&& r_ = (result);                                                   \
        CHECK(!r_.ok());                                                        \
        if (!r_.ok()) {                                                         \
            CHECK_EQ(static_cast<int>(r_.error().status), static_cast<int>(expected)); \
            if (r_.error().message.find(text) == std::string::npos) {           \
                std::fprintf(stderr, "message: %s\n", r_.error().message.c_str()); \
                CHECK(false);                                                   \
            }                                                                   \
        }                                                                       \
    } while (0)

static std::int64_t free_function(CpuView, std::int32_t a, std::uint8_t b) { return std::int64_t{a} * 100 + b; }
static Result<std::int64_t> clock_function(std::int64_t v) { return v + 1; }

// A VM with the guest module and these host functions at 0x0100:1 and "host" "clock".
static Vm new_vm(const Config& config = {})
{
    Vm vm = Vm::create(config).value();
    vm.set_module_resolver([](const std::string& name) -> std::optional<std::vector<std::uint8_t>> {
        return name == "helper" ? Vm::read_file(helper_path) : std::nullopt;
    });
    vm.set_syscall(0x100, 1, free_function).value();
    vm.register_native("host", "clock", clock_function).value();
    vm.load_file(guest_path).value();
    return vm;
}

static void calls()
{
    Vm vm = new_vm();
    Cpu cpu = vm.cpu().value();
    CHECK_EQ(cpu.call<std::int32_t>("add", 20, -22).value(), -2);
    CHECK_EQ(cpu.call<std::int64_t>("add", INT32_MAX, 1).value(), INT32_MIN);
    CHECK(cpu.call<double>("kinds", std::int8_t{-1}, std::uint8_t{200}, std::int16_t{-300}, std::uint16_t{60000},
                           4000000000u, std::int64_t{-5}, 0.5f, 0.25).value() == 4000060000.0 - 106 + 0.75);
    std::int64_t one = 1;
    CHECK_EQ(cpu.call<std::int64_t>("sum20", one, one, one, one, one, one, one, one, one, one, one, one, one, one, one,
                                    std::int64_t{10}, one, one, one, std::int64_t{100}).value(), 321);
    CHECK_EQ(cpu.call<std::int32_t>(vm.find("guest!add").value(), 1, 2).value(), 3);
    CHECK_OK(cpu.call("triple_twice", one));
    CHECK_EQ(cpu.reg<std::int64_t>(0), 9);
    CHECK_OK(cpu.call("exit_now"));
    CHECK_EQ(cpu.exit_code(), 77);
    CHECK_ERROR(vm.find("missing"), Status::UnresolvedSymbol, "missing");
    CHECK_ERROR(cpu.call("missing"), Status::UnresolvedSymbol, "missing");
}

static void host_functions()
{
    Vm vm = new_vm();
    int state = 5;
    auto owned = std::make_unique<int>(7); // callables may be move-only
    std::int64_t many[18] = {};
    CHECK_OK(vm.set_syscall(0x100, 2, [&many](std::int64_t a, std::int64_t b, std::int64_t c, std::int64_t d, std::int64_t e,
        std::int64_t f, std::int64_t g, std::int64_t h, std::int64_t i, std::int64_t j, std::int64_t k, std::int64_t l,
        std::int64_t m, std::int64_t n, std::int64_t o, std::int64_t p, std::int64_t q, std::int8_t r) {
        std::int64_t all[] = {a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r};
        std::copy(std::begin(all), std::end(all), many);
        return many[17];
    }));
    Cpu cpu = vm.cpu().value();
    CHECK_EQ(cpu.call<std::int64_t>("call_syscall", -3, std::uint8_t{4}).value(), -296);
    CHECK_EQ(cpu.call<std::int64_t>("call_clock", std::int64_t{8}).value(), 9);
    CHECK_EQ(cpu.call<std::int64_t>("call_many").value(), 18);
    for (int i = 0; i < 18; i++)
        CHECK_EQ(many[i], i + 1);

    CHECK_OK(vm.set_syscall(0x100, 1, [&state, owned = std::move(owned)]() mutable { state += (*owned)++; }));
    CHECK_ERROR(cpu.call("call_syscall", 1, 2), Status::InvalidArgument, "expected 0 arguments, got 2");
    CHECK_EQ(state, 5);
    CHECK_OK(vm.set_syscall(0x100, 1, [&state](const HostCall& c) {
        state = static_cast<int>(c.arg<std::int32_t>(1).value()) + c.count() * 10 + c.namespace_id() + c.function_id();
        c.ret(c.arg<std::int32_t>(0).value() == 1);
        CHECK(!c.arg<int>(2).ok());
    }));
    CHECK(cpu.call<bool>("call_syscall", 1, 2).value());
    CHECK_EQ(state, 279);
    CHECK_OK(vm.set_syscall(0x100, 2, [](const HostCall& c) -> Result<std::int64_t> {
        return c.arg<std::int64_t>(17, 18).value() * 2;
    }));
    CHECK_EQ(cpu.call<std::int64_t>("call_many").value(), 36);
    CHECK_ERROR(vm.set_syscall(0, 1, [] {}), Status::InvalidArgument, "");
}

struct Counted {
    static int alive;
    Counted() { alive++; }
    Counted(const Counted&) { alive++; }
    Counted(Counted&&) noexcept { alive++; }
    ~Counted() { alive--; }
};
int Counted::alive = 0;

static void errors()
{
    Vm vm = new_vm();
    std::string panic;
    vm.set_panic_handler([&panic](CpuView c, const Error& e) { panic = e.message + "\n" + c.stack_trace(); });
    Cpu cpu = vm.cpu().value();
    CHECK_ERROR(cpu.call<std::int32_t>("divide", 1, 0), Status::Trap, "division by zero");
    CHECK(panic.find("at guest!divide") != std::string::npos);
    CHECK(cpu.stack_trace().find("at guest!divide") != std::string::npos);
    CHECK_EQ(cpu.call<std::int32_t>("divide", 6, 3).value(), 2); /* the CPU is still usable */

    CHECK_OK(vm.set_syscall(0x100, 1, [counted = Counted()](std::int32_t a, std::int32_t) -> Result<int> {
        Counted local;
        if (a == 1)
            throw std::runtime_error("from a handler");
        if (a == 2)
            throw 5;
        return Error{Status::ReadonlyWrite, "an error"};
    }));
    CHECK_EQ(Counted::alive, 1);
    CHECK_ERROR(cpu.call("call_syscall", 1, 0), Status::Trap, "from a handler");
    CHECK_ERROR(cpu.call("call_syscall", 2, 0), Status::Trap, "unknown exception");
    CHECK_ERROR(cpu.call("call_syscall", 3, 0), Status::ReadonlyWrite, "an error");
    CHECK_EQ(Counted::alive, 1);
    CHECK_OK(vm.set_syscall(0x100, 1, [] { return Status::OutOfMemory; }));
    CHECK_EQ(Counted::alive, 0);

    bool thrown = false;
    try {
        (void)cpu.call<int>("divide", 1, 0).value();
    } catch (const Exception& e) {
        thrown = e.status() == Status::Trap && std::string(e.what()).find("division") != std::string::npos;
    }
    CHECK(thrown);
    CHECK_EQ(cpu.call<int>("divide", 1, 0).value_or(-1), -1);
}

/* Exceptions that the guest can catch */
static void guest_exceptions()
{
    Vm vm = new_vm();
    std::string panic;
    vm.set_panic_handler([&panic](CpuView c, const Error&) { panic = c.uncaught_type(); });
    Cpu cpu = vm.cpu().value();
    CHECK_OK(vm.set_syscall(0x100, 1, [](std::int32_t id, std::int32_t) -> Result<int> {
        if (id == 1)
            return Error{Status::Trap, "no item 1", "Game.BadItem"};
        return id;
    }));
    CHECK_EQ(cpu.call<int>("catch_syscall", 5, 0).value(), 5);
    CHECK_EQ(cpu.call<int>("catch_syscall", 1, 0).value(), SEVM_EXC_HOST);
    CHECK(cpu.uncaught_type().empty() && panic.empty());
    CHECK_ERROR(cpu.call("call_syscall", 1, 0), Status::Trap, "Unhandled exception. Game.BadItem: no item 1");
    CHECK(cpu.uncaught_type() == "Game.BadItem" && cpu.uncaught_message() == "no item 1" && panic == "Game.BadItem");

    CHECK_OK(vm.set_syscall(0x100, 1, [](const HostCall&) -> Result<void> { return Error{Status::ReadonlyWrite, "a trap"}; }));
    CHECK_ERROR(cpu.call("catch_syscall", 1, 0), Status::ReadonlyWrite, "a trap");
    CHECK(cpu.uncaught_type().empty() && cpu.uncaught_message().empty());

    const Ptr text = cpu.alloc(8).value();
    CHECK_OK(cpu.write_bytes(text, "TypeText", 8));
    CHECK_ERROR(cpu.call("uncaught", text, 4, text + 4, 4), Status::Trap, "division by zero");
    CHECK(cpu.uncaught_type() == "Type" && cpu.uncaught_message() == "Text");
}

static void nested()
{
    Vm vm = new_vm();
    int kept = 0;
    CHECK_OK(vm.set_syscall(0x100, 3, [&kept](CpuView c, Ptr function, std::int32_t v) -> Result<std::int32_t> {
        Result<std::int32_t> r = c.call_nested<std::int32_t>(function, v);
        if (!r)
            return r.error();
        kept++;
        return *r + 1;
    }));
    Cpu cpu = vm.cpu().value();
    CHECK_EQ(cpu.call<std::int32_t>("call_nested", 10, 0).value(), 21);
    CHECK_ERROR(cpu.call<std::int32_t>("call_nested", 10, 1), Status::Trap, "division by zero");
    CHECK_EQ(kept, 1);
    CHECK_ERROR(cpu.call_nested(vm.find("add").value(), 1, 2), Status::InvalidArgument, "nested");
}

static void coroutines()
{
    Vm vm = new_vm();
    int left = 3;
    CHECK_OK(vm.set_syscall(0x100, 4, [&left](const HostCall& c) {
        c.ret(left);
        return left-- ? Status::Yielded : Status::Ok;
    }));
    Cpu cpu = vm.cpu().value();
    int yields = 0;
    Result<Status> s = cpu.call_coroutine("coroutine");
    for (; s && *s == Status::Yielded; s = cpu.run())
        yields++;
    CHECK_OK(s);
    CHECK_EQ(yields, 3);
    CHECK_EQ(cpu.reg<std::int64_t>(0), 6);

    cpu.set_reg(0, 5);
    cpu.set_reg(1, 6);
    CHECK_OK(cpu.begin(vm.find("add").value()));
    CHECK(cpu.step().value() == Status::Ok);
    CHECK(cpu.run(100).value() == Status::Halted);
    CHECK_EQ(cpu.reg<std::int32_t>(0), 11);
}

static int released;
static void memory()
{
    static std::uint8_t mapped[4] = {1, 2, 3, 4};
    Vm vm = new_vm();
    Cpu cpu = vm.cpu().value();
    Ptr p = cpu.alloc(16).value();
    CHECK_EQ(cpu.size(p), 16);
    CHECK_OK(cpu.write(p, -2.5));
    CHECK(cpu.read<double>(p).value() == -2.5);
    CHECK_OK(cpu.write(p + 8, std::int16_t{-7}));
    CHECK_EQ(cpu.read<std::int16_t>(p + 8).value(), -7);
    CHECK_ERROR(cpu.read<std::int64_t>(p + 9), Status::OutOfBounds, "");
    CHECK_ERROR(cpu.read<int>(0), Status::OutOfBounds, "");
    CHECK_ERROR(cpu.write(vm.find("constant").value(), 1), Status::ReadonlyWrite, "");
    CHECK_EQ(cpu.read<std::int32_t>(vm.find("constant").value()).value(), 42);
    p = cpu.realloc(p, 32).value();
    CHECK_OK(cpu.write_bytes(p + 20, "abc", 4));
    CHECK(cpu.read_cstr(p + 20).value() == "abc");
    CHECK_EQ(cpu.read_bytes(p + 20, 4).value()[2], 'c');
    CHECK_ERROR(cpu.read_bytes(p + 20, 13), Status::OutOfBounds, "");
    CHECK_ERROR(cpu.read_bytes(p, 0xFFFFFFFFu), Status::OutOfBounds, "");
    CHECK_ERROR(cpu.read_cstr(0), Status::OutOfBounds, "");
    CHECK_OK(cpu.write_bytes(p + 28, "wxyz", 4));
    CHECK_ERROR(cpu.read_cstr(p + 28), Status::OutOfBounds, "does not end");
    cpu.data_mut(p, 4).value()[3] = 9;
    CHECK_EQ(cpu.data(p, 4).value()[3], 9);
    CHECK_ERROR(cpu.data_mut(p, 33), Status::OutOfBounds, "");
    {
        Pin pin = cpu.pin(p, 8, true).value();
        Blocking blocking = cpu.enter_blocking();
        pin.data()[3] = 10;
        CHECK_EQ(pin.size(), 8);
    }
    CHECK_EQ(cpu.call<int>("load_at", p + 3).value(), 10);
    CHECK_OK(cpu.free(p));
    CHECK_ERROR(cpu.realloc(p, 8), Status::OutOfBounds, "");
    CHECK(!cpu.free(p).ok());

    CHECK(cpu.read_string(cpu.call<Ptr>("make_text").value()).value() == "gr\xC3\xBC\xC3\x9F");
    CHECK(cpu.read_string(cpu.new_string("text").value()).value() == "text");
    CHECK_EQ(cpu.read_string(cpu.new_string("").value()).value().size(), 0);

    Ptr m = vm.map(mapped, 4, [](void* q, std::uint32_t n) { released += q == mapped && n == 4; }).value();
    CHECK_EQ(cpu.call<int>("load_at", m + 2).value(), 3);
    CHECK_OK(cpu.free(m));
    CHECK_EQ(released, 1);
}

static void modules()
{
    Vm vm = Vm::create().value();
    CHECK_ERROR(vm.load("SEVM", 4), Status::InvalidBinary, "");
    CHECK_ERROR(vm.load(std::vector<std::uint8_t>()), Status::InvalidBinary, "");
    CHECK_ERROR(vm.load_file("does-not-exist"), Status::InvalidArgument, "does-not-exist");
    vm.register_native("host", "clock", clock_function).value();
    CHECK_ERROR(vm.load_file(guest_path), Status::UnresolvedSymbol, "helper");
    vm.set_module_resolver([](const std::string&) -> std::optional<std::vector<std::uint8_t>> {
        throw std::runtime_error("no disk");
    });
    CHECK_ERROR(vm.load_file(guest_path), Status::UnresolvedSymbol, "no disk");
    vm.set_module_resolver([](const std::string&) { return Vm::read_file(helper_path); });
    Module m = vm.load_file(guest_path).value();
    CHECK(m.name() == "guest");
    CHECK_EQ(m.entry_point().value(), vm.find("add").value());

    // The same file with a signature: the flag follows the texts of the header.
    std::vector<std::uint8_t> bytes = Vm::read_file(helper_path).value();
    std::size_t flag = 8;
    for (int i = 0; i < 5; i++)
        flag += 4u + bytes[flag];
    bytes[flag] = 1;
    for (char b : {'\3', '\0', '\0', '\0', 's', 'i', 'g'})
        bytes.push_back(static_cast<std::uint8_t>(b));
    Vm other = Vm::create().value();
    CHECK_ERROR(other.load(bytes), Status::InvalidSignature, "");
    std::size_t covered = 0;
    bool accept = false;
    other.set_signature_verifier([&](const std::uint8_t*, std::size_t n, const std::uint8_t* s, std::size_t k) {
        covered = n;
        return accept && k == 3 && s[0] == 's';
    });
    CHECK_ERROR(other.load(bytes), Status::InvalidSignature, "");
    CHECK_EQ(covered, bytes.size() - 7);
    accept = true;
    Result<Module> loaded = other.load(bytes);
    CHECK_OK(loaded);
    CHECK_ERROR(loaded->entry_point(), Status::UnresolvedSymbol, "helper");
}

static void lifetimes()
{
    std::optional<Cpu> cpu;
    std::optional<Module> module;
    {
        Vm vm = new_vm();
        Vm moved = std::move(vm);
        cpu = moved.cpu().value();
        module = moved.load_file(module_path).value();
        Cpu second = moved.cpu(1024).value();
        second = std::move(*cpu);
        cpu = std::move(second);
    }
    CHECK_EQ(cpu->call<std::int64_t>("call_syscall", 1, std::uint8_t{1}).value(), 101); /* the VM still exists */
    cpu.reset();
    CHECK(module->name() == "other");
}

static void stack_size()
{
    Config config;
    config.stack_size = 4096;
    Vm vm = new_vm(config);
    const Ptr stack = SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0);
    CHECK(new_vm().cpu().value().size(stack) == 65536);
    CHECK(vm.cpu().value().size(stack) == 4096);
    CHECK(vm.cpu(100).value().size(stack) == 100);
}

#ifdef SEVM_NO_GC
static void no_garbage_collector()
{
    Vm vm = new_vm({});
    Cpu cpu = vm.cpu().value();
    CHECK_ERROR(vm.enable_gc(), Status::InvalidArgument, "without the garbage collector");
    CHECK_EQ(cpu.call<int>("has_gc").value(), 0);
    CHECK(!cpu.alloc_object(1, 8).ok());
    CHECK(!cpu.collect().ok() && !cpu.reset_gc_stack().ok() && !vm.new_handle(1).ok() && !cpu.new_handle(1).ok());
}
#else
static void garbage_collector()
{
    Vm vm = new_vm({});
    Cpu cpu = vm.cpu().value();
    CHECK_EQ(cpu.call<int>("has_gc").value(), 0);
    CHECK_OK(vm.enable_gc());
    CHECK_EQ(cpu.call<int>("has_gc").value(), 1);
    CHECK_OK(cpu.reset_gc_stack());
    const Ptr object = cpu.call<Ptr>("new_object").value();
    const std::uint32_t first = vm.new_handle(object).value();
    const std::uint32_t handle = cpu.new_handle(object).value();
    CHECK(first != handle);
    CHECK_OK(vm.free_handle(first));
    CHECK(vm.handle_target(handle) == object);
    CHECK_OK(cpu.collect());
    CHECK(vm.gc_objects() == 1 && vm.gc_bytes() == 16 && vm.gc_collections() >= 1);
    CHECK_OK(vm.free_handle(handle));
    CHECK(!vm.free_handle(handle).ok() && vm.handle_target(handle) == 0);
    CHECK_OK(cpu.collect());
    CHECK(vm.gc_objects() == 0 && cpu.size(object) == 0);

    const Ptr layout = cpu.alloc(16).value(); /* no references */
    const Ptr mine = cpu.alloc_object(layout, 24).value();
    CHECK(vm.gc_objects() == 1 && cpu.size(mine) == 24);
    CHECK_OK(cpu.collect());
    CHECK(cpu.size(mine) == 0);
    CHECK_ERROR(cpu.alloc_object(0, 8), Status::Trap, "invalid layout");

    CHECK_OK(vm.configure_gc(SEVM_GC_MINIMUM, 1));
    CHECK_ERROR(vm.configure_gc(99, 1), Status::InvalidArgument, "no such option");
    const std::uint32_t kept = vm.new_handle(cpu.alloc_object(layout, 24).value()).value();
    for (int i = 0; i < 20; i++)
        CHECK_OK(cpu.alloc_object(layout, 24));
    CHECK_OK(vm.configure_gc(SEVM_GC_MINIMUM, 100000));
    CHECK_OK(cpu.collect());
    CHECK(!cpu.step_gc(10).value()); /* not worth it yet */
    const std::uint64_t collections = vm.gc_collections();
    for (int i = 0; i < 1000; i++)
        CHECK_OK(cpu.alloc_object(layout, 24));
    CHECK(cpu.step_gc(10).value() && vm.gc_collections() == collections + 1);
    while (cpu.step_gc(std::chrono::microseconds(20)).value())
        ;
    CHECK(vm.gc_collections() == collections + 1 && vm.gc_objects() == 1);
    CHECK_OK(vm.free_handle(kept));
}

static void garbage_collector_with_threads()
{
    Config config;
    config.threads = true;
    Vm vm = new_vm(config);
    CHECK_OK(vm.enable_gc());
    std::vector<std::thread> all;
    std::atomic<int> wrong{0};
    for (int t = 0; t < 4; t++)
        all.emplace_back([&vm, &wrong] {
            Cpu cpu = vm.cpu().value();
            wrong += cpu.call<std::int64_t>("churn", std::int64_t{1000}).value_or(-1) != 0;
        });
    for (std::thread& t : all)
        t.join();
    CHECK_EQ(wrong.load(), 0);
}
#endif

static void memory_limit()
{
    Config config;
    config.memory_limit = 10000;
    Vm vm = new_vm(config);
    Cpu cpu = vm.cpu().value();
    CHECK(cpu.alloc(8000).ok());
    CHECK(!cpu.alloc(8000).ok());
}

static void threads()
{
    Config config;
    config.threads = true;
    Vm vm = new_vm(config);
    std::atomic<int> count{0};
    CHECK_OK(vm.set_syscall(0x100, 1, [&count](std::int32_t a, std::int32_t) { count++; return a; }));
    std::vector<std::thread> all;
    std::atomic<int> wrong{0};
    for (int t = 0; t < 4; t++)
        all.emplace_back([&vm, &wrong, t] {
            Cpu cpu = vm.cpu().value();
            for (int i = 0; i < 500; i++) {
                Ptr p = cpu.alloc(8).value();
                wrong += cpu.call<int>("call_syscall", t * i, 0).value() != t * i;
                wrong += !cpu.free(p).ok();
            }
        });
    for (std::thread& t : all)
        t.join();
    CHECK_EQ(wrong.load(), 0);
    CHECK_EQ(count.load(), 2000);

    std::thread stopper([&vm] {
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
        vm.request_stop(3);
    });
    Cpu cpu = vm.cpu().value();
    Result<void> r = cpu.call("forever");
    stopper.join();
    CHECK_OK(r);
    CHECK_EQ(cpu.exit_code(), 3);
}

#ifndef SEVM_NO_SCHEDULER
/* Two threads of the guest on this thread. */
static void emulated_threads()
{
    Vm vm = new_vm();
    std::vector<int> order;
    CHECK_OK(vm.enable_emulated_threads());
    CHECK_OK(vm.set_syscall(0x100, 3, [&order](CpuView cpu, std::int64_t n) -> Result<std::int64_t> {
        CHECK((SEVM_GetThreadId(cpu.handle()) > 0) == (n < 3)); /* those of the host have asked for no number */
        order.push_back(static_cast<int>(n));
        if (n == 7)
            throw std::runtime_error("seven");
        return n * 10;
    }));
    Cpu cpu = vm.cpu().value();
    Result<std::int64_t> r = cpu.call<std::int64_t>("two_threads");
    CHECK_OK(r);
    CHECK_EQ(*r, 30);
    CHECK((order == std::vector<int>{1, 2, 1, 2, 1, 2}));

    /* The loop of the host: two calls at the same time. */
    Cpu second = vm.cpu().value();
    Ptr f = vm.find("thread").value();
    cpu.set_reg(0, std::int64_t{3});
    second.set_reg(0, std::int64_t{4});
    CHECK_OK(cpu.begin(f));
    CHECK_OK(second.begin(f));
    order.clear();
    Result<Status> s = vm.run_threads(1);
    CHECK_OK(s);
    CHECK(*s == Status::Ok);
    s = vm.run_threads();
    CHECK_OK(s);
    CHECK(*s == Status::Halted);
    CHECK((order == std::vector<int>{3, 4, 3, 4, 3, 4}));
    CHECK_EQ(second.reg<std::int64_t>(0), 40);

    cpu.set_reg(0, std::int64_t{7});
    CHECK_OK(cpu.begin(f));
    CHECK_ERROR(vm.run_threads(), Status::Trap, "seven");
}
#endif

int main(int argc, char** argv)
{
    if (argc != 4)
        return 2;
    guest_path = argv[1];
    helper_path = argv[2];
    module_path = argv[3];
    RUN(calls);
    RUN(host_functions);
    RUN(errors);
    RUN(guest_exceptions);
    RUN(nested);
    RUN(coroutines);
    RUN(memory);
    RUN(modules);
    RUN(lifetimes);
    RUN(stack_size);
#ifdef SEVM_NO_GC
    RUN(no_garbage_collector);
#else
    RUN(garbage_collector);
    RUN(garbage_collector_with_threads);
#endif
    RUN(memory_limit);
    RUN(threads);
#ifndef SEVM_NO_SCHEDULER
    RUN(emulated_threads);
#endif
    return TEST_RESULT();
}
