using sevmciltcore;

namespace System
{
    /* Type tests, casts and boxes. An object starts with the address of its virtual table, which identifies the type.
     * Before the table, see RuntimeType in sevmciltc: what the type is, its interfaces, the table of the base type, the name. */
    internal static partial class SevmRuntime
    {
        private const int Info = 32, Base = 16, Name = 8;
        /* Strings and arrays. Their box contains a reference to them. */
        private const ulong IsBare = 2;

        private static MemPtr TypeOf(MemPtr o) => Memory.LoadMemPtr(o);
        private static string NameOf(MemPtr type) => Memory.AsString(Memory.LoadMemPtr(type - Name));

        /// <summary>The type of an object. Several of them can stand for one type.</summary>
        internal sealed class ObjectType : Type
        {
            private readonly MemPtr table;
            internal ObjectType(object o) { table = TypeOf(Memory.AddressOf(o)); }

            internal override ulong Id => (ulong)table;
            public override string FullName => NameOf(table);
            public override string Name
            {
                get
                {
                    /* Namespace.Outer+List`1[Type.Argument][] */
                    string full = NameOf(table), rest = "";
                    int end = full.IndexOf('['), after = end;
                    if (end < 0)
                        end = full.Length;
                    else
                    {
                        if (full[end + 1] != ']')
                            for (int depth = 0; after == end || depth != 0; after++)
                                depth += full[after] == '[' ? 1 : full[after] == ']' ? -1 : 0;
                        rest = full.Substring(after);
                    }
                    int start = end;
                    while (start > 0 && full[start - 1] != '.' && full[start - 1] != '+')
                        start--;
                    return full.Substring(start, end - start) + rest;
                }
            }
        }

        private static void InvalidCast(MemPtr o, string to) =>
            throw new InvalidCastException("Unable to cast object of type '" + NameOf(TypeOf(o)) + "' to type '" + to + "'.");

        private static bool Derives(MemPtr type, MemPtr from)
        {
            for (; !Memory.IsNull(type); type = Memory.LoadMemPtr(type - Base))
                if ((ulong)type == (ulong)from)
                    return true;
            return false;
        }

        private static bool Implements(MemPtr o, MemPtr type)
        {
            /* Pairs of an interface and a table, and a 0 at the end */
            MemPtr at = Memory.LoadMemPtr(TypeOf(o) - 24);
            if (Memory.IsNull(at))
                return false;
            for (; ; at = at + 16)
            {
                MemPtr i = Memory.LoadMemPtr(at);
                if ((ulong)i == (ulong)type)
                    return true;
                if (Memory.IsNull(i))
                    return false;
            }
        }

        /* `as`: the object, or null if it has another type */
        internal static MemPtr IsClass(MemPtr o, MemPtr type) => !Memory.IsNull(o) && Derives(TypeOf(o), type) ? o : (MemPtr)0;
        internal static MemPtr IsInterface(MemPtr o, MemPtr type) => !Memory.IsNull(o) && Implements(o, type) ? o : (MemPtr)0;
        /// <summary>The string or array in a box.</summary>
        internal static MemPtr IsContent(MemPtr o, MemPtr type) =>
            !Memory.IsNull(o) && Derives(TypeOf(o), type) ? Memory.LoadMemPtr(o + 8) : (MemPtr)0;

        internal static MemPtr CastClass(MemPtr o, MemPtr type)
        {
            if (!Memory.IsNull(o) && !Derives(TypeOf(o), type))
                InvalidCast(o, NameOf(type));
            return o;
        }

        internal static MemPtr CastInterface(MemPtr o, MemPtr type)
        {
            if (!Memory.IsNull(o) && !Implements(o, type))
                InvalidCast(o, Memory.AsString(Memory.LoadMemPtr(type)));
            return o;
        }

        internal static MemPtr CastContent(MemPtr o, MemPtr type)
        {
            if (Memory.IsNull(o))
                return o;
            if (!Derives(TypeOf(o), type))
                InvalidCast(o, NameOf(type));
            return Memory.LoadMemPtr(o + 8);
        }

        /// <summary>The address of the value in a box.</summary>
        internal static MemPtr Unbox(MemPtr o, MemPtr type)
        {
            if (Memory.IsNull(o))
                throw new NullReferenceException();
            MemPtr actual = TypeOf(o);
            if ((ulong)actual != (ulong)type)
            {
                /* An enum and its number, or two enums with the same kind of number */
                ulong info = Memory.LoadUInt64(actual - Info);
                if ((info >> 8 & 0xFF) == 0 || info != Memory.LoadUInt64(type - Info))
                    InvalidCast(o, NameOf(type));
            }
            return o + 8;
        }

        /// <summary>`==` of references. Two boxes of the same string or array are the same.</summary>
        internal static bool Same(MemPtr a, MemPtr b)
        {
            if ((ulong)a == (ulong)b)
                return true;
            if (Memory.IsNull(a) || Memory.IsNull(b))
                return false;
            return (Memory.LoadUInt64(TypeOf(a) - Info) & Memory.LoadUInt64(TypeOf(b) - Info) & 0xFF) == IsBare
                && Memory.LoadUInt64(a + 8) == Memory.LoadUInt64(b + 8);
        }

        /// <summary>The address that stands for an object: not the box of an array, because there can be several.</summary>
        internal static ulong Identity(MemPtr o) =>
            !Memory.IsNull(o) && Memory.LoadUInt64(TypeOf(o) - Info) == IsBare ? Memory.LoadUInt64(o + 8) : (ulong)o;

        internal static bool HasFlag(MemPtr o, MemPtr flag)
        {
            if (Memory.IsNull(flag))
                ArgumentNull("flag");
            if ((ulong)TypeOf(o) != (ulong)TypeOf(flag))
                WrongEnum();
            ulong wanted = EnumValue(flag);
            return (EnumValue(o) & wanted) == wanted;
        }

        private static ulong EnumValue(MemPtr o)
        {
            switch (Memory.LoadUInt64(TypeOf(o) - Info) >> 16)
            {
                case 1: return Memory.LoadByte(o + 8);
                case 2: return Memory.LoadUInt16(o + 8);
                case 4: return Memory.LoadUInt32(o + 8);
                default: return Memory.LoadUInt64(o + 8);
            }
        }

        internal static string EnumNumber(MemPtr o, bool hex)
        {
            ulong info = Memory.LoadUInt64(TypeOf(o) - Info), value = EnumValue(o);
            int size = (int)(info >> 16);
            if (hex)
                return value.ToString("X" + size * 2);
            bool signed = (info >> 8 & 0xFF) <= 4; /* a dtype */
            return signed ? ((long)(value << 64 - 8 * size) >> 64 - 8 * size).ToString() : value.ToString();
        }

        internal static void WrongEnum() => throw new ArgumentException("Object must be the same type as the enum.");

        /* For the methods that the transpiler adds to structs and enums */
        internal static int AddHash(int hash, long value) => hash * 31 + (int)value + (int)(value >> 32);
        internal static int AddObjectHash(int hash, object value) => hash * 31 + (value == null ? 0 : value.GetHashCode());
        internal static string SignedText(long value) => value.ToString();
        internal static string UnsignedText(ulong value) => value.ToString();

        internal static string AddFlag(ref ulong rest, string text, ulong flag, string name)
        {
            if ((rest & flag) != flag)
                return text;
            rest &= ~flag;
            return text == null ? name : name + ", " + text;
        }
    }
}
