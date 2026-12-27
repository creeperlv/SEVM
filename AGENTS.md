# AGENTS.md

Rules for every agent (and human) working in this repository. Instructions from the project owner in the current conversation override this file.

## Start here

1. Read [STATUS.md](STATUS.md): what is done, what is next, which stubs are open.
2. Read your task in [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md), including its "done when" column.
3. Read the spec documents your task touches.

| Document | Authority over |
| :--- | :--- |
| [docs/DESIGN.md](docs/DESIGN.md) | Memory model, binary format, C API |
| [docs/INSTRUCTIONS.md](docs/INSTRUCTIONS.md) | Opcodes and calling convention |
| [docs/ASSEMBLY.md](docs/ASSEMBLY.md) | Assembly language |
| [docs/EMBEDDING.md](docs/EMBEDDING.md) | Use of the C API and the bindings by host programs, and the NuGet packages |
| [docs/Tools/](docs/Tools/) | Runtime and transpiler. `Sevm.Sdk` is the NuGet package for building guest projects, `sevmciltcore` is the transpiler SDK, `SevmCore` the basic `System.*` types for every host, `Sevm.Net.Standard` the part of the limited BCL that needs `sevm-urt` |
| [docs/Tools/GarbageCollector.md](docs/Tools/GarbageCollector.md), [docs/Tools/JSCompiler.md](docs/Tools/JSCompiler.md) | The garbage collector, and the JavaScript compiler with its runtime |
| [docs/Tools/BCL.md](docs/Tools/BCL.md) | The .NET library for guests, its native library `sevmbcl`, and file systems of the host |
| [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) | Order of work, and the decisions in its section 2 until task F-01 has moved them into the specs |

If code and spec disagree, or two specs do, do not pick silently. Record the problem as a decision in section 2 of the plan, list it in STATUS.md, and tell the owner.

## Scope

Work in the order **VM → ASM → URT → CIL transpiler with limited BCL → Bindings → garbage collector → JavaScript compiler with limited `jsrt` → .NET BCL as a library for every host**.

The current stage is the **.NET BCL as a portable library** ([docs/Tools/BCL.md](docs/Tools/BCL.md)), which `sevm-urt` and other hosts use. Do not start, scaffold or stub any of the following:

- GUI
- Tier-2 and Tier-3 platforms

Also by owner decision:

- **Do not create GitHub Actions workflows.** Verification runs locally.
- **Only Windows x64 and Linux x64 (WSL) are verified for every task.** Linux arm64 and macOS arm64 get basic tests when the owner asks. Keep the code portable to the other Tier-1 platforms, but do not let them block a task, and never claim that they work.

## No mocks

**Mocks are forbidden**, in production code and in tests. Only stubs are allowed, under the rules in the next section.

| | Meaning here | Allowed |
| :--- | :--- | :--- |
| **Mock** | A stand-in that imitates a component's behaviour, returns scripted or made-up results, or records calls for verification. Includes fakes, spies, and mocking libraries (Moq, NSubstitute, FFF, CMock, …) | **Never** |
| **Stub** | A placeholder for a component that does not exist *yet*. It does nothing except fail loudly | Temporarily |
| **Real component** | The actual implementation | Always. This is the default |

In practice:

- Test against the real thing: the real VM, real files in a temporary directory, real loopback sockets, real processes and threads.
- Never hard-code a result to make a test pass, and never add code that behaves differently because it is being tested.
- If something is hard to test without a mock, change the design or write a higher-level test.

These are not mocks:

- Input data, golden binaries, and the bytecode builder.
- A test that acts as a genuine embedding host through the public API, for example by registering its own syscall handler to test `SEVM_SetSyscall`. Reimplementing a *URT* syscall in a test to avoid using the URT is a mock.
- Making a real component fail through a public hook, such as an allocator that forwards to `malloc` and fails the *n*-th request.

## Stubs

Use a stub only when the current task needs something to exist that belongs to a later task. Prefer reordering the work.

1. **Fail loudly.** A stub must trap, return the documented "not implemented" error, or abort. It must never report success, return a plausible value, or do nothing silently.

   ```c
   /* STUB(S-012): MEMCPY is implemented in VM-08 */
   return sevm_trap(cpu, "MEMCPY is not implemented (S-012)");
   ```

2. **Register it.** Put a `STUB(S-nnn)` marker at the stub and a row with the same ID in the registry in STATUS.md, in the same commit. Name the task that will replace it. IDs are never reused.
3. **Replace it as soon as the real implementation exists.** The change that implements a feature also deletes the stub, its marker and its registry row, and points all callers to the real code. Never keep both, not even behind a flag.
4. **Do not count it as progress.** No task is done while a stub for its scope remains. A test must not pass *because of* a stub, apart from a test asserting that it fails loudly. Remove such tests with the stub.
5. **Check before you commit.** `git grep "STUB(S-" -- src` must match the registry. Task F-04 automates this.

A phase cannot be finished with open stubs in its components. A platform limit documented in the spec (`ENOSYS` for `chown` on Windows) is final behaviour, not a stub.

## Commits

**Commit frequently.** This is standing permission to commit your own work in this repository without asking each time.

- Commit whenever a small, coherent step works: one opcode group, one syscall, one parser feature with its tests. Several commits per task are normal. Do not leave finished work uncommitted while starting something else, and commit before any risky refactoring.
- Every commit builds and passes the tests that exist. Genuinely unfinished work may be committed only if it builds and its gaps are registered stubs.
- One topic per commit. Keep pure formatting or renaming separate from behaviour changes.
- Subject line: task ID and an imperative summary, at most 72 characters. Use the body for reasons.

  ```text
  VM-08: Implement MEMCPY with overlap support

  Both ranges are validated before any byte is written (D-07).
  Removes stub S-012.
  ```

- Stage files by name and review `git diff --cached` first. Other agents may be working in the same tree: never commit, revert or overwrite changes you did not make.
- Never commit build output, secrets, certificates, or private keys. Test certificates are generated during the test run.
- Do not push, force-push, rewrite published history, tag, or publish packages unless the owner asks.

## STATUS.md

STATUS.md always shows the **newest** state, not a history; git has the history.

- Update it in the same commit as the change it describes: task states, stub registry, verified platforms, next steps.
- Replace outdated text instead of appending to it.
- Write only what you have observed. "Tests pass" means you ran them on that platform. Anything else is *unverified*.
- Mark a task *done* only when its "done when" column holds.

## Building and testing

C and C++ on Windows, from the repository root:

```text
cmake --preset msvc-x64
cmake --build --preset msvc-x64
ctest --preset msvc-x64
```

Linux, also from Windows through WSL. Copies the working tree to `~/.cache/sevm-verify`, builds it there and runs all tests with GCC, Clang, ASan/UBSan and TSan. Pass preset names to run only some:

```text
wsl -- sh scripts/verify-linux.sh
```

C#, on both platforms, after the CMake build (the tests of the C# binding use its library; on Linux that of the `gcc` preset):

```text
dotnet test Sevm.slnx
```

Rules:

- Run all tests on both verified platforms before marking a task done: Windows x64 with MSVC, and Linux x64 with GCC and Clang in WSL.
- A bug fix starts with a test that fails.
- Keep fuzzing short: a few minutes per run, never long enough to hold up development.
- Never disable, skip or weaken a test to get a green result. If the test itself is wrong, fix it and say why in the commit. Skipping is acceptable only where the operating system lacks the feature, and must print the reason.
- Report failures as they are, with their output.

## Code rules

**C core (`src/SEVM`)**

- C99 without compiler extensions, standard library and libm only. No OS headers. Compiler builtins only in `sevm_atomic.h`.
- The guest is untrusted. No guest program or binary file may cause undefined behaviour in the host. Check every offset, length and index, and check for overflow *before* the arithmetic.
- No global mutable state. Every allocation goes through the VM's hooks and is checked.
- Read and write guest memory and file fields with the little-endian helpers, never through pointer casts.
- Public names start with `SEVM_`, internal names with `sevm_`. Everything not in `sevm.h` is internal.

**URT (`src/tools/sevm-urt`)**

- OS headers and OS `#ifdef`s only under `pal/`.
- Every syscall exists in `docs/Tools/URT-SYSCALLS.md`, which changes in the same commit as the code.
- Every blocking call pins its guest buffers and uses the blocking section.

**C# tools**

- One SEF reader/writer and one instruction codec, in `Sevm.Format`. Do not duplicate them.
- Errors have a stable code and a source position.

**C# guest libraries**

- `SevmCore` and `sevmciltcore` work in every host. Their only syscalls are the optional `core.panic` and those of the VM for [stack traces and exceptions](docs/DESIGN.md#stack-traces). Whatever needs `sevm-urt` goes into `Sevm.Net.Standard`.

**General**

- New third-party dependencies need the owner's approval. Already planned: libffi for `sevm-urt` only, OpenSSL for TLS outside of Windows (loaded at run time), Mono.Cecil for the transpiler, and a standard .NET test framework.
- Warnings are errors. Fix the cause rather than suppressing it.
- Changing the ISA, the binary format or the public API means updating the spec, the golden vectors, the C code and the C# code together.

## Before you stop

- [ ] The work builds, and the tests ran on the platforms you claim.
- [ ] No mocks. Every stub fails loudly and is registered. Replaced stubs are gone.
- [ ] Specs match the code.
- [ ] STATUS.md shows the newest state, including anything unfinished or failing.
- [ ] Everything of yours is committed.
