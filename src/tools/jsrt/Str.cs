// Strings: UTF-16 units, with one byte for each if all are below 256.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>A flat string has its units after the header. A rope is the unread result of `+`,
    /// and becomes a link to a flat string when something reads it.</summary>
    public class Str
    {
        public const byte Narrow = 0, Wide = 1, Rope = 2, Link = 3;
        public const int Data = 24;
        public const uint MaxLength = 0x1FFFFFE8;

        public uint Length;
        public uint Hash;       /* 0: not computed yet */
        public byte Kind;
        public bool HasWide;    /* of a rope: a part is wide */
        public bool IsAtom;     /* in the table of property names */
        public bool IsIndex;    /* an atom that is the index of an element, such as "12" */
        public uint Index;
        /* Only in ropes and links */
        public Str Left, Right;
    }

    public static partial class Rt
    {
        /* ---- Creation ------------------------------------------------------ */

        /// <summary>A flat string whose units the caller writes.</summary>
        public static Str NewStr(uint length, bool wide)
        {
            MemPtr p = Memory.AllocData(Str.Data + ((ulong)length << (wide ? 1 : 0)));
            if (Memory.IsNull(p))
                OutOfMemory();
            Str s = ToStr(p);
            s.Length = length;
            s.Kind = wide ? Str.Wide : Str.Narrow;
            return s;
        }

        public static MemPtr DataOf(Str flat) => Memory.AddressOf(flat) + Str.Data;

        /// <summary>From well-formed UTF-8.</summary>
        public static Str FromUtf8(MemPtr p, uint bytes)
        {
            uint length = 0;
            bool wide = false;
            for (uint i = 0; i < bytes; i++)
            {
                byte b = Memory.LoadByte(p + i);
                if ((b & 0xC0) != 0x80)
                    length++;
                if (b >= 0xF0)
                    length++;
                wide |= b > 0xC3;
            }
            Str s = NewStr(length, wide);
            MemPtr to = DataOf(s);
            if (!wide && length == bytes)
            {
                Memory.Copy(p, to, bytes);
                return s;
            }
            for (uint i = 0; i < bytes;)
            {
                uint c = Memory.LoadByte(p + i++);
                int more = c < 0xC0 ? 0 : c < 0xE0 ? 1 : c < 0xF0 ? 2 : 3;
                if (more > 0)
                    c &= 0x3Fu >> more;
                for (; more > 0 && i < bytes; more--)
                    c = c << 6 | (uint)(Memory.LoadByte(p + i++) & 0x3F);
                if (!wide)
                {
                    Memory.Store(to, (byte)c);
                    to += 1;
                    continue;
                }
                if (c >= 0x10000)
                {
                    Memory.Store(to, (ushort)(0xD7C0 + (c >> 10)));
                    to += 2;
                    c = 0xDC00 | (c & 0x3FF);
                }
                Memory.Store(to, (ushort)c);
                to += 2;
            }
            return s;
        }

        public static Str FromText(string text) => FromUtf8(Memory.DataOf(text), (uint)text.Length);

        /// <summary>UTF-8 with a NUL at the end. Lone surrogates become U+FFFD.</summary>
        public static string ToText(Str s)
        {
            s = Flat(s);
            MemPtr from = DataOf(s);
            uint n = s.Length, bytes = 0;
            bool wide = s.Kind == Str.Wide;
            for (uint i = 0; i < n; i++)
            {
                uint c = wide ? Memory.LoadUInt16(from + i * 2) : Memory.LoadByte(from + i);
                bytes += c < 0x80 ? 1u : c < 0x800 ? 2u : 3u;
                if ((c & 0xFC00) == 0xD800 && i + 1 < n && (Memory.LoadUInt16(from + (i + 1) * 2) & 0xFC00) == 0xDC00)
                {
                    bytes++;
                    i++;
                }
            }
            MemPtr result = Memory.AllocData((ulong)bytes + 5), to = result + 4;
            if (Memory.IsNull(result))
                OutOfMemory();
            Memory.Store(result, bytes);
            if (bytes == n)
            {
                Memory.Copy(from, to, n);
                return Memory.AsString(result);
            }
            for (uint i = 0; i < n; i++)
            {
                uint c = wide ? Memory.LoadUInt16(from + i * 2) : Memory.LoadByte(from + i);
                if ((c & 0xF800) == 0xD800)
                {
                    uint low = i + 1 < n ? Memory.LoadUInt16(from + (i + 1) * 2) : 0u;
                    if ((c & 0x400) == 0 && (low & 0xFC00) == 0xDC00)
                    {
                        c = 0x10000 + ((c & 0x3FF) << 10) + (low & 0x3FF);
                        i++;
                    }
                    else
                        c = 0xFFFD;
                }
                if (c < 0x80)
                {
                    Memory.Store(to, (byte)c);
                    to += 1;
                    continue;
                }
                int more = c < 0x800 ? 1 : c < 0x10000 ? 2 : 3;
                Memory.Store(to, (byte)(0xFF00u >> (more + 1) | c >> (6 * more)));
                to += 1;
                while (more-- > 0)
                {
                    Memory.Store(to, (byte)(0x80 | (c >> (6 * more) & 0x3F)));
                    to += 1;
                }
            }
            return Memory.AsString(result);
        }

        /* ---- Reading ------------------------------------------------------- */

        /// <summary>The same string with its units in one piece.</summary>
        public static Str Flat(Str s)
        {
            if (s.Kind < Str.Rope)
                return s;
            if (s.Kind == Str.Link)
                return s.Left;
            Str flat = NewStr(s.Length, s.HasWide);
            bool wide = s.HasWide;
            MemPtr data = DataOf(flat);
            uint end = s.Length;
            /* From right to left, so that text from appending in a loop needs no space. */
            Str[] waiting = new Str[16];
            int count = 0;
            Str part = s;
            while (true)
            {
                while (part.Kind == Str.Rope)
                {
                    if (count == waiting.Length)
                    {
                        Str[] more = new Str[count * 2];
                        for (int i = 0; i < count; i++)
                            more[i] = waiting[i];
                        waiting = more;
                    }
                    waiting[count++] = part.Left;
                    part = part.Right;
                }
                if (part.Kind == Str.Link)
                    part = part.Left;
                end -= part.Length;
                CopyUnits(part, 0, part.Length, data, end, wide);
                if (count == 0)
                    break;
                part = waiting[--count];
            }
            s.Kind = Str.Link;
            s.Left = flat;
            s.Right = null;
            return flat;
        }

        /// <summary>Copies units of a flat string to position `at` of data with the given width.</summary>
        public static void CopyUnits(Str flat, uint start, uint length, MemPtr data, uint at, bool wide)
        {
            MemPtr from = DataOf(flat);
            if (flat.Kind == Str.Wide)
            {
                Memory.Copy(from + start * 2, data + at * 2, (ulong)length * 2);
                return;
            }
            from += start;
            if (!wide)
            {
                Memory.Copy(from, data + at, length);
                return;
            }
            data += at * 2;
            for (uint i = 0; i < length; i++)
                Memory.Store(data + i * 2, (ushort)Memory.LoadByte(from + i));
        }

        /// <summary>A unit of a flat string.</summary>
        public static uint UnitAt(Str flat, uint i)
        {
            MemPtr p = Memory.AddressOf(flat);
            return flat.Kind == Str.Wide ? Memory.LoadUInt16(p + (Str.Data + (long)i * 2)) : Memory.LoadByte(p + (Str.Data + (long)i));
        }

        private static readonly Value[] singles = new Value[256];

        /// <summary>A string of one unit.</summary>
        public static ulong Single(uint unit)
        {
            if (unit >= 256)
            {
                Str w = NewStr(1, true);
                Memory.Store(DataOf(w), (ushort)unit);
                return Of(w);
            }
            ulong known = singles[unit].V;
            if (known != 0)
                return known;
            Str s = NewStr(1, false);
            Memory.Store(DataOf(s), (byte)unit);
            return singles[unit].V = Of(Intern(s));
        }

        public static ulong Empty;

        public static ulong Substring(Str s, uint start, uint end)
        {
            if (start >= end)
                return Empty;
            if (start == 0 && end == s.Length)
                return Of(s);
            s = Flat(s);
            uint length = end - start;
            if (length == 1)
                return Single(UnitAt(s, start));
            bool wide = false;
            if (s.Kind == Str.Wide)
            {
                MemPtr p = DataOf(s);
                for (uint i = start; i < end && !wide; i++)
                    wide = Memory.LoadUInt16(p + i * 2) >= 256;
                if (!wide)
                {
                    Str n = NewStr(length, false);
                    MemPtr to = DataOf(n);
                    for (uint i = 0; i < length; i++)
                        Memory.Store(to + i, (byte)Memory.LoadUInt16(p + (start + i) * 2));
                    return Of(n);
                }
            }
            Str r = NewStr(length, wide);
            CopyUnits(s, start, length, DataOf(r), 0, wide);
            return Of(r);
        }

        /// <summary>The result of `+`, or the exception mark if it is too long.</summary>
        public static ulong Concat(ulong a, ulong b)
        {
            Str l = AsStr(a << 32), r = AsStr(b << 32);
            if (l.Length == 0)
                return b;
            if (r.Length == 0)
                return a;
            uint length = l.Length + r.Length;
            if (length > Str.MaxLength)
                return Throw(RangeError, "Invalid string length");
            bool wide = l.Kind == Str.Wide || l.HasWide || r.Kind == Str.Wide || r.HasWide;
            if (length < 32)
            {
                l = Flat(l);
                r = Flat(r);
                Str s = NewStr(length, wide);
                MemPtr data = DataOf(s);
                CopyUnits(l, 0, l.Length, data, 0, wide);
                CopyUnits(r, 0, r.Length, data, l.Length, wide);
                return Of(s);
            }
            Str rope = new Str();
            rope.Length = length;
            rope.Kind = Str.Rope;
            rope.HasWide = wide;
            rope.Left = l.Kind == Str.Link ? l.Left : l;
            rope.Right = r.Kind == Str.Link ? r.Left : r;
            return Of(rope);
        }

        /* ---- Comparison ---------------------------------------------------- */

        public static uint HashOf(Str flat)
        {
            uint hash = flat.Hash;
            if (hash != 0)
                return hash;
            hash = 2166136261;
            MemPtr p = DataOf(flat);
            uint n = flat.Length;
            if (flat.Kind == Str.Wide)
                for (uint i = 0; i < n; i++)
                    hash = (hash ^ Memory.LoadUInt16(p + i * 2)) * 16777619;
            else
                for (uint i = 0; i < n; i++)
                    hash = (hash ^ Memory.LoadByte(p + i)) * 16777619;
            hash ^= hash >> 15;
            if (hash == 0)
                hash = 1;
            flat.Hash = hash;
            return hash;
        }

        public static bool SameText(Str a, Str b)
        {
            if (a == b)
                return true;
            if (a.Length != b.Length || (a.IsAtom && b.IsAtom))
                return false;
            a = Flat(a);
            b = Flat(b);
            if (a.IsAtom && b.IsAtom)
                return a == b;
            if (a.Hash != 0 && b.Hash != 0 && a.Hash != b.Hash)
                return false;
            if (a.Kind == b.Kind)
            {
                MemPtr p = DataOf(a), q = DataOf(b);
                uint bytes = a.Length << a.Kind, i = 0;
                for (; i + 8 <= bytes; i += 8)
                    if (Memory.LoadUInt64(p + i) != Memory.LoadUInt64(q + i))
                        return false;
                for (; i < bytes; i++)
                    if (Memory.LoadByte(p + i) != Memory.LoadByte(q + i))
                        return false;
                return true;
            }
            for (uint i = 0; i < a.Length; i++)
                if (UnitAt(a, i) != UnitAt(b, i))
                    return false;
            return true;
        }

        /// <summary>Order by units, as `<` and sort want it: negative, 0 or positive.</summary>
        public static int Compare(Str a, Str b)
        {
            a = Flat(a);
            b = Flat(b);
            uint n = Math.Min(a.Length, b.Length);
            for (uint i = 0; i < n; i++)
            {
                uint x = UnitAt(a, i), y = UnitAt(b, i);
                if (x != y)
                    return x < y ? -1 : 1;
            }
            return a.Length == b.Length ? 0 : a.Length < b.Length ? -1 : 1;
        }

        /// <summary>First position of `what` from `start` on, or -1. Both are flat.</summary>
        public static int IndexOf(Str s, Str what, uint start)
        {
            if (what.Length > s.Length)
                return -1;
            uint last = s.Length - what.Length;
            if (what.Length == 0)
                return (int)Math.Min(start, s.Length);
            uint first = UnitAt(what, 0);
            for (uint i = start; i <= last; i++)
                if (UnitAt(s, i) == first && Matches(s, what, i))
                    return (int)i;
            return -1;
        }

        public static bool Matches(Str s, Str what, uint at)
        {
            if (at + what.Length > s.Length)
                return false;
            for (uint k = 0; k < what.Length; k++)
                if (UnitAt(s, at + k) != UnitAt(what, k))
                    return false;
            return true;
        }

        /* ---- Property names ------------------------------------------------ */

        private static Str[] atoms = new Str[1024];
        private static int atomCount;

        /// <summary>The one string with this text that is used as the name of properties. These stay forever.</summary>
        public static Str Intern(Str s)
        {
            s = Flat(s);
            if (s.IsAtom)
                return s;
            uint mask = (uint)atoms.Length - 1, i = HashOf(s) & mask;
            for (; atoms[i] != null; i = (i + 1) & mask)
                if (atoms[i].Hash == s.Hash && SameText(atoms[i], s))
                    return atoms[i];
            s.IsAtom = true;
            uint c = s.Length == 0 ? 0u : UnitAt(s, 0);
            if (c - '0' < 10 && s.Length <= 10 && (c != '0' || s.Length == 1))
            {
                ulong n = 0;
                uint k = 0;
                for (; k < s.Length && UnitAt(s, k) - '0' < 10; k++)
                    n = n * 10 + (UnitAt(s, k) - '0');
                if (k == s.Length && n < 0xFFFFFFFF)
                {
                    s.IsIndex = true;
                    s.Index = (uint)n;
                }
            }
            atoms[i] = s;
            if (++atomCount * 2 > atoms.Length)
            {
                Str[] old = atoms;
                atoms = new Str[old.Length * 2];
                mask = (uint)atoms.Length - 1;
                for (int k = 0; k < old.Length; k++)
                {
                    if (old[k] == null)
                        continue;
                    uint at = old[k].Hash & mask;
                    while (atoms[at] != null)
                        at = (at + 1) & mask;
                    atoms[at] = old[k];
                }
            }
            return s;
        }

        public static ulong Atom(string text) => Of(Intern(FromText(text)));
    }

    /// <summary>Builds a string from parts.</summary>
    public class Builder
    {
        private MemPtr data = Memory.AllocData(64);
        private uint capacity = 64; /* in bytes */
        private bool wide;
        public uint Length;

        private void Reserve(uint units, bool needsWide)
        {
            if (needsWide && !wide)
            {
                MemPtr old = data;
                capacity = Math.Max(capacity * 2, (Length + units) * 2);
                data = Memory.AllocData(capacity);
                if (Memory.IsNull(data))
                    Rt.OutOfMemory();
                for (uint i = 0; i < Length; i++)
                    Memory.Store(data + i * 2, (ushort)Memory.LoadByte(old + i));
                wide = true;
            }
            ulong wanted = (ulong)(Length + units) << (wide ? 1 : 0);
            if (wanted <= capacity)
                return;
            if (Length + units > Str.MaxLength)
                Rt.Fail("a string is too long");
            capacity = Math.Max(capacity * 2, (uint)wanted);
            data = Memory.Realloc(data, capacity);
            if (Memory.IsNull(data))
                Rt.OutOfMemory();
        }

        public void Add(uint unit)
        {
            Reserve(1, unit >= 256);
            if (wide)
                Memory.Store(data + Length * 2, (ushort)unit);
            else
                Memory.Store(data + Length, (byte)unit);
            Length++;
        }

        public void Add(Str s) => Add(s, 0, s.Length);

        public void Add(Str s, uint start, uint length)
        {
            s = Rt.Flat(s);
            Reserve(length, s.Kind == Str.Wide);
            Rt.CopyUnits(s, start, length, data, Length, wide);
            Length += length;
        }

        public void Add(string text)
        {
            for (int i = 0; i < text.Length; i++)
                Add((uint)text[i]); /* only ASCII */
        }

        public void AddCodePoint(uint c)
        {
            if (c >= 0x10000)
            {
                Add(0xD7C0 + (c >> 10));
                c = 0xDC00 | (c & 0x3FF);
            }
            Add(c);
        }

        public ulong Finish()
        {
            if (Length == 0)
                return Rt.Empty;
            Str s = Rt.NewStr(Length, wide);
            Memory.Copy(data, Rt.DataOf(s), (ulong)Length << (wide ? 1 : 0));
            return Rt.Of(s);
        }
    }
}
