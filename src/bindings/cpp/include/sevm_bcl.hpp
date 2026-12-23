/* SEVM.Bcl for C++17: files and other services for .NET programs in SEVM. See docs/Tools/BCL.md.
 *
 *     auto files = sevm::bcl::directory("/home/me/.app/vm/instance").value();
 *     sevm::bcl::Options options;
 *     options.mounts = {{"/", files}, {"/tmp", sevm::bcl::memory().value()}};
 *     sevm::bcl::attach(vm, options).value();
 *
 * Derive from FileSystem and File for files of your own. Their functions return a value >= 0, or
 * -SEVMBCL_ENOENT and so on. An exception that leaves one traps the guest; its text is in last_exception(). */
#ifndef SEVM_BCL_HPP
#define SEVM_BCL_HPP

#include "sevm.hpp"
#include "sevm_bcl.h"

#if SEVM_HPP_EXCEPTIONS
#  define SEVMBCL_HPP_TRY try
#  define SEVMBCL_HPP_CATCH(code) catch (const std::exception& e) { const char* what = e.what(); code } \
                                  catch (...) { const char* what = "unknown exception"; code }
#else
#  define SEVMBCL_HPP_TRY
#  define SEVMBCL_HPP_CATCH(code)
#endif

namespace sevm {
namespace bcl {

/* The text of the last exception that left a function of a file on this thread. */
inline std::string& last_exception()
{
    static thread_local std::string text;
    return text;
}

namespace detail {
inline std::int64_t fatal(const char* message) noexcept
{
    SEVMBCL_HPP_TRY { last_exception() = message; }
    SEVMBCL_HPP_CATCH((void)what;)
    return SEVMBCL_FATAL;
}
} // namespace detail

/* An open file. The destructor closes it; close() before that can report an error. */
class File {
public:
    File() = default;
    File(const File&) = delete;
    File& operator=(const File&) = delete;
    virtual ~File() = default;

    /* The number of bytes, 0 at the end. */
    virtual std::int64_t read(void* buffer, std::size_t length) { (void)buffer; (void)length; return -SEVMBCL_EBADF; }
    /* May write less. With SEVMBCL_APPEND, this has to write at the end. */
    virtual std::int64_t write(const void* bytes, std::size_t length) { (void)bytes; (void)length; return -SEVMBCL_EBADF; }
    /* The new position. */
    virtual std::int64_t seek(std::int64_t offset, int whence) { (void)offset; (void)whence; return -SEVMBCL_ESPIPE; }
    virtual std::int64_t truncate(std::int64_t length) { (void)length; return -SEVMBCL_EINVAL; }
    virtual std::int64_t sync() { return 0; }
    virtual std::int64_t stat(SEVMBcl_Stat& out) { (void)out; return -SEVMBCL_EOPNOTSUPP; }
    virtual bool is_terminal() { return false; }
    virtual std::int64_t close() { return 0; }
};

/* The paths are clean and absolute, see sevm_bcl.h. Several threads can call the functions at once if the VM has
 * several CPUs, or if several VMs use the object. */
class FileSystem {
public:
    FileSystem() : table_(make_table(this)) {}
    FileSystem(const FileSystem&) = delete;
    FileSystem& operator=(const FileSystem&) = delete;
    virtual ~FileSystem() = default;

    virtual std::int64_t open(const std::string& path, std::uint32_t flags, std::uint32_t mode, std::unique_ptr<File>& out) = 0;
    virtual std::int64_t stat(const std::string& path, bool follow, SEVMBcl_Stat& out)
    {
        (void)path; (void)follow; (void)out;
        return -SEVMBCL_ENOSYS;
    }
    /* Adds the names in a directory, without "." and "..". */
    virtual std::int64_t list(const std::string& path, std::vector<std::string>& names) { (void)path; (void)names; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t mkdir(const std::string& path, std::uint32_t mode) { (void)path; (void)mode; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t rmdir(const std::string& path) { (void)path; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t unlink(const std::string& path) { (void)path; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t rename(const std::string& from, const std::string& to) { (void)from; (void)to; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t link(const std::string& from, const std::string& to) { (void)from; (void)to; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t symlink(const std::string& target, const std::string& path) { (void)target; (void)path; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t readlink(const std::string& path, std::string& target) { (void)path; (void)target; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t chmod(const std::string& path, std::uint32_t mode) { (void)path; (void)mode; return -SEVMBCL_ENOSYS; }
    virtual std::int64_t utimens(const std::string& path, std::int64_t atime_ns, std::int64_t mtime_ns)
    {
        (void)path; (void)atime_ns; (void)mtime_ns;
        return -SEVMBCL_ENOSYS;
    }

    /* For the functions of sevm_bcl.h. Valid as long as this object. */
    virtual const SEVMBcl_FileSystem* table() const noexcept { return &table_; }

    /* Whole files, for the host. */
    Result<std::string> read_file(const std::string& path) const
    {
        void* bytes = nullptr;
        std::int64_t n = SEVMBcl_ReadFile(table(), path.c_str(), &bytes);
        if (n < 0)
            return error("cannot read " + path, n);
        std::string content(static_cast<const char*>(bytes), static_cast<std::size_t>(n));
        SEVMBcl_FreeBytes(bytes);
        return content;
    }
    Result<void> write_file(const std::string& path, std::string_view content) const
    {
        std::int64_t n = SEVMBcl_WriteFile(table(), path.c_str(), content.data(), content.size());
        return n < 0 ? Result<void>(error("cannot write " + path, n)) : Result<void>();
    }

    static Error error(const std::string& what, std::int64_t result)
    {
        return Error{result == -SEVMBCL_ENOMEM ? Status::OutOfMemory : Status::InvalidArgument,
                     result == SEVMBCL_FATAL ? what + ": " + last_exception() : what + ": error " + std::to_string(-result)};
    }

    static const SEVMBcl_FileOps& file_table() noexcept
    {
        static const SEVMBcl_FileOps ops = {
            sizeof(SEVMBcl_FileOps), 0,
            [](void* f, void* p, std::size_t n) { return guard([&] { return static_cast<File*>(f)->read(p, n); }); },
            [](void* f, const void* p, std::size_t n) { return guard([&] { return static_cast<File*>(f)->write(p, n); }); },
            [](void* f, std::int64_t offset, std::int32_t whence) { return guard([&] { return static_cast<File*>(f)->seek(offset, whence); }); },
            nullptr, nullptr, /* the library uses seek */
            [](void* f, std::int64_t length) { return guard([&] { return static_cast<File*>(f)->truncate(length); }); },
            [](void* f) { return guard([&] { return static_cast<File*>(f)->sync(); }); },
            [](void* f, SEVMBcl_Stat* out) { return guard([&] { return static_cast<File*>(f)->stat(*out); }); },
            [](void* f) { return guard([&] { return std::int64_t{static_cast<File*>(f)->is_terminal()}; }); },
            [](void* f) {
                std::unique_ptr<File> file(static_cast<File*>(f));
                return guard([&] { return file->close(); });
            }
        };
        return ops;
    }

private:
    struct Names {
        std::vector<std::string> names;
        std::size_t next = 0;
    };

    template <class F>
    static std::int64_t guard(F&& f) noexcept
    {
        SEVMBCL_HPP_TRY { return f(); }
#if SEVM_HPP_EXCEPTIONS
        catch (const std::bad_alloc&) { return -SEVMBCL_ENOMEM; }
#endif
        SEVMBCL_HPP_CATCH(return detail::fatal(what);)
    }
    static FileSystem& self(void* fs) noexcept { return *static_cast<FileSystem*>(fs); }
    static std::int64_t copy(const std::string& text, char* buffer, std::size_t capacity) noexcept
    {
        if (text.size() <= capacity && !text.empty())
            std::memcpy(buffer, text.data(), text.size());
        return static_cast<std::int64_t>(text.size());
    }

    static SEVMBcl_FileSystem make_table(FileSystem* fs) noexcept
    {
        SEVMBcl_FileSystem t{};
        t.struct_size = sizeof t;
        t.user = fs;
        t.open = [](void* s, const char* path, std::uint32_t flags, std::uint32_t mode, SEVMBcl_File* out) {
            return guard([&]() -> std::int64_t {
                std::unique_ptr<File> file;
                std::int64_t r = self(s).open(path, flags, mode, file);
                if (r < 0 || !file)
                    return r < 0 ? r : detail::fatal("open gave no file");
                out->ops = &file_table();
                out->data = file.release();
                return 0;
            });
        };
        t.stat = [](void* s, const char* path, std::int32_t follow, SEVMBcl_Stat* out) { return guard([&] { return self(s).stat(path, follow != 0, *out); }); };
        t.opendir = [](void* s, const char* path, void** out) {
            return guard([&] {
                auto names = std::make_unique<Names>();
                std::int64_t r = self(s).list(path, names->names);
                if (r >= 0)
                    *out = names.release();
                return r;
            });
        };
        t.readdir = [](void*, void* dir, char* name, std::size_t capacity) {
            auto* names = static_cast<Names*>(dir);
            if (names->next == names->names.size())
                return std::int64_t{0};
            std::int64_t n = copy(names->names[names->next], name, capacity);
            names->next += static_cast<std::size_t>(n) <= capacity;
            return n;
        };
        t.closedir = [](void*, void* dir) { delete static_cast<Names*>(dir); };
        t.mkdir = [](void* s, const char* path, std::uint32_t mode) { return guard([&] { return self(s).mkdir(path, mode); }); };
        t.rmdir = [](void* s, const char* path) { return guard([&] { return self(s).rmdir(path); }); };
        t.unlink = [](void* s, const char* path) { return guard([&] { return self(s).unlink(path); }); };
        t.rename = [](void* s, const char* from, const char* to) { return guard([&] { return self(s).rename(from, to); }); };
        t.link = [](void* s, const char* from, const char* to) { return guard([&] { return self(s).link(from, to); }); };
        t.symlink = [](void* s, const char* target, const char* path) { return guard([&] { return self(s).symlink(target, path); }); };
        t.readlink = [](void* s, const char* path, char* buffer, std::size_t capacity) {
            return guard([&] {
                std::string target;
                std::int64_t r = self(s).readlink(path, target);
                return r < 0 ? r : copy(target, buffer, capacity);
            });
        };
        t.chmod = [](void* s, const char* path, std::uint32_t mode) { return guard([&] { return self(s).chmod(path, mode); }); };
        t.utimens = [](void* s, const char* path, std::int64_t a, std::int64_t m) { return guard([&] { return self(s).utimens(path, a, m); }); };
        return t;
    }

    SEVMBcl_FileSystem table_;
};

/* ---- The built-in file systems, also to be called from others --------------------------- */

/* A file of the native library. */
class NativeFile final : public File {
public:
    explicit NativeFile(const SEVMBcl_File& file) noexcept : file_(file) {}
    ~NativeFile() override { NativeFile::close(); }
    std::int64_t read(void* p, std::size_t n) override { return file_.ops->read(file_.data, p, n); }
    std::int64_t write(const void* p, std::size_t n) override { return file_.ops->write(file_.data, p, n); }
    std::int64_t seek(std::int64_t offset, int whence) override { return file_.ops->seek(file_.data, offset, whence); }
    std::int64_t truncate(std::int64_t length) override { return file_.ops->truncate(file_.data, length); }
    std::int64_t sync() override { return file_.ops->sync ? file_.ops->sync(file_.data) : 0; }
    std::int64_t stat(SEVMBcl_Stat& out) override { return file_.ops->stat(file_.data, &out); }
    std::int64_t close() override
    {
        std::int64_t r = file_.ops ? file_.ops->close(file_.data) : 0;
        file_.ops = nullptr;
        return r;
    }

private:
    SEVMBcl_File file_;
};

class NativeFileSystem final : public FileSystem {
public:
    explicit NativeFileSystem(SEVMBcl_FileSystem* fs) noexcept : fs_(fs) {}
    ~NativeFileSystem() override { SEVMBcl_FreeFileSystem(fs_); }
    const SEVMBcl_FileSystem* table() const noexcept override { return fs_; }

    std::int64_t open(const std::string& path, std::uint32_t flags, std::uint32_t mode, std::unique_ptr<File>& out) override
    {
        SEVMBcl_File f{};
        std::int64_t r = fs_->open(fs_->user, path.c_str(), flags, mode, &f);
        if (r >= 0)
            out = std::make_unique<NativeFile>(f);
        return r;
    }
    std::int64_t stat(const std::string& path, bool follow, SEVMBcl_Stat& out) override { return fs_->stat(fs_->user, path.c_str(), follow, &out); }
    std::int64_t list(const std::string& path, std::vector<std::string>& names) override
    {
        void* dir = nullptr;
        std::int64_t r = fs_->opendir(fs_->user, path.c_str(), &dir);
        std::string name(256, '\0');
        while (r >= 0 && (r = fs_->readdir(fs_->user, dir, name.data(), name.size())) > 0) {
            auto n = static_cast<std::size_t>(r);
            if (n > name.size())
                name.resize(n);
            else
                names.push_back(name.substr(0, n));
        }
        if (dir)
            fs_->closedir(fs_->user, dir);
        return r;
    }
    std::int64_t mkdir(const std::string& path, std::uint32_t mode) override { return fs_->mkdir(fs_->user, path.c_str(), mode); }
    std::int64_t rmdir(const std::string& path) override { return fs_->rmdir(fs_->user, path.c_str()); }
    std::int64_t unlink(const std::string& path) override { return fs_->unlink(fs_->user, path.c_str()); }
    std::int64_t rename(const std::string& from, const std::string& to) override { return fs_->rename(fs_->user, from.c_str(), to.c_str()); }
    std::int64_t link(const std::string& from, const std::string& to) override
    {
        return fs_->link ? fs_->link(fs_->user, from.c_str(), to.c_str()) : -SEVMBCL_ENOSYS;
    }
    std::int64_t symlink(const std::string& target, const std::string& path) override
    {
        return fs_->symlink ? fs_->symlink(fs_->user, target.c_str(), path.c_str()) : -SEVMBCL_ENOSYS;
    }
    std::int64_t readlink(const std::string& path, std::string& target) override
    {
        std::int64_t r = fs_->readlink ? fs_->readlink(fs_->user, path.c_str(), nullptr, 0) : -SEVMBCL_ENOSYS;
        if (r > 0) {
            target.resize(static_cast<std::size_t>(r));
            r = fs_->readlink(fs_->user, path.c_str(), target.data(), target.size());
        }
        return r;
    }
    std::int64_t chmod(const std::string& path, std::uint32_t mode) override { return fs_->chmod(fs_->user, path.c_str(), mode); }
    std::int64_t utimens(const std::string& path, std::int64_t a, std::int64_t m) override { return fs_->utimens(fs_->user, path.c_str(), a, m); }

private:
    SEVMBcl_FileSystem* fs_;
};

/* The files below a directory of the host. The guest cannot leave it, see BCL.md. */
inline Result<std::shared_ptr<FileSystem>> directory(const std::string& path, bool read_only = false)
{
    SEVMBcl_FileSystem* fs = nullptr;
    std::int64_t r = SEVMBcl_NewDirectoryFileSystem(path.c_str(), read_only ? std::uint32_t{SEVMBCL_READ_ONLY} : 0u, &fs);
    if (r < 0)
        return FileSystem::error("cannot use the directory " + path, r);
    return std::shared_ptr<FileSystem>(std::make_shared<NativeFileSystem>(fs));
}

/* Files in memory. limit: bytes, 0 for no limit. */
inline Result<std::shared_ptr<FileSystem>> memory(std::uint64_t limit = 0)
{
    SEVMBcl_FileSystem* fs = nullptr;
    std::int64_t r = SEVMBcl_NewMemoryFileSystem(limit, &fs);
    if (r < 0)
        return FileSystem::error("cannot create a file system", r);
    return std::shared_ptr<FileSystem>(std::make_shared<NativeFileSystem>(fs));
}

/* ---- Programs ------------------------------------------------------------------------------ */

struct Options {
    /* Clean absolute paths of the guest. The longest match wins. Without any, the program finds no files. */
    std::vector<std::pair<std::string, std::shared_ptr<FileSystem>>> mounts;
    std::string directory = "/"; /* the current directory at first */
    std::vector<std::string> args;
    std::vector<std::pair<std::string, std::string>> env;
    std::unique_ptr<File> in, out, err; /* standard streams */
    bool inherit_stdio = false;         /* streams that are not given: those of this process */
    bool net = false;                   /* sockets */
    bool process = false;               /* starting programs, with all rights of this process */
    bool emulated_threads = false;      /* threads that take turns, see Vm::enable_emulated_threads */
};

/* Gives a VM the syscalls that Console, File and so on use. Call it before any CPU runs. The VM keeps the file systems. */
inline Result<void> attach(Vm& vm, Options options)
{
    if (SEVMBcl_GetAbiVersion() != SEVMBCL_ABI_VERSION)
        return Error{Status::InvalidArgument, "the SEVM.Bcl library has another ABI version"};
    struct Attached {
        std::vector<std::shared_ptr<FileSystem>> files;
        SEVMBcl* bcl = nullptr;
        Attached() = default;
        Attached(const Attached&) = delete;
        Attached& operator=(const Attached&) = delete;
        ~Attached() { SEVMBcl_Free(bcl); }
    };
    auto attached = std::make_shared<Attached>();
    std::vector<SEVMBcl_Mount> mounts;
    std::vector<const char*> args, env;
    std::vector<std::string> variables;
    for (const auto& m : options.mounts) {
        if (!m.second)
            return Error{Status::InvalidArgument, "no file system for " + m.first};
        mounts.push_back({m.first.c_str(), m.second->table()});
        attached->files.push_back(m.second);
    }
    for (const auto& a : options.args)
        args.push_back(a.c_str());
    args.push_back(nullptr);
    for (const auto& v : options.env)
        variables.push_back(v.first + "=" + v.second);
    for (const auto& v : variables)
        env.push_back(v.c_str());
    env.push_back(nullptr);
    vm.keep(attached);

    SEVMBcl_Config c{};
    c.struct_size = sizeof c;
    c.flags = (options.inherit_stdio ? std::uint32_t{SEVMBCL_INHERIT_STDIO} : 0u) | (options.net ? std::uint32_t{SEVMBCL_NET} : 0u) | (options.process ? std::uint32_t{SEVMBCL_PROCESS} : 0u)
        | (options.emulated_threads ? std::uint32_t{SEVMBCL_EMULATED_THREADS} : 0u);
    c.mounts = mounts.data();
    c.mount_count = static_cast<std::uint32_t>(mounts.size());
    c.directory = options.directory.c_str();
    c.args = args.data();
    c.env = env.data();
    std::unique_ptr<File>* streams[3] = {&options.in, &options.out, &options.err};
    for (int i = 0; i < 3; i++) {
        if (*streams[i]) {
            c.stdio[i].ops = &FileSystem::file_table();
            c.stdio[i].data = streams[i]->release(); /* closed by the library, also after a failure */
        }
    }
    SEVM_Status s = SEVMBcl_Attach(vm.handle(), &c, &attached->bcl);
    if (s != SEVM_OK)
        return Error{static_cast<Status>(s), "cannot attach SEVM.Bcl: a mount, the directory or a variable is not valid"};
    return {};
}

} // namespace bcl
} // namespace sevm

#undef SEVMBCL_HPP_TRY
#undef SEVMBCL_HPP_CATCH
#endif /* SEVM_BCL_HPP */
