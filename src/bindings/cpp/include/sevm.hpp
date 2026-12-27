/* SEVM - Simple Embeddable VM. C++17 wrapper around sevm.h. See docs/EMBEDDING.md.
 *
 * Functions that can fail return Result<T>, like std::expected. Host functions are
 * lambdas or other callables. An exception that leaves one becomes a trap. */
#ifndef SEVM_HPP
#define SEVM_HPP

#include "sevm.h"

#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <functional>
#include <map>
#include <memory>
#include <condition_variable>
#include <mutex>
#include <new>
#include <optional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <thread>
#include <tuple>
#include <type_traits>
#include <utility>
#include <variant>
#include <vector>

#if defined(__cpp_exceptions) || defined(__EXCEPTIONS) || defined(_CPPUNWIND)
#  define SEVM_HPP_EXCEPTIONS 1
#  define SEVM_HPP_TRY try
#  define SEVM_HPP_CATCH(code) catch (const std::exception& e) { const char* what = e.what(); code } \
                               catch (...) { const char* what = "unknown exception"; code }
#else
#  define SEVM_HPP_EXCEPTIONS 0
#  define SEVM_HPP_TRY
#  define SEVM_HPP_CATCH(code)
#endif

namespace sevm {

/* A pointer of the guest: slot and offset. */
using Ptr = std::uint64_t;

enum class Status : std::int32_t {
    Ok = SEVM_OK,
    Halted = SEVM_HALTED,
    InvalidBinary = SEVM_ERR_INVALID_BINARY,
    InvalidSignature = SEVM_ERR_INVALID_SIGNATURE,
    UnresolvedSymbol = SEVM_ERR_UNRESOLVED_SYMBOL,
    OutOfBounds = SEVM_ERR_OUT_OF_BOUNDS,
    ReadonlyWrite = SEVM_ERR_READONLY_WRITE,
    Trap = SEVM_ERR_TRAP,
    Yielded = SEVM_YIELDED,
    OutOfMemory = SEVM_ERR_OUT_OF_MEMORY,
    InvalidArgument = SEVM_ERR_INVALID_ARGUMENT
};

/* ---- Errors ------------------------------------------------------------ */

struct Error {
    Status status = Status::Trap;
    std::string message;
    /* Only for an error that a host function returns. If this is set, the guest gets an exception with this
     * type name and the message, and can catch it. The status is not used then. */
    std::string throws{};
};

/* Thrown only by Result::value(). */
class Exception : public std::runtime_error {
public:
    explicit Exception(const Error& e) : std::runtime_error(e.message), status_(e.status) {}
    Status status() const noexcept { return status_; }
private:
    Status status_;
};

namespace detail {
[[noreturn]] inline void fail(const Error& e)
{
#if SEVM_HPP_EXCEPTIONS
    throw Exception(e);
#else
    std::fprintf(stderr, "sevm: %s\n", e.message.c_str());
    std::abort();
#endif
}
} // namespace detail

/* A value or an error. value() throws Exception (or aborts without exceptions). */
template <class T>
class [[nodiscard]] Result {
public:
    using value_type = T;
    Result(T value) : content_(std::in_place_index<0>, std::move(value)) {}
    Result(Error error) : content_(std::in_place_index<1>, std::move(error)) {}

    bool ok() const noexcept { return content_.index() == 0; }
    explicit operator bool() const noexcept { return ok(); }
    T& value() & { check(); return *std::get_if<0>(&content_); }
    const T& value() const& { check(); return *std::get_if<0>(&content_); }
    T&& value() && { check(); return std::move(*std::get_if<0>(&content_)); }
    T value_or(T other) const& { return ok() ? *std::get_if<0>(&content_) : std::move(other); }
    T& operator*() & { return value(); }
    const T& operator*() const& { return value(); }
    T&& operator*() && { return std::move(*this).value(); }
    T* operator->() { return &value(); }
    const T* operator->() const { return &value(); }
    /* Only if !ok(). */
    const Error& error() const { return *std::get_if<1>(&content_); }

private:
    void check() const
    {
        if (!ok())
            detail::fail(error());
    }
    std::variant<T, Error> content_;
};

template <>
class [[nodiscard]] Result<void> {
public:
    using value_type = void;
    Result() = default;
    Result(Error error) : error_(std::move(error)) {}
    bool ok() const noexcept { return !error_; }
    explicit operator bool() const noexcept { return ok(); }
    void value() const
    {
        if (error_)
            detail::fail(*error_);
    }
    const Error& error() const { return *error_; }

private:
    std::optional<Error> error_;
};

/* ---- Registers --------------------------------------------------------- */

namespace detail {
template <class T, class = void>
struct RawType {
    static_assert(std::is_arithmetic_v<T>, "registers hold integers, floating-point numbers, enums and sevm::Ptr");
    using type = T;
};
template <class T>
struct RawType<T, std::enable_if_t<std::is_enum_v<T>>> : RawType<std::underlying_type_t<T>> {};
template <class T>
struct RawType<T, std::enable_if_t<std::is_integral_v<T>>> {
    using type = std::conditional_t<std::is_signed_v<T> && !std::is_same_v<T, bool>,
        std::conditional_t<sizeof(T) == 1, std::int8_t, std::conditional_t<sizeof(T) == 2, std::int16_t,
            std::conditional_t<sizeof(T) == 4, std::int32_t, std::int64_t>>>,
        std::conditional_t<sizeof(T) == 1, std::uint8_t, std::conditional_t<sizeof(T) == 2, std::uint16_t,
            std::conditional_t<sizeof(T) == 4, std::uint32_t, std::uint64_t>>>>;
};
template <class T>
using Raw = typename RawType<T>::type; /* one of the ten types of the C API */

template <class T>
std::uint64_t to_register(T value)
{
    auto raw = static_cast<Raw<T>>(value);
    if constexpr (std::is_same_v<Raw<T>, float>) {
        std::uint32_t bits;
        std::memcpy(&bits, &raw, 4);
        return bits;
    } else if constexpr (std::is_same_v<Raw<T>, double>) {
        std::uint64_t bits;
        std::memcpy(&bits, &raw, 8);
        return bits;
    } else {
        static_assert(std::is_integral_v<Raw<T>>, "long double does not fit into a register");
        return static_cast<std::uint64_t>(static_cast<std::int64_t>(raw));
    }
}

template <class T>
T from_register(std::uint64_t bits)
{
    if constexpr (std::is_same_v<Raw<T>, float>) {
        auto low = static_cast<std::uint32_t>(bits);
        float f;
        std::memcpy(&f, &low, 4);
        return static_cast<T>(f);
    } else if constexpr (std::is_same_v<Raw<T>, double>) {
        double d;
        std::memcpy(&d, &bits, 8);
        return static_cast<T>(d);
    } else
        return static_cast<T>(static_cast<Raw<T>>(bits));
}

#define SEVM_HPP_TYPED(name, type) \
    inline type get_memory(SEVMCpu* c, Ptr p, type) { return SEVM_GetMemValue_##name(c, p); } \
    inline SEVM_Status set_memory(SEVMCpu* c, Ptr p, type v) { return SEVM_SetMemValue_##name(c, p, v); }
SEVM_HPP_TYPED(int8, std::int8_t)
SEVM_HPP_TYPED(int16, std::int16_t)
SEVM_HPP_TYPED(int32, std::int32_t)
SEVM_HPP_TYPED(int64, std::int64_t)
SEVM_HPP_TYPED(uint8, std::uint8_t)
SEVM_HPP_TYPED(uint16, std::uint16_t)
SEVM_HPP_TYPED(uint32, std::uint32_t)
SEVM_HPP_TYPED(uint64, std::uint64_t)
SEVM_HPP_TYPED(float, float)
SEVM_HPP_TYPED(double, double)
#undef SEVM_HPP_TYPED
} // namespace detail

/* ---- CPUs -------------------------------------------------------------- */

/* Guest memory that stays where it is until this object goes. */
class Pin {
public:
    Pin(SEVMCpu* cpu, SEVMPin* pin, void* data, std::uint32_t size) : cpu_(cpu), pin_(pin), data_(data), size_(size) {}
    Pin(Pin&& o) noexcept : cpu_(o.cpu_), pin_(std::exchange(o.pin_, nullptr)), data_(o.data_), size_(o.size_) {}
    Pin& operator=(Pin&&) = delete;
    ~Pin()
    {
        if (pin_)
            SEVM_UnpinMem(cpu_, pin_);
    }
    /* Write only if it was pinned as writable. */
    std::uint8_t* data() const noexcept { return static_cast<std::uint8_t*>(data_); }
    std::uint32_t size() const noexcept { return size_; }

private:
    SEVMCpu* cpu_;
    SEVMPin* pin_;
    void* data_;
    std::uint32_t size_;
};

/* While this object lives, the CPU must not touch guest memory except pinned blocks. */
class [[nodiscard]] Blocking {
public:
    explicit Blocking(SEVMCpu* cpu) : cpu_(cpu) { SEVM_EnterBlocking(cpu_); }
    Blocking(const Blocking&) = delete;
    Blocking& operator=(const Blocking&) = delete;
    ~Blocking() { SEVM_ExitBlocking(cpu_); }

private:
    SEVMCpu* cpu_;
};

/* Access to a CPU that somebody else owns, such as the one that calls a host function. */
class CpuView {
public:
    explicit CpuView(SEVMCpu* cpu) noexcept : cpu_(cpu) {}
    SEVMCpu* handle() const noexcept { return cpu_; }
    std::string last_error() const { return SEVM_GetLastErrorCPU(cpu_); }
    /* The exception that ended the last call because nothing caught it. Without one, the type is empty. */
    std::string uncaught_type() const { return text_or_empty(SEVM_GetUncaughtType(cpu_)); }
    std::string uncaught_message() const { return text_or_empty(SEVM_GetUncaughtMessage(cpu_)); }

    /* ---- Registers of the current frame ---- */

    template <class T>
    T reg(std::uint8_t id) const { return detail::from_register<T>(SEVM_GetRegValue_uint64(cpu_, id)); }
    template <class T>
    void set_reg(std::uint8_t id, T value) const { SEVM_SetRegValue_uint64(cpu_, id, detail::to_register(value)); }

    /* ---- Guest memory ---- */

    Result<Ptr> alloc(std::uint32_t size) const
    {
        Ptr p = SEVM_AllocMem(cpu_, size);
        return p ? Result<Ptr>(p) : Result<Ptr>(Error{Status::OutOfMemory, "out of memory"});
    }
    Result<Ptr> realloc(Ptr ptr, std::uint32_t size) const
    {
        Ptr p = SEVM_ReAllocMem(cpu_, ptr, size);
        if (p)
            return p;
        return error(this->size(ptr) ? SEVM_ERR_OUT_OF_MEMORY : SEVM_ERR_OUT_OF_BOUNDS);
    }
    Result<void> free(Ptr ptr) const { return check(SEVM_FreeMem(cpu_, ptr)); }
    /* A zeroed object of the garbage collector. This may collect first, so references that only the host
     * holds need a handle before. The layout tells where the references are, see GarbageCollector.md. */
    Result<Ptr> alloc_object(Ptr layout, std::uint32_t size) const
    {
        Ptr p = 0;
        const SEVM_Status s = SEVM_AllocGCObject(cpu_, layout, size, &p);
        if (s == SEVM_ERR_OUT_OF_MEMORY)
            return Error{Status::OutOfMemory, "out of memory"};
        return s == SEVM_OK ? Result<Ptr>(p) : Result<Ptr>(error(s));
    }
    /* Keeps an object of the collector alive for the host, until Vm::free_handle. Without memory for the handle,
     * this collects and tries again; the object needs no other handle for that. */
    Result<std::uint32_t> new_handle(Ptr object) const
    {
        std::uint32_t handle = 0;
        const SEVM_Status s = SEVM_AllocGCHandle(cpu_, object, &handle);
        if (s == SEVM_ERR_OUT_OF_MEMORY)
            return Error{Status::OutOfMemory, "out of memory"};
        return s == SEVM_OK ? Result<std::uint32_t>(handle) : Result<std::uint32_t>(error(s));
    }
    /* Releases the objects of the garbage collector that nothing refers to. */
    Result<void> collect() const { return check(SEVM_CollectGarbage(cpu_)); }
    /* Does a part of a collection, and begins one if the heap has grown half of the way to the next. A unit
     * of work is 10 to 100 ns. False if there is nothing more to do now. */
    Result<bool> step_gc(std::uint64_t work) const
    {
        std::int32_t active = 0;
        const SEVM_Status s = SEVM_StepGC(cpu_, work, &active);
        return s == SEVM_OK ? Result<bool>(active != 0) : Result<bool>(error(s));
    }
    /* The same for about this time. The first step also looks at the stacks and static data, all at once. */
    Result<bool> step_gc(std::chrono::nanoseconds time) const
    {
        const auto end = std::chrono::steady_clock::now() + time;
        Result<bool> r = false;
        do
            r = step_gc(std::uint64_t{1000});
        while (r.ok() && *r && std::chrono::steady_clock::now() < end);
        return r;
    }
    /* For a CPU that is used again after an error: drops what the functions that did not return refer to. */
    Result<void> reset_gc_stack() const { return check(SEVM_ResetGCStack(cpu_)); }
    /* Size of the whole block, 0 if there is none. */
    std::uint32_t size(Ptr ptr) const noexcept { return SEVM_GetMemSize(cpu_, ptr); }

    template <class T>
    Result<T> read(Ptr ptr) const
    {
        std::uint8_t probe[sizeof(T)];
        SEVM_Status s = SEVM_GetMemValuePtrWrite(cpu_, ptr, sizeof(T), probe);
        if (s != SEVM_OK)
            return error(s);
        return static_cast<T>(detail::get_memory(cpu_, ptr, detail::Raw<T>{}));
    }
    template <class T>
    Result<void> write(Ptr ptr, T value) const
    {
        return check(detail::set_memory(cpu_, ptr, static_cast<detail::Raw<T>>(value)));
    }
    Result<std::vector<std::uint8_t>> read_bytes(Ptr ptr, std::uint32_t length) const
    {
        /* Checked first, so that a wrong length allocates nothing. */
        Result<const std::uint8_t*> from = data(ptr, length);
        if (!from)
            return from.error();
        return std::vector<std::uint8_t>(*from, *from + length);
    }
    Result<void> write_bytes(Ptr ptr, const void* bytes, std::uint32_t length) const
    {
        return check(SEVM_WriteMemValuePtr(cpu_, ptr, bytes, length));
    }
    Result<std::string> read_text(Ptr ptr, std::uint32_t length) const
    {
        Result<const std::uint8_t*> from = data(ptr, length);
        if (!from)
            return from.error();
        return std::string(reinterpret_cast<const char*>(*from), length);
    }
    /* A text that ends with NUL. */
    Result<std::string> read_cstr(Ptr ptr) const
    {
        std::uint32_t offset = SEVM_PTR_OFFSET(ptr), size = this->size(ptr);
        std::uint32_t rest = offset < size ? size - offset : 0;
        Result<const std::uint8_t*> from = data(ptr, rest ? rest : 1);
        if (!from)
            return from.error();
        const void* end = std::memchr(*from, 0, rest);
        if (!end)
            return Error{Status::OutOfBounds, "the text does not end"};
        return std::string(reinterpret_cast<const char*>(*from), static_cast<const char*>(end));
    }
    /* A string of a C# module: length, then UTF-8 bytes. A null reference gives an error. */
    Result<std::string> read_string(Ptr ptr) const
    {
        Result<std::uint32_t> length = read<std::uint32_t>(ptr);
        if (!length)
            return length.error();
        return read_text(ptr + 4, *length);
    }
    Result<Ptr> new_string(std::string_view text) const
    {
        if (text.size() > 0x7FFFFFF0u)
            return Error{Status::InvalidArgument, "the text is too long"};
        auto length = static_cast<std::uint32_t>(text.size());
        Result<Ptr> p = alloc(length + 5); /* ends with NUL */
        if (!p)
            return p;
        Result<void> r = write(*p, length);
        if (r && length)
            r = write_bytes(*p + 4, text.data(), length);
        if (!r) {
            (void)free(*p);
            return r.error();
        }
        return p;
    }
    /* Raw pointers are valid until the next call of the guest, see sevm.h. */
    Result<const std::uint8_t*> data(Ptr ptr, std::uint32_t length) const
    {
        const void* p = SEVM_GetMemValuePtr(cpu_, ptr);
        std::uint32_t offset = SEVM_PTR_OFFSET(ptr), size = this->size(ptr);
        if (!p || offset > size || length > size - offset)
            return Error{Status::OutOfBounds, "read out of bounds"};
        return static_cast<const std::uint8_t*>(p);
    }
    Result<std::uint8_t*> data_mut(Ptr ptr, std::uint32_t length) const
    {
        void* p = SEVM_GetMemValuePtrMut(cpu_, ptr, length);
        if (!p)
            return error(SEVM_ERR_OUT_OF_BOUNDS);
        return static_cast<std::uint8_t*>(p);
    }
    Result<Pin> pin(Ptr ptr, std::uint32_t length, bool writable) const
    {
        void* host = nullptr;
        SEVMPin* pin = nullptr;
        SEVM_Status s = SEVM_PinMem(cpu_, ptr, length, writable, &host, &pin);
        if (s != SEVM_OK)
            return error(s);
        return Pin(cpu_, pin, host, length);
    }
    Blocking enter_blocking() const { return Blocking(cpu_); }

    /* ---- Calls ---- */

    /* Only from inside a host function: calls back into the guest. */
    template <class R = void, class... A>
    Result<R> call_nested(Ptr function, A... args) const
    {
        std::uint64_t registers[sizeof...(A) + 1] = {detail::to_register(args)...};
        Overflow overflow(*this);
        std::uint64_t result = 0;
        Result<std::uint8_t> count = overflow.place(registers, sizeof...(A));
        if (!count)
            return count.error();
        SEVM_Status s = SEVM_CallNested(cpu_, function, registers, *count, &result);
        if (s != SEVM_OK)
            return error(s);
        if constexpr (std::is_void_v<R>)
            return {};
        else
            return detail::from_register<R>(result);
    }
    std::string stack_trace() const
    {
        std::string text(SEVM_GetStackTrace(cpu_, nullptr, 0), '\0');
        SEVM_GetStackTrace(cpu_, text.data(), text.size() + 1);
        return text;
    }

protected:
    static std::string text_or_empty(const char* text) { return text ? text : ""; }

    /* With more than 16 arguments, r15 points to a block with those from the 16th on. */
    class Overflow {
    public:
        explicit Overflow(const CpuView& cpu) : cpu_(cpu) {}
        Overflow(const Overflow&) = delete;
        Overflow& operator=(const Overflow&) = delete;
        ~Overflow()
        {
            if (block_)
                SEVM_FreeMem(cpu_.cpu_, block_);
        }
        Result<std::uint8_t> place(std::uint64_t* registers, std::size_t count)
        {
            if (count <= 16)
                return static_cast<std::uint8_t>(count);
            Result<Ptr> block = cpu_.alloc(static_cast<std::uint32_t>((count - 15) * 8));
            if (!block)
                return block.error();
            block_ = *block;
            for (std::size_t i = 15; i < count; i++)
                SEVM_SetMemValue_uint64(cpu_.cpu_, block_ + (i - 15) * 8, registers[i]);
            registers[15] = block_;
            return std::uint8_t{16};
        }

    private:
        const CpuView& cpu_;
        Ptr block_ = 0;
    };

    Error error(SEVM_Status status) const
    {
        const char* message = SEVM_GetLastErrorCPU(cpu_);
        return Error{static_cast<Status>(status), *message ? message : SEVM_StatusName(status)};
    }
    Result<void> check(SEVM_Status status) const
    {
        return status == SEVM_OK ? Result<void>() : Result<void>(error(status));
    }

    SEVMCpu* cpu_;
};

namespace detail {
struct State;
}

/* A CPU of its own. It keeps the VM alive. Only one thread may use it at a time. */
class Cpu : public CpuView {
public:
    Cpu(std::shared_ptr<detail::State> vm, SEVMCpu* cpu) : CpuView(cpu), vm_(std::move(vm)) {}
    Cpu(Cpu&& o) noexcept : CpuView(std::exchange(o.cpu_, nullptr)), vm_(std::move(o.vm_)) {}
    Cpu& operator=(Cpu&& o) noexcept
    {
        std::swap(cpu_, o.cpu_);
        std::swap(vm_, o.vm_);
        return *this;
    }
    ~Cpu()
    {
        if (cpu_)
            SEVM_DestroyVM_CPU(cpu_);
    }

    /* Calls an exported function and waits for its end. The argument types must be
     * those of the function: pass a Ptr for a pointer and not an int. Not while a
     * coroutine of this CPU is suspended. */
    template <class R = void, class... A>
    Result<R> call(const char* function, A... args)
    {
        return run_call<R>([&] { return SEVM_Call(cpu_, function); }, args...);
    }
    template <class R = void, class... A>
    Result<R> call(Ptr function, A... args)
    {
        return run_call<R>([&] { return SEVM_CallPtr(cpu_, function); }, args...);
    }

    /* Like call(), but a host function can suspend it. Set arguments with set_reg().
     * Returns Yielded (continue with run()), or Ok at the end: see reg<T>(0). */
    Result<Status> call_coroutine(const char* function) { return progress(SEVM_CallCoroutine(cpu_, function)); }

    /* For running step by step. step() and run() return Ok if it can continue,
     * Halted at the end, or Yielded. */
    Result<void> begin(Ptr function) { return check(SEVM_BeginCall(cpu_, function)); }
    Result<Status> step() { return progress(SEVM_Step(cpu_)); }
    Result<Status> run(std::uint64_t max_instructions = 0) { return progress(SEVM_Run(cpu_, max_instructions)); }
    std::int64_t exit_code() const noexcept { return SEVM_GetExitCode(cpu_); }

private:
    template <class R, class F, class... A>
    Result<R> run_call(F function, A... args)
    {
        std::uint64_t registers[sizeof...(A) + 1] = {detail::to_register(args)...};
        Overflow overflow(*this);
        Result<std::uint8_t> count = overflow.place(registers, sizeof...(A));
        if (!count)
            return count.error();
        for (std::uint8_t i = 0; i < *count; i++)
            SEVM_SetRegValue_uint64(cpu_, i, registers[i]);
        SEVM_Status s = function();
        if (s != SEVM_OK)
            return error(s);
        if constexpr (std::is_void_v<R>)
            return {};
        else
            return reg<R>(0);
    }
    Result<Status> progress(SEVM_Status s) const
    {
        if (s == SEVM_OK || s == SEVM_HALTED || s == SEVM_YIELDED)
            return static_cast<Status>(s);
        return error(s);
    }

    std::shared_ptr<detail::State> vm_;
};

/* ---- Host functions ---------------------------------------------------- */

/* The call of a host function that takes its arguments by hand. */
class HostCall {
public:
    HostCall(SEVMCpu* cpu, std::uint16_t ns, std::uint16_t fn, const std::uint64_t* args, std::uint8_t count,
             std::uint64_t* ret) noexcept
        : cpu_(cpu), args_(args), ret_(ret), ns_(ns), fn_(fn), count_(count) {}
    CpuView cpu() const noexcept { return cpu_; }
    /* Both are 0 for native functions. */
    std::uint16_t namespace_id() const noexcept { return ns_; }
    std::uint16_t function_id() const noexcept { return fn_; }
    /* 16 if there are more; their number is not known then. */
    std::uint8_t count() const noexcept { return count_; }
    /* Argument i of `total`. */
    template <class T>
    Result<T> arg(std::size_t i, std::size_t total = 16) const
    {
        if (total > 16 && i >= 15 && count_ == 16) {
            Result<std::uint64_t> r = cpu_.read<std::uint64_t>(args_[15] + (i - 15) * 8);
            if (!r)
                return r.error();
            return detail::from_register<T>(*r);
        }
        if (i >= count_)
            return Error{Status::InvalidArgument, "argument " + std::to_string(i) + " is missing"};
        return detail::from_register<T>(args_[i]);
    }
    template <class T>
    void ret(T value) const { *ret_ = detail::to_register(value); }

private:
    CpuView cpu_;
    const std::uint64_t* args_;
    std::uint64_t* ret_;
    std::uint16_t ns_, fn_;
    std::uint8_t count_;
};

namespace detail {

/* ---- From a C++ result to that of a handler ---- */

inline SEVM_Status finish(const HostCall& c, const Error& e)
{
    if (!e.throws.empty())
        return SEVM_Throw(c.cpu().handle(), e.throws.c_str(), e.message.c_str());
    return SEVM_Trap(c.cpu().handle(), static_cast<SEVM_Status>(e.status), e.message.c_str());
}
inline SEVM_Status finish(const HostCall&, Status s) { return static_cast<SEVM_Status>(s); }
template <class T>
std::enable_if_t<std::is_arithmetic_v<T> || (std::is_enum_v<T> && !std::is_same_v<T, Status>), SEVM_Status> finish(const HostCall& c, T v)
{
    c.ret(v);
    return SEVM_OK;
}
template <class T>
SEVM_Status finish(const HostCall& c, const Result<T>& r)
{
    if (!r)
        return finish(c, r.error());
    if constexpr (std::is_void_v<T>)
        return SEVM_OK;
    else
        return finish(c, *r);
}

template <class F, class... A>
SEVM_Status finish_call(const HostCall& c, F& f, A&&... args)
{
    if constexpr (std::is_void_v<std::invoke_result_t<F&, A...>>) {
        std::invoke(f, std::forward<A>(args)...);
        return SEVM_OK;
    } else
        return finish(c, std::invoke(f, std::forward<A>(args)...));
}

/* ---- The parameters of a callable ---- */

template <class F, class = void>
struct Signature;
template <class R, class... A>
struct Signature<R (*)(A...)> { using Args = std::tuple<std::decay_t<A>...>; };
template <class R, class... A>
struct Signature<R (*)(A...) noexcept> { using Args = std::tuple<std::decay_t<A>...>; };
template <class C, class R, class... A>
struct Signature<R (C::*)(A...)> { using Args = std::tuple<std::decay_t<A>...>; };
template <class C, class R, class... A>
struct Signature<R (C::*)(A...) const> { using Args = std::tuple<std::decay_t<A>...>; };
template <class C, class R, class... A>
struct Signature<R (C::*)(A...) noexcept> { using Args = std::tuple<std::decay_t<A>...>; };
template <class C, class R, class... A>
struct Signature<R (C::*)(A...) const noexcept> { using Args = std::tuple<std::decay_t<A>...>; };
template <class F>
struct Signature<F, std::void_t<decltype(&F::operator())>> : Signature<decltype(&F::operator())> {};

template <class F, class Tuple, std::size_t... I>
SEVM_Status call_typed(const HostCall& c, F& f, Tuple*, std::index_sequence<I...>)
{
    constexpr std::size_t total = sizeof...(I);
    constexpr std::size_t direct = total < 16 ? total : 16;
    if (c.count() != direct)
        return finish(c, Error{Status::InvalidArgument,
            "expected " + std::to_string(direct) + " arguments, got " + std::to_string(c.count())});
    /* The view of the CPU is the first parameter, if the callable wants it. */
    constexpr std::size_t shift = std::tuple_size_v<Tuple> - total;
    std::tuple<Result<std::tuple_element_t<I + shift, Tuple>>...> args{
        c.template arg<std::tuple_element_t<I + shift, Tuple>>(I, total)...};
    const Error* error = nullptr;
    ((error = error || std::get<I>(args) ? error : &std::get<I>(args).error()), ...);
    if (error)
        return finish(c, *error);
    if constexpr (shift)
        return finish_call(c, f, c.cpu(), *std::get<I>(args)...);
    else
        return finish_call(c, f, *std::get<I>(args)...);
}

template <class Tuple>
constexpr bool starts_with_cpu()
{
    if constexpr (std::tuple_size_v<Tuple> == 0)
        return false;
    else
        return std::is_same_v<std::tuple_element_t<0, Tuple>, CpuView>;
}

template <class F>
SEVM_Status invoke(SEVMCpu* cpu, std::uint16_t ns, std::uint16_t fn, const std::uint64_t* args,
                   std::uint8_t count, std::uint64_t* ret, void* user) noexcept
{
    HostCall c(cpu, ns, fn, args, count, ret);
    F& f = *static_cast<F*>(user);
    SEVM_HPP_TRY
    {
        if constexpr (std::is_invocable_v<F&, const HostCall&>)
            return finish_call(c, f, static_cast<const HostCall&>(c));
        else {
            using Args = typename Signature<F>::Args;
            constexpr std::size_t values = std::tuple_size_v<Args> - (starts_with_cpu<Args>() ? 1 : 0);
            return call_typed(c, f, static_cast<Args*>(nullptr), std::make_index_sequence<values>());
        }
    }
    SEVM_HPP_CATCH(return SEVM_Trap(cpu, SEVM_ERR_TRAP, what);)
}

/* ---- Everything that must live as long as the VM ---- */

struct State {
    using Deleter = void (*)(void*);
    using Stored = std::unique_ptr<void, Deleter>;

    SEVM* vm = nullptr;
    std::map<std::pair<std::uint16_t, std::uint16_t>, Stored> syscalls;
    std::map<std::pair<std::string, std::string>, Stored> natives;
    std::function<std::optional<std::vector<std::uint8_t>>(const std::string&)> resolver;
    std::function<bool(const std::uint8_t*, std::size_t, const std::uint8_t*, std::size_t)> verifier;
    std::function<void(CpuView, const Error&)> panic;
    std::string callback_error; /* of an exception while loading a module */
    std::vector<std::shared_ptr<void>> kept; /* released after the VM */

    State() = default;
    State(const State&) = delete;
    State& operator=(const State&) = delete;
    ~State()
    {
        if (vm)
            SEVM_DestroyVM(vm);
    }

    template <class F>
    static Stored store(F&& f)
    {
        using Type = std::decay_t<F>;
        return Stored(new Type(std::forward<F>(f)), [](void* p) { delete static_cast<Type*>(p); });
    }
    Error error(SEVM_Status status) const
    {
        const char* message = SEVM_GetLastError(vm);
        return Error{static_cast<Status>(status), *message ? message : SEVM_StatusName(status)};
    }

    void note(const char* text) noexcept
    {
        SEVM_HPP_TRY { callback_error = text; }
        SEVM_HPP_CATCH((void)what;)
    }

    static SEVM_Status resolve(void* user, const char* name, const void** bytes, std::size_t* length,
                               SEVM_ReleaseModuleFunc* release) noexcept
    {
        SEVM_HPP_TRY
        {
            auto found = static_cast<State*>(user)->resolver(name);
            if (!found)
                return SEVM_ERR_UNRESOLVED_SYMBOL;
            void* copy = std::malloc(found->size() + 1);
            if (!copy)
                return SEVM_ERR_OUT_OF_MEMORY;
            if (!found->empty())
                std::memcpy(copy, found->data(), found->size());
            *bytes = copy;
            *length = found->size();
            *release = [](void*, const void* p, std::size_t) { std::free(const_cast<void*>(p)); };
            return SEVM_OK;
        }
        SEVM_HPP_CATCH(static_cast<State*>(user)->note(what); return SEVM_ERR_UNRESOLVED_SYMBOL;)
    }
    static std::int32_t verify(void* user, const void* data, std::size_t length, const void* signature,
                               std::size_t signature_length) noexcept
    {
        SEVM_HPP_TRY
        {
            return static_cast<State*>(user)->verifier(static_cast<const std::uint8_t*>(data), length,
                                                       static_cast<const std::uint8_t*>(signature), signature_length);
        }
        SEVM_HPP_CATCH(static_cast<State*>(user)->note(what); return 0;)
    }
    static void on_panic(SEVMCpu* cpu, SEVM_Status status, const char* message, void* user) noexcept
    {
        SEVM_HPP_TRY { static_cast<State*>(user)->panic(CpuView(cpu), Error{static_cast<Status>(status), message}); }
        SEVM_HPP_CATCH((void)what;)
    }
};
} // namespace detail

namespace detail {
struct Mutex {
    std::mutex mutex;
    std::condition_variable changed;
};
} // namespace detail

/* ---- The VM ------------------------------------------------------------ */

struct Config {
    std::uint32_t stack_size = 0;     /* 0: 65536 */
    std::uint32_t max_call_depth = 0; /* 0: 4096 */
    std::size_t memory_limit = 0;     /* bytes of guest memory, 0: unlimited */
    bool threads = false;             /* CPUs of this VM run on several threads */
    void* alloc_user = nullptr;       /* for the next two */
    void* (*alloc)(void* user, std::size_t size) = nullptr;
    void (*free)(void* user, void* ptr) = nullptr;
};

/* A loaded module. The VM owns it; this object keeps the VM alive. */
class Module {
public:
    Module(std::shared_ptr<detail::State> vm, SEVMModule* module) : vm_(std::move(vm)), module_(module) {}
    SEVMModule* handle() const noexcept { return module_; }
    std::string name() const { return SEVM_GetModuleName(module_); }
    Result<Ptr> entry_point() const
    {
        Ptr p = 0;
        SEVM_Status s = SEVM_GetEntryPoint(module_, &p);
        return s == SEVM_OK ? Result<Ptr>(p) : Result<Ptr>(Error{static_cast<Status>(s), name() + " has no entry point"});
    }

private:
    std::shared_ptr<detail::State> vm_;
    SEVMModule* module_;
};

/* The VM lives until this object and all its Cpu and Module objects are gone. */
class Vm {
public:
    static Result<Vm> create(const Config& config = {})
    {
        if (SEVM_GetAbiVersion() != SEVM_ABI_VERSION)
            return Error{Status::InvalidArgument, "the SEVM library has another ABI version"};
        SEVM_Config c{};
        c.struct_size = sizeof c;
        c.stack_size = config.stack_size;
        c.max_call_depth = config.max_call_depth;
        c.memory_limit = config.memory_limit;
        c.user = config.alloc_user;
        c.alloc = config.alloc;
        c.free = config.free;
        if (config.threads) {
            c.mutex_create = [](void*) -> void* { return new (std::nothrow) detail::Mutex; };
            c.mutex_destroy = [](void*, void* m) { delete static_cast<detail::Mutex*>(m); };
            c.mutex_lock = [](void*, void* m) { static_cast<detail::Mutex*>(m)->mutex.lock(); };
            c.mutex_unlock = [](void*, void* m) { static_cast<detail::Mutex*>(m)->mutex.unlock(); };
            c.mutex_wait = [](void*, void* m) {
                auto* self = static_cast<detail::Mutex*>(m);
                std::unique_lock<std::mutex> lock(self->mutex, std::adopt_lock);
                self->changed.wait(lock);
                lock.release(); /* stays locked */
            };
            c.mutex_wake = [](void*, void* m) { static_cast<detail::Mutex*>(m)->changed.notify_all(); };
        }
        auto state = std::make_shared<detail::State>();
        SEVM_Status s = SEVM_CreateVMEx(&c, &state->vm);
        if (s != SEVM_OK)
            return Error{static_cast<Status>(s), SEVM_StatusName(s)};
        return Vm(std::move(state));
    }

    SEVM* handle() const noexcept { return state_->vm; }
    std::string last_error() const { return SEVM_GetLastError(state_->vm); }
    /* Keeps something that host functions use until the VM is destroyed, and releases it then. */
    void keep(std::shared_ptr<void> object) { state_->kept.push_back(std::move(object)); }

    /* ---- Host functions. Set them before any CPU runs. ---- */

    /* `function` takes the arguments of the guest, after an optional CpuView, or only
     * a const HostCall&. It returns nothing, a number, Result<T>, Error, or a Status
     * such as Yielded. */
    template <class F>
    Result<void> set_syscall(std::uint16_t ns, std::uint16_t fn, F&& function)
    {
        auto stored = detail::State::store(std::forward<F>(function));
        SEVM_Status s = SEVM_SetSyscall(state_->vm, ns, fn, &detail::invoke<std::decay_t<F>>, stored.get());
        if (s != SEVM_OK)
            return state_->error(s);
        state_->syscalls.insert_or_assign({ns, fn}, std::move(stored));
        return {};
    }
    template <class F>
    Result<void> register_native(const std::string& library, const std::string& name, F&& function)
    {
        auto stored = detail::State::store(std::forward<F>(function));
        SEVM_Status s = SEVM_RegisterNative(state_->vm, library.c_str(), name.c_str(),
                                            &detail::invoke<std::decay_t<F>>, stored.get());
        if (s != SEVM_OK)
            return state_->error(s);
        state_->natives.insert_or_assign({library, name}, std::move(stored));
        return {};
    }

    /* ---- Modules ---- */

    /* Finds the modules that others import: the bytes, or nothing. */
    void set_module_resolver(std::function<std::optional<std::vector<std::uint8_t>>(const std::string& name)> resolver)
    {
        state_->resolver = std::move(resolver);
        SEVM_SetModuleResolverFunc(state_->vm, state_->resolver ? &detail::State::resolve : nullptr, state_.get());
    }
    /* Without a verifier, signed modules load only if `allow_unverified`. */
    void set_signature_verifier(std::function<bool(const std::uint8_t* data, std::size_t length,
                                                   const std::uint8_t* signature, std::size_t signature_length)> verifier,
                                bool allow_unverified = false)
    {
        state_->verifier = std::move(verifier);
        SEVM_SetSignatureVerifier(state_->vm, state_->verifier ? &detail::State::verify : nullptr, state_.get(), allow_unverified);
    }
    Result<Module> load(const void* bytes, std::size_t length)
    {
        SEVMModule* module = nullptr;
        state_->callback_error.clear();
        SEVM_Status s = SEVM_LoadModule(state_->vm, bytes, length, &module);
        if (s != SEVM_OK) {
            Error e = state_->error(s);
            if (!state_->callback_error.empty())
                e.message += ": " + state_->callback_error;
            return e;
        }
        return Module(state_, module);
    }
    Result<Module> load(const std::vector<std::uint8_t>& bytes)
    {
        static const std::uint8_t nothing = 0;
        return load(bytes.empty() ? &nothing : bytes.data(), bytes.size());
    }
    Result<Module> load_file(const std::string& path)
    {
        std::optional<std::vector<std::uint8_t>> bytes = read_file(path);
        if (!bytes)
            return Error{Status::InvalidArgument, "cannot read " + path};
        return load(*bytes);
    }
    /* An exported function or variable: "symbol" or "module!symbol". */
    Result<Ptr> find(const std::string& name) const
    {
        Ptr p = 0;
        SEVM_Status s = SEVM_FindSymbol(state_->vm, name.c_str(), &p);
        return s == SEVM_OK ? Result<Ptr>(p)
                            : Result<Ptr>(Error{static_cast<Status>(s), "'" + name + "' not found"});
    }

    /* ---- Running ---- */

    /* 0: the default stack size */
    Result<Cpu> cpu(std::uint32_t stack_size = 0)
    {
        SEVMCpu* cpu = nullptr;
        SEVM_Status s = stack_size ? SEVM_PrepareCallEx(state_->vm, stack_size, &cpu) : SEVM_PrepareCall(state_->vm, &cpu);
        if (s != SEVM_OK)
            return Error{static_cast<Status>(s), "out of memory for a CPU"};
        return Cpu(state_, cpu);
    }
    /* Gives guests the garbage collector inside the VM. Call it before any CPU runs. Fails if the
     * library was built without the collector. */
    Result<void> enable_gc()
    {
        SEVM_Status s = SEVM_EnableGC(state_->vm);
        if (s != SEVM_OK)
            return state_->error(s);
        return {};
    }
    /* SEVM_GC_WORK, SEVM_GC_MINIMUM and so on, see GarbageCollector.md. */
    Result<void> configure_gc(std::uint32_t option, std::uint64_t value)
    {
        if (SEVM_ConfigureGC(state_->vm, option, value) != SEVM_OK)
            return Error{Status::InvalidArgument, "the garbage collector has no such option"};
        return {};
    }
    /* Threads of the guest that take turns on the thread that calls the VM, which must be only one at a
     * time from then on. Call it before any CPU runs. Cpu::call also runs them until the function
     * returns. `slice`: instructions until the next one has its turn. 0: the defaults. */
    Result<void> enable_emulated_threads(std::uint32_t slice = 0, std::uint32_t max_threads = 0)
    {
        SEVM_ThreadConfig c{};
        c.struct_size = sizeof c;
        c.slice = slice;
        c.max_threads = max_threads;
        c.clock = [](void*) -> std::int64_t {
            return std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
        };
        c.sleep = [](void*, std::int64_t ns) { std::this_thread::sleep_for(std::chrono::nanoseconds(ns)); };
        SEVM_Status s = SEVM_EnableEmulatedThreads(state_->vm, &c);
        if (s != SEVM_OK)
            return state_->error(s);
        return {};
    }
    /* For hosts with a loop of their own: goes round all CPUs with an unfinished call, those of Cpu::begin
     * too. 0 rounds: until all are finished. Ok: can continue. Halted: nothing is left. Yielded: all wait. */
    Result<Status> run_threads(std::uint64_t rounds = 0)
    {
        SEVM_Status s = SEVM_RunThreads(state_->vm, rounds);
        if (s != SEVM_OK && s != SEVM_HALTED && s != SEVM_YIELDED)
            return state_->error(s);
        return static_cast<Status>(s);
    }
    /* A handle keeps an object of the collector alive for the host, until free_handle. At the memory limit,
     * CpuView::new_handle can still find room. */
    Result<std::uint32_t> new_handle(Ptr object)
    {
        std::uint32_t handle = SEVM_NewGCHandle(state_->vm, object);
        return handle ? Result<std::uint32_t>(handle) : Result<std::uint32_t>(Error{Status::OutOfMemory, "out of memory"});
    }
    /* The object, 0 if this is not a handle. */
    Ptr handle_target(std::uint32_t handle) const noexcept { return SEVM_GetGCHandle(state_->vm, handle); }
    Result<void> free_handle(std::uint32_t handle)
    {
        if (SEVM_FreeGCHandle(state_->vm, handle) != SEVM_OK)
            return Error{Status::InvalidArgument, "this is not a handle"};
        return {};
    }
    /* Bytes and number of the objects that are not released yet, and the collections so far. */
    std::uint64_t gc_bytes() const noexcept { return SEVM_GetGCInfo(state_->vm, SEVM_GC_INFO_BYTES); }
    std::uint64_t gc_objects() const noexcept { return SEVM_GetGCInfo(state_->vm, SEVM_GC_INFO_OBJECTS); }
    std::uint64_t gc_collections() const noexcept { return SEVM_GetGCInfo(state_->vm, SEVM_GC_INFO_COLLECTIONS); }
    /* Every CPU halts soon, with this exit code. Any thread may call this. */
    void request_stop(std::int64_t exit_code) { SEVM_RequestStop(state_->vm, exit_code); }
    /* Called at every trap, before the call returns its error. */
    void set_panic_handler(std::function<void(CpuView cpu, const Error& error)> handler)
    {
        state_->panic = std::move(handler);
        SEVM_SetPanicHandler(state_->vm, state_->panic ? &detail::State::on_panic : nullptr, state_.get());
    }
    /* Lets the guest use memory of the host. `release` runs when the guest frees it, or with the VM. */
    Result<Ptr> map(void* memory, std::uint32_t length, SEVM_FreeMemHandler release = nullptr)
    {
        std::uint32_t slot = SEVM_MemMap(state_->vm, memory, length, release);
        if (!slot)
            return Error{memory ? Status::OutOfMemory : Status::InvalidArgument, "cannot map the memory"};
        return SEVM_MAKE_PTR(slot, 0);
    }

    static std::optional<std::vector<std::uint8_t>> read_file(const std::string& path)
    {
        std::FILE* f = std::fopen(path.c_str(), "rb");
        if (!f)
            return std::nullopt;
        std::vector<std::uint8_t> bytes;
        std::uint8_t part[4096];
        for (std::size_t n; (n = std::fread(part, 1, sizeof part, f)) > 0;)
            bytes.insert(bytes.end(), part, part + n);
        bool ok = !std::ferror(f);
        std::fclose(f);
        return ok ? std::optional(std::move(bytes)) : std::nullopt;
    }

private:
    explicit Vm(std::shared_ptr<detail::State> state) : state_(std::move(state)) {}
    std::shared_ptr<detail::State> state_;
};

} // namespace sevm

#undef SEVM_HPP_TRY
#undef SEVM_HPP_CATCH
#endif /* SEVM_HPP */
