/* sevm_bcl.hpp. With arguments, it is a host that runs a program with files of its own. */
#include "sevm_bcl.hpp"
#include "sevm_test.h"

#include <fstream>
#include <iterator>
#include <stdexcept>

using namespace sevm;

namespace {

/* Stores every byte inverted in another file system, under names that start with "x-". */
class Inverted : public bcl::FileSystem {
public:
    explicit Inverted(std::shared_ptr<bcl::FileSystem> inner) : inner_(std::move(inner)) {}

    std::int64_t open(const std::string& path, std::uint32_t flags, std::uint32_t mode, std::unique_ptr<bcl::File>& out) override
    {
        if (path == "/throw")
            throw std::runtime_error("no such luck");
        if (path == "/memory")
            throw std::bad_alloc();
        if (path == "/odd")
            throw 5;
        if (path == "/nothing")
            return 0;
        std::unique_ptr<bcl::File> f;
        std::int64_t r = inner_->open(name(path), flags, mode, f);
        if (r >= 0)
            out = std::make_unique<Content>(std::move(f));
        return r;
    }
    std::int64_t stat(const std::string& path, bool follow, SEVMBcl_Stat& out) override { return inner_->stat(name(path), follow, out); }
    std::int64_t unlink(const std::string& path) override { return inner_->unlink(name(path)); }
    std::int64_t list(const std::string& path, std::vector<std::string>& names) override
    {
        std::int64_t r = inner_->list(path, names);
        for (std::string& n : names)
            n.erase(0, 2);
        return r;
    }
    std::int64_t readlink(const std::string&, std::string& target) override
    {
        target = "target";
        return 0;
    }

private:
    class Content : public bcl::File {
    public:
        explicit Content(std::unique_ptr<bcl::File> inner) : inner_(std::move(inner)) {}
        std::int64_t read(void* p, std::size_t n) override
        {
            std::int64_t r = inner_->read(p, n);
            for (std::int64_t i = 0; i < r; i++)
                static_cast<unsigned char*>(p)[i] ^= 0xFF;
            return r;
        }
        std::int64_t write(const void* p, std::size_t n) override
        {
            std::string turned(static_cast<const char*>(p), n);
            for (char& c : turned)
                c = static_cast<char>(~c);
            return inner_->write(turned.data(), n);
        }
        std::int64_t seek(std::int64_t offset, int whence) override { return inner_->seek(offset, whence); }
        std::int64_t close() override { return inner_->close(); }

    private:
        std::unique_ptr<bcl::File> inner_;
    };

    static std::string name(const std::string& path) { return path == "/" ? path : "/x-" + path.substr(1); }
    std::shared_ptr<bcl::FileSystem> inner_;
};

class Output : public bcl::File {
public:
    Output(std::string& text, int& closed) : text_(text), closed_(closed) {}
    ~Output() override { closed_++; }
    std::int64_t write(const void* p, std::size_t n) override
    {
        text_.append(static_cast<const char*>(p), n);
        return static_cast<std::int64_t>(n);
    }

private:
    std::string& text_;
    int& closed_;
};

std::string program;

void files()
{
    auto memory = bcl::memory().value();
    Inverted fs(memory);
    CHECK(fs.write_file("/a", "hello").ok());
    CHECK(fs.read_file("/a").value() == "hello");
    CHECK(memory->read_file("/x-a").value() == "\x97\x9A\x93\x93\x90");
    CHECK(fs.write_file("/b", "").ok());
    CHECK(fs.read_file("/b").value().empty());

    /* Through the table, as the library does it */
    const SEVMBcl_FileSystem* t = fs.table();
    void* dir = nullptr;
    char name[4] = { 0 };
    CHECK_EQ(t->opendir(t->user, "/", &dir), 0);
    CHECK_EQ(t->readdir(t->user, dir, name, 0), 1); /* too short, so it comes again */
    CHECK_EQ(t->readdir(t->user, dir, name, 1), 1);
    CHECK(name[0] == 'a' || name[0] == 'b');
    CHECK_EQ(t->readdir(t->user, dir, name, 4), 1);
    CHECK_EQ(t->readdir(t->user, dir, name, 4), 0);
    t->closedir(t->user, dir);
    CHECK_EQ(t->readlink(t->user, "/a", name, 4), 6);
    CHECK_EQ(t->mkdir(t->user, "/d", 0), -SEVMBCL_ENOSYS);

    /* Exceptions stay inside */
    SEVMBcl_File f{};
    CHECK_EQ(t->open(t->user, "/throw", 0, 0, &f), SEVMBCL_FATAL);
    CHECK(bcl::last_exception() == "no such luck");
    CHECK_EQ(t->open(t->user, "/odd", 0, 0, &f), SEVMBCL_FATAL);
    CHECK_EQ(t->open(t->user, "/memory", 0, 0, &f), -SEVMBCL_ENOMEM);
    CHECK_EQ(t->open(t->user, "/nothing", 0, 0, &f), SEVMBCL_FATAL);
    CHECK_EQ(t->open(t->user, "/none", 0, 0, &f), -SEVMBCL_ENOENT);
    CHECK(fs.read_file("/throw").error().message == "cannot read /throw: no such luck");
    CHECK(fs.read_file("/none").error().message == "cannot read /none: error 2");
    CHECK(!bcl::directory("does-not-exist").ok());

    /* The built-in ones through their classes */
    std::unique_ptr<bcl::File> file;
    SEVMBcl_Stat s{};
    std::vector<std::string> names;
    CHECK_EQ(memory->mkdir("/d", 0755), 0);
    CHECK_EQ(memory->rename("/x-b", "/d/a-name"), 0);
    CHECK_EQ(memory->list("/d", names), 0);
    CHECK(names == std::vector<std::string>{"a-name"});
    CHECK_EQ(memory->open("/d/a-name", SEVMBCL_RDWR, 0, file), 0);
    CHECK_EQ(file->write("12345", 5), 5);
    CHECK_EQ(file->truncate(2), 0);
    CHECK_EQ(file->sync(), 0);
    CHECK_EQ(file->stat(s), 0);
    CHECK_EQ(s.size, 2);
    CHECK_EQ(file->close(), 0);
    CHECK_EQ(memory->chmod("/d/a-name", 0400), 0);
    CHECK_EQ(memory->utimens("/d/a-name", 1, 2), 0);
    CHECK_EQ(memory->stat("/d/a-name", true, s), 0);
    CHECK_EQ(s.mtime_ns, 2);
    CHECK_EQ(memory->link("/a", "/b"), -SEVMBCL_ENOSYS);
    CHECK_EQ(memory->unlink("/d/a-name"), 0);
    CHECK_EQ(memory->rmdir("/d"), 0);
}

Result<int> run(Vm vm, bcl::Options options)
{
    auto attached = bcl::attach(vm, std::move(options));
    if (!attached)
        return attached.error();
    std::ifstream in(program, std::ios::binary);
    std::vector<std::uint8_t> bytes((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
    auto module = vm.load(bytes);
    if (!module)
        return module.error();
    Cpu cpu = vm.cpu().value();
    return cpu.call<int>(module->entry_point().value());
}

void programs()
{
    int closed = 0;
    std::string text;
    std::weak_ptr<bcl::FileSystem> left;
    {
        /* The program reads /test first. */
        bcl::Options o;
        auto fs = std::make_shared<Inverted>(bcl::memory().value());
        left = fs;
        CHECK(fs->write_file("/test", "content\n").ok());
        o.mounts = {{"/", fs}};
        o.args = {"a", "b"};
        o.out = std::make_unique<Output>(text, closed);
        fs.reset();
        auto r = run(Vm::create().value(), std::move(o)); /* mkdir fails, so the program ends */
        CHECK(!r.ok() && r.error().status == Status::Trap);
        CHECK(!r.ok() && r.error().message.find("Unhandled exception. System.IO.IOException: Error 38 with 'notes/deep'.") != std::string::npos);
        CHECK(text == "2 b\ncontent\n");
    }
    CHECK(left.expired()); /* the VM and its files are gone */
    CHECK_EQ(closed, 1);
    {
        class Throwing : public bcl::FileSystem {
            std::int64_t open(const std::string&, std::uint32_t, std::uint32_t, std::unique_ptr<bcl::File>&) override { throw std::runtime_error("bug"); }
        };
        bcl::Options o;
        o.mounts = {{"/", std::make_shared<Throwing>()}};
        o.args = {"a", "b"};
        auto r = run(Vm::create().value(), std::move(o));
        CHECK(!r.ok() && r.error().message.find("a file function of the host failed") != std::string::npos);
        CHECK(bcl::last_exception() == "bug");
    }
    for (int i = 0; i < 4; i++) {
        bcl::Options o;
        o.out = std::make_unique<Output>(text, closed);
        if (i == 0)
            o.mounts = {{"no-slash", bcl::memory().value()}};
        if (i == 1)
            o.mounts = {{"/", nullptr}};
        if (i == 2)
            o.directory = "/..";
        if (i == 3)
            o.env = {{"", "value"}};
        {
            Vm vm = Vm::create().value();
            CHECK(!bcl::attach(vm, std::move(o)).ok());
        }
        CHECK_EQ(closed, 2 + i);
    }
}

int host(int argc, char** argv)
{
    bcl::Options o;
    o.mounts = {{"/", bcl::directory(".").value()}, {"/tmp", bcl::memory().value()},
                {"/packed", std::make_shared<Inverted>(bcl::memory(1 << 20).value())}};
    o.args.assign(argv + 2, argv + argc);
    o.inherit_stdio = true;
    o.emulated_threads = o.args.back() == "emulated";
    o.net = o.args.front() == "network" || o.args.front() == "secure";
    Vm vm = Vm::create().value();
    (void)vm.enable_gc(); /* Programs that were translated without it do not use it, and the build can leave it out. */
    auto r = run(std::move(vm), std::move(o));
    if (!r)
        std::fprintf(stderr, "%s\n", r.error().message.c_str());
    return r.value_or(1);
}

} // namespace

int main(int argc, char** argv)
{
    program = argc > 1 ? argv[1] : "";
    if (argc > 2)
        return host(argc, argv);
    RUN(files);
    RUN(programs);
    return TEST_RESULT();
}
