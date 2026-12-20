# Assembly

The SEVM Assembly is a simplified Assembly language. Source files use the extension `.sevmasm`, object files `.sevo`, linked modules `.sevm`.

A minimal file:

```asm
data:
str0 "Data"
data1 x"FF 90 EF 00"
data2 $"./file"
data2_len %data2
data1_len %data1
code:
.main:
set.uint8 $18 10
set.uint8 $19 11
math2 add uint8 $18 $19 $20
cvt uint8 float $20
math1 sin float $20 $21
.lbl_0: 
```

# Lexical rules

- One statement per line. `;` starts a comment, except inside a string.
- Names consist of letters, digits, `_`, `.`, `$`, `:`, `<`, `>`, `(`, `)`, `,`, `[`, `]`, `` ` ``, `/`, `-`, `*`, `&` and `@`, and do not start with a digit. Names containing any other character, or that would be ambiguous, are written as `'quoted name'`.
- A register is `$` followed by `0` to `255`.
- Integers are decimal or `0x` hexadecimal, optionally with `-`. Float literals use `.` as decimal point and may have an exponent; `nan`, `inf` and `-inf` are allowed.
- Strings support `\n \r \t \0 \\ \" \xNN`.
- `float` is an alias of `single`, in every place a data type is used.

# Sections

`symbols:`, `data:` and `code:` start a section. They may appear in any order and more than once.

## symbols

| Statement | Meaning |
| :--- | :--- |
| `library io "std.io"` | `SYM_LIBRARY`; `io` is the local alias |
| `import func io .puts ["external name"]` | Imported function, optionally under another local name |
| `import global io counter ["external name"]` | Imported global |
| `extern func .helper`, `extern global tbl` | Defined in another object file, bound by the linker |
| `native func "host" .now ["external name"]` | `SYM_NATIVE`, provided by the host |
| `entry .main` | Sets `SYM_FLAG_ENTRY` |
| `export .main ["external name"]` | Sets `SYM_FLAG_EXPORT`, works for functions and globals |
| `func .util` | Makes a label a local function symbol |
| `readonly msg` | Sets `SYM_FLAG_READONLY` |

The leading `.` of a label is part of its name in the source, but not of the symbol name in the binary: `export .main` exports `main`.

Without any `entry` statement, the label `.main`, if present, is the entry point.

## data

| Statement | Content |
| :--- | :--- |
| `name "text"` | UTF-8 bytes followed by a NUL. The NUL is not counted by `%name` |
| `name x"FF 90"` | Bytes |
| `name $"./file"` | Content of a file. The path is relative to the source file |
| `name %other` | `uint64`: byte length of `other` |
| `name zero 256` | Zero bytes |
| `name <dtype> 1 2 3` | Values of a data type, little endian |
| `name @.main @msg+2` | 8-byte `MemPtr`s, filled in through relocations |
| `name lstr "text"` | `uint32` byte length, UTF-8 bytes, NUL: the string layout of the CIL transpiler |

Every name becomes a local `SYM_GLOBAL` with its size. `align 8` pads the data section. Pointers and `%name` values are aligned to 8 bytes automatically, typed values to their size, `lstr` to 4.

## code

Labels are written `.name:`. They are jump targets. A label becomes a function symbol when it is named in the `symbols` section or used by `call`, `sym` or `@`.

| Mnemonic | Instruction |
| :--- | :--- |
| `nop`, `halt` | `0x00`, `0x0F` |
| `math2 <op> <dtype> $l $r $v` | `0x01`; `add sub mul div mod pow atan2 max min and or xor shl shr` |
| `math1 <op> <dtype> $src $tgt` | `0x02`; `neg abs not sqrt sin cos tan floor ceil round` |
| `cvt <src_dtype> <dst_dtype> $src [$dst]` | `0x03`; one register converts in place |
| `mov $src $dst` | `0x10` |
| `set.<dtype> $dst <value>` | `0x11`; the value can also be `%name` |
| `sym $dst <name>` | `0x12` |
| `load <dtype> $ptr $dst [offset]` | `0x13` |
| `store <dtype> $ptr $src [offset]` | `0x14` |
| `alloc $size $dst` | `0x15` |
| `free $ptr` | `0x16` |
| `memcpy $src $dst $len` | `0x17` |
| `realloc $src $size $dst` | `0x18` |
| `cmp <op> <dtype> $l $r $dst` | `0x20`; `eq neq lt lte gt gte` |
| `jmp .label` | `0x21` |
| `jnz $cond .label`, `jz $cond .label` | `0x22` |
| `call <argc> $ret <name>` | `0x23` |
| `callptr <argc> $ret $fn` | `0x24` |
| `ret $val` | `0x25` |
| `syscall <argc> $ret <ns> <fn>` | `0x26` |

# Example

```asm
symbols:
readonly msg
data:
msg "Hello, World!\n"
code:
.main:
set.uint64 $0 1          ; stdout
sym $1 msg
set.uint64 $2 %msg
syscall 3 $3 0x0002 0x0002   ; io.write
set.int64 $0 0
ret $0
```

# Object files

A `.sevo` file uses the same format as a `.sevm` file. A symbol that another object must define has `SYM_FLAG_IMPORT` set and `ModuleIndex = 0xFFFFFFFF`. The linker binds such symbols by name to exported or local definitions of the other objects: exported ones first. Two exported definitions with the same name are an error.
