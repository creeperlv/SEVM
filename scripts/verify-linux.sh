#!/bin/sh
# Builds and tests the working tree on Linux, outside of the source directory.
# From Windows: wsl -- sh scripts/verify-linux.sh [preset...]
# Without arguments also runs the C# tests.
set -e
src=$(cd "$(dirname "$0")/.." && pwd)
work=${SEVM_VERIFY_DIR:-$HOME/.cache/sevm-verify}
mkdir -p "$work/src"
cd "$src"
git -c safe.directory='*' ls-files -co --exclude-standard | while IFS= read -r f; do
  [ -f "$f" ] && printf '%s\n' "$f"
done | sort > "$work/files"
# Remove files that no longer exist in the working tree, keep build directories.
(cd "$work/src" && find . -type f ! -path './build/*' ! -path '*/bin/*' ! -path '*/obj/*' | sed 's|^\./||' | sort) |
  comm -23 - "$work/files" | (cd "$work/src" && xargs -r -d '\n' rm -f)
tar cf - -T "$work/files" | tar xf - -C "$work/src"
cd "$work/src"
dotnet=
if [ $# -eq 0 ]; then
  set -- gcc clang asan-ubsan tsan
  dotnet=1
fi
for p in "$@"; do
  echo "== $p"
  cmake --preset "$p" > "$work/$p.log" 2>&1 || { tail -30 "$work/$p.log"; exit 1; }
  cmake --build --preset "$p" -j "$(nproc)" > "$work/$p.log" 2>&1 || { grep -E 'error|Error|warning' "$work/$p.log" | head -40; exit 1; }
  [ "$p" = fuzz ] && continue
  ctest --preset "$p" -j "$(nproc)" > "$work/$p.log" 2>&1 || { tail -80 "$work/$p.log"; exit 1; }
  tail -3 "$work/$p.log"
done
# After the gcc preset, because the binding tests use its libsevm.so.
if [ "$dotnet" ]; then
  echo "== dotnet"
  dotnet test Sevm.slnx > "$work/dotnet.log" 2>&1 || { tail -60 "$work/dotnet.log"; exit 1; }
  grep -E '^Passed!' "$work/dotnet.log"
fi
