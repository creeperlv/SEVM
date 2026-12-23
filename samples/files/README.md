# A host that decides where files are

An ordinary .NET program runs in SEVM, inside another .NET program. The host uses the package `Sevm.Bcl` and puts three file systems into the VM:

| The guest opens | The file is |
| :--- | :--- |
| `/test` | `~/.sevm-files/vm/instance/test` |
| `/packed/report.txt` | `~/.sevm-files/vm/packed/report.txt`, compressed with gzip |
| `/tmp/report.txt` | Only in memory, at most 16 MiB |

| Project | Runs on | Content |
| :--- | :--- | :--- |
| [host](host/Program.cs) | .NET | Runs a `.sevm` file. [GzipFileSystem.cs](host/GzipFileSystem.cs) is a file system of its own, in about 100 lines |
| [visits](visits/Program.cs) | SEVM | Counts its visits in `/test`, and writes a report |

## Running it

In PowerShell, from the root of the repository. Build SEVM and tell the host where the native libraries are:

```powershell
cmake --preset msvc-x64
cmake --build --preset msvc-x64
$env:PATH = "$PWD\build\msvc-x64\bin\Release;$env:PATH"
```

Build the program and run it. The build makes the `.sevm` file next to the `.dll`:

```powershell
dotnet build samples/files/visits -c Release
dotnet run --project samples/files/host -- samples/files/visits/bin/Release/netstandard2.0/visits.sevm Ada
```

`--instance directory` and `--packed directory`, before the program, choose other places. On Linux, use the preset `gcc` and `export LD_LIBRARY_PATH=$PWD/build/gcc/bin`.

The guest cannot leave its three places, and sees neither the variables nor the network of the host. [BCL.md](../../docs/Tools/BCL.md) has all rules.
