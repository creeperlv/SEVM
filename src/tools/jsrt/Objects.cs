// Objects and their properties. A key is a number for the index of an element, else an atom or a symbol.
using System;
using sevmciltcore;

namespace Js
{
    /* Compiled code uses the offsets of the first fields, see Layout in sevmjsc. */
    public class Obj
    {
        public Shape Shape;
        public Value[] Slots;   /* values of the names in the shape */
        public Value[] Items;   /* elements; those that do not exist are holes */
        public MemPtr Code;     /* of functions */
        public uint Length;     /* of arrays */
        public byte Kind;
        public byte Flags;
    }

    public static class Kind
    {
        public const byte Plain = 0, Array = 1, Function = 2, Error = 3, Boolean = 4, Number = 5, String = 6, Symbol = 7,
            Arguments = 8, Map = 9, Set = 10, Iterator = 11, Generator = 12, Promise = 13, Namespace = 14, AsyncGenerator = 15, Buffer = 16;
    }

    public static class Flag
    {
        /* IndexNames: some elements are in the shape, because they are far away or have attributes. */
        public const byte Fixed = 1, IndexNames = 2, FrozenItems = 4, SealedItems = 8, IsProto = 16, Lazy = 32, FixedLength = 64;
    }

    /// <summary>In the slot of a property with a getter or setter.</summary>
    public class Accessor
    {
        [SevmTagged] public ulong Get = Rt.Undefined;
        [SevmTagged] public ulong Set = Rt.Undefined;
        /// <summary>Of an export in a namespace: where its variable is.</summary>
        public MemPtr Cell;
        [SevmTagged] public ulong CellName;
    }

    /// <summary>A Boolean, Number, String or Symbol object.</summary>
    public class Boxed : Obj { [SevmTagged] public ulong Primitive; }

    /// <summary>What Object.defineProperty gets.</summary>
    public class Descriptor
    {
        [SevmTagged] public ulong Value = Rt.Undefined;
        [SevmTagged] public ulong Get = Rt.Undefined;
        [SevmTagged] public ulong Set = Rt.Undefined;
        public int Attributes;
        public int Given; /* which attributes are given */
        public bool HasValue, HasGet, HasSet;
    }

    public class List
    {
        public Value[] Data = new Value[8];
        public int Count;

        public void Add(ulong v)
        {
            if (Count == Data.Length)
            {
                Value[] more = new Value[Count * 2];
                Memory.Copy(Memory.DataOf(Data), Memory.DataOf(more), (ulong)Count * 8);
                Data = more;
            }
            Data[Count++].V = v;
        }

        public ulong this[int i] => Data[i].V;
    }

    public static partial class Rt
    {
        [SevmReinterpret] private static extern ulong Bits(Accessor a);
        [SevmReinterpret] private static extern ulong Bits(Shape s);
        [SevmReinterpret] private static extern Accessor AsAccessor(ulong pointer);
        [SevmReinterpret] private static extern Shape AsShape(ulong pointer);
        [SevmReinterpret] public static extern Boxed AsBoxed(ulong pointer);

        /* ---- Creation ------------------------------------------------------ */

        /// <summary>Changes whenever a property of an object that is the prototype of others comes, goes or gets other
        /// attributes. Caches of inherited properties are valid only as long as it stays.</summary>
        [SevmExport("js_epoch", Direct = true)] public static uint Epoch = 1;

        private static Shape nullRoot;

        /// <summary>The shape of an object without properties.</summary>
        public static Shape RootOf(ulong proto)
        {
            if (!IsObject(proto))
                return nullRoot;
            Obj p = AsObj(proto << 32);
            int at = p.Shape.Find(Names.Root);
            if (at >= 0)
                return AsShape(p.Slots[at].V << 32);
            Shape s = new Shape(proto);
            Append(p, Names.Root, Attr.Private, (ulong)BlockTag << 48 | Bits(s) >> 32);
            p.Flags |= Flag.IsProto;
            return s;
        }

        public static Obj NewObject()
        {
            Obj o = new Obj();
            o.Shape = objectRoot;
            return o;
        }

        public static Obj NewObject(ulong proto, byte kind)
        {
            Obj o = new Obj();
            o.Shape = RootOf(proto);
            o.Kind = kind;
            return o;
        }

        private static Shape objectRoot, arrayRoot;
        private static readonly Value[] holes = new Value[128];

        public static void FillHoles(Value[] a, uint from, uint to)
        {
            MemPtr data = Memory.DataOf(a);
            while (from < to)
            {
                uint n = Math.Min(to - from, 128);
                Memory.Copy(Memory.DataOf(holes), data + from * 8L, n * 8UL);
                from += n;
            }
        }

        /// <summary>An array with this length, and space for this many elements. All are holes.</summary>
        public static Obj NewArray(uint length, uint space)
        {
            Obj o = new Obj();
            o.Shape = arrayRoot;
            o.Kind = Kind.Array;
            o.Length = length;
            if (space > 0)
            {
                Value[] items = new Value[space];
                FillHoles(items, 0, space);
                o.Items = items;
            }
            return o;
        }

        public static Obj ArrayOf(Value[] values, uint start, uint count)
        {
            Obj o = new Obj();
            o.Shape = arrayRoot;
            o.Kind = Kind.Array;
            o.Length = count;
            if (count > 0)
            {
                Value[] items = new Value[count];
                Memory.Copy(Memory.DataOf(values) + start * 8L, Memory.DataOf(items), count * 8UL);
                o.Items = items;
            }
            return o;
        }

        public static ulong ArrayOf(List l) => Of(ArrayOf(l.Data, 0, (uint)l.Count));

        public static void Push(Obj array, ulong value)
        {
            uint n = array.Length;
            if (array.Items == null || n >= (uint)array.Items.Length)
                GrowItems(array, n + 1);
            array.Items[n].V = value;
            array.Length = n + 1;
        }

        private static void GrowItems(Obj o, uint wanted)
        {
            uint old = o.Items == null ? 0 : (uint)o.Items.Length;
            uint size = Math.Max(wanted, old + (old >> 1) + 4);
            Value[] items = new Value[size];
            if (old > 0)
                Memory.Copy(Memory.DataOf(o.Items), Memory.DataOf(items), old * 8UL);
            FillHoles(items, old, size);
            o.Items = items;
        }

        /* ---- Keys ---------------------------------------------------------- */

        /// <summary>A value as a key: a number, an atom or a symbol. Can throw.</summary>
        public static ulong ToKey(ulong v)
        {
            if (IsNumber(v))
            {
                double d = MathOps.DoubleOf(v);
                uint i = (uint)d;
                if (i == d && i != 0xFFFFFFFF)
                    return MathOps.BitsOf((double)i); /* also for -0 */
                return Of(Intern(AsStr(NumberToString(d) << 32)));
            }
            uint tag = (uint)(v >> 48);
            if (tag == StringTag)
            {
                Str s = Intern(AsStr(v << 32));
                return s.IsIndex ? Of(s.Index) : Of(s);
            }
            if (tag == SymbolTag)
                return v;
            v = ToPrimitive(v, HintString);
            if (v == Exception || IsSymbol(v))
                return v;
            return ToKey(ToStringOf(v));
        }

        /// <summary>The name that a key has in a shape.</summary>
        private static ulong NameOf(ulong key) => IsNumber(key) ? IndexName((uint)MathOps.DoubleOf(key)) : key;

        private static ulong IndexName(uint i) => Of(Intern(AsStr(NumberToString(i) << 32)));

        /// <summary>A key as the value that programs see.</summary>
        public static ulong KeyToValue(ulong key) => IsNumber(key) ? NumberToString(MathOps.DoubleOf(key)) : key;

        /* ---- Names in shapes ----------------------------------------------- */

        private static int FindName(Obj o, ulong name)
        {
            if ((o.Flags & Flag.Lazy) != 0 && (name == Names.Prototype || name == Names.Name || name == Names.Length))
                Complete(AsFn(Bits(o)));
            Shape s = o.Shape;
            return s.Table == null ? -1 : s.Table.Find(name, s.Count);
        }

        private static int AttributesAt(Obj o, int at) => o.Shape.Table.Attributes[at];

        private static void Append(Obj o, ulong name, int attributes, ulong value)
        {
            if ((o.Flags & (Flag.Lazy | Flag.IsProto)) != 0)
            {
                if ((o.Flags & Flag.Lazy) != 0)
                    Complete(AsFn(Bits(o)));
                Epoch++;
            }
            int at = o.Shape.Count;
            Shape next = o.Shape.With(name, attributes);
            Value[] slots = o.Slots;
            if (slots == null || at >= slots.Length)
            {
                Value[] more = new Value[at < 4 ? 4 : at * 2];
                Shape root = o.Shape.Root ?? o.Shape;
                root.Space = Math.Max(root.Space, more.Length);
                if (at > 0)
                    Memory.Copy(Memory.DataOf(slots), Memory.DataOf(more), (ulong)at * 8);
                o.Slots = slots = more;
            }
            slots[at].V = value;
            o.Shape = next;
        }

        private static void Change(Obj o, int at, int attributes)
        {
            if (AttributesAt(o, at) == attributes)
                return;
            o.Shape = o.Shape.Own();
            o.Shape.Table.Attributes[at] = (byte)attributes;
            if ((o.Flags & Flag.IsProto) != 0)
                Epoch++;
        }

        private static void Remove(Obj o, int at)
        {
            Shape s = o.Shape = o.Shape.Own();
            if ((o.Flags & Flag.IsProto) != 0)
                Epoch++;
            s.Table.Keys[at].V = Hole;
            o.Slots[at].V = Undefined;
            if (++s.Removed < 8 || s.Removed * 2 < s.Count)
                return;
            Table t = new Table();
            for (int i = 0; i < s.Count; i++)
            {
                ulong key = s.Table.Keys[i].V;
                if (key == Hole)
                    continue;
                o.Slots[t.Used].V = o.Slots[i].V;
                t.Append(key, s.Table.Attributes[i]);
            }
            s.Table = t;
            s.Count = t.Used;
            s.Removed = 0;
        }

        /* ---- Reading ------------------------------------------------------- */

        /// <summary>The object that has the properties of a value that is not one. Null for undefined and null.</summary>
        private static Obj PrototypeOfPrimitive(ulong v)
        {
            uint tag = (uint)(v >> 48);
            ulong p = v < Undefined ? NumberProto : tag == StringTag ? StringProto : tag == SymbolTag ? SymbolProto
                : v == True || v == False ? BooleanProto : Undefined;
            return p == Undefined ? null : AsObj(p << 32);
        }

        /// <summary>A property of any value. Can throw.</summary>
        public static ulong Get(ulong target, ulong key) => GetFor(target, key, target);

        /// <summary>The same, where a getter gets another `this`.</summary>
        public static ulong GetFor(ulong target, ulong key, ulong receiver)
        {
            Obj o;
            if (IsObject(target))
                o = AsObj(target << 32);
            else
            {
                if (IsString(target))
                {
                    Str s = AsStr(target << 32);
                    if (key == Names.Length)
                        return Of(s.Length);
                    if (IsNumber(key) && MathOps.DoubleOf(key) < s.Length)
                        return Single(UnitAt(Flat(s), (uint)MathOps.DoubleOf(key)));
                }
                o = PrototypeOfPrimitive(target);
                if (o == null)
                    return Throw(TypeError, "Cannot read properties of " + Display(target) + " (reading '" + Display(key) + "')");
            }
            if (IsNumber(key))
                return GetItem(o, (uint)MathOps.DoubleOf(key), receiver);
            while (true)
            {
                int at = FindName(o, key);
                if (at >= 0)
                    return Read(o.Slots[at].V, receiver);
                if (key == Names.Length)
                {
                    if (o.Kind == Kind.Array)
                        return Of(o.Length);
                    if (o.Kind == Kind.String)
                        return Of(AsStr(AsBoxed(Bits(o)).Primitive << 32).Length);
                }
                ulong p = o.Shape.Proto;
                if (p == Null)
                    return Undefined;
                o = AsObj(p << 32);
            }
        }

        private static ulong Read(ulong slot, ulong receiver)
        {
            if (slot >> 48 != BlockTag)
                return slot;
            Accessor a = AsAccessor(slot << 32);
            if (!Memory.IsNull(a.Cell))
            {
                ulong v = Memory.LoadUInt64(a.Cell);
                return v == Uninit ? Error(ErrorUninitialised, a.CellName) : v;
            }
            ulong getter = a.Get;
            return getter == Undefined ? Undefined : Call(getter, receiver);
        }

        private static ulong GetItem(Obj o, uint i, ulong receiver)
        {
            while (true)
            {
                Value[] items = o.Items;
                if (items != null && i < (uint)items.Length)
                {
                    ulong v = items[i].V;
                    if (v != Hole)
                        return v;
                }
                if ((o.Flags & Flag.IndexNames) != 0)
                {
                    int at = FindName(o, IndexName(i));
                    if (at >= 0)
                        return Read(o.Slots[at].V, receiver);
                }
                if (o.Kind == Kind.String)
                {
                    Str s = AsStr(AsBoxed(Bits(o)).Primitive << 32);
                    if (i < s.Length)
                        return Single(UnitAt(Flat(s), i));
                }
                ulong p = o.Shape.Proto;
                if (p == Null)
                    return Undefined;
                o = AsObj(p << 32);
            }
        }

        /* Result of GetOwn. */
        [SevmTagged] private static ulong ownValue;
        private static int ownAttributes;

        /// <summary>Looks for a property of the object itself. Its value, or its accessor, and its attributes are in the fields above.</summary>
        public static bool GetOwn(Obj o, ulong key)
        {
            ulong name = key;
            if (IsNumber(key))
            {
                uint i = (uint)MathOps.DoubleOf(key);
                if (o.Items != null && i < (uint)o.Items.Length && o.Items[i].V != Hole)
                {
                    ownValue = o.Items[i].V;
                    ownAttributes = (o.Flags & Flag.FrozenItems) != 0 ? Attr.Enumerable
                        : (o.Flags & Flag.SealedItems) != 0 ? Attr.Enumerable | Attr.Writable : Attr.All;
                    return true;
                }
                if (o.Kind == Kind.String && i < AsStr(AsBoxed(Bits(o)).Primitive << 32).Length)
                {
                    ownValue = Single(UnitAt(Flat(AsStr(AsBoxed(Bits(o)).Primitive << 32)), i));
                    ownAttributes = Attr.Enumerable;
                    return true;
                }
                if ((o.Flags & Flag.IndexNames) == 0)
                    return false;
                name = IndexName(i);
            }
            int at = FindName(o, name);
            if (at >= 0)
            {
                ownValue = o.Slots[at].V;
                ownAttributes = AttributesAt(o, at);
                return true;
            }
            if (key == Names.Length && (o.Kind == Kind.Array || o.Kind == Kind.String))
            {
                ownValue = Get(Of(o), key);
                ownAttributes = o.Kind == Kind.Array && (o.Flags & Flag.FixedLength) == 0 ? Attr.Writable : 0;
                return true;
            }
            return false;
        }

        public static bool Has(Obj o, ulong key)
        {
            while (true)
            {
                if (GetOwn(o, key))
                    return true;
                ulong p = o.Shape.Proto;
                if (p == Null)
                    return false;
                o = AsObj(p << 32);
            }
        }

        /* ---- Writing ------------------------------------------------------- */

        private static ulong ReadOnly(ulong target, ulong key) =>
            Throw(TypeError, "Cannot assign to read only property '" + Display(key) + "' of object '" + DisplayObject(target) + "'");

        /// <summary>Writes a property as an assignment in strict mode does. Gives the exception mark or undefined.</summary>
        public static ulong Set(ulong target, ulong key, ulong value)
        {
            if (!IsObject(target))
                return SetOnPrimitive(target, key, value);
            Obj o = AsObj(target << 32);
            if (IsNumber(key))
                return SetItem(o, (uint)MathOps.DoubleOf(key), value);
            int at = FindName(o, key);
            if (at >= 0)
            {
                int attributes = AttributesAt(o, at);
                if ((attributes & Attr.Writable) == 0)
                    return SetSpecial(target, key, o, at, attributes, value);
                o.Slots[at].V = value;
                return Undefined;
            }
            if (key == Names.Length && o.Kind == Kind.Array)
                return SetLength(o, value);
            Obj p = o;
            while (p.Shape.Proto != Null)
            {
                p = AsObj(p.Shape.Proto << 32);
                at = FindName(p, key);
                if (at < 0)
                    continue;
                int attributes = AttributesAt(p, at);
                if ((attributes & Attr.Writable) == 0)
                    return SetSpecial(target, key, p, at, attributes, value);
                break;
            }
            if ((o.Flags & Flag.Fixed) != 0)
                return Throw(TypeError, "Cannot add property " + Display(key) + ", object is not extensible");
            Append(o, key, Attr.All, value);
            return Undefined;
        }

        private static ulong SetOnPrimitive(ulong target, ulong key, ulong value)
        {
            Obj p = PrototypeOfPrimitive(target);
            if (p == null)
                return Throw(TypeError, "Cannot set properties of " + Display(target) + " (setting '" + Display(key) + "')");
            for (; ; p = AsObj(p.Shape.Proto << 32))
            {
                if (GetOwn(p, key) && (ownAttributes & Attr.Accessor) != 0 && AsAccessor(ownValue << 32).Set != Undefined)
                    return Call1(AsAccessor(ownValue << 32).Set, target, value) == Exception ? Exception : Undefined;
                if (p.Shape.Proto == Null)
                    break;
            }
            return Throw(TypeError, "Cannot create property '" + Display(key) + "' on " + ToText(AsStr(TypeOf(target) << 32)) + " '" + Display(target) + "'");
        }

        /* A setter, or no permission to write. */
        private static ulong SetSpecial(ulong target, ulong key, Obj owner, int at, int attributes, ulong value)
        {
            if ((attributes & Attr.Accessor) == 0 || owner.Kind == Kind.Namespace)
                return ReadOnly(target, key);
            ulong setter = AsAccessor(owner.Slots[at].V << 32).Set;
            if (setter == Undefined)
                return Throw(TypeError, "Cannot set property " + Display(key) + " of " + DisplayObject(target) + " which has only a getter");
            return Call1(setter, target, value) == Exception ? Exception : Undefined;
        }

        /* No elements in the prototypes of arrays, which could have setters. */
        private static bool HasPlainPrototypes() =>
            ((AsObj(ArrayProto << 32).Flags | AsObj(ObjectProto << 32).Flags) & Flag.IndexNames) == 0 && AsObj(ArrayProto << 32).Shape.Proto == ObjectProto;

        private static ulong SetItem(Obj o, uint i, ulong value)
        {
            Value[] items = o.Items;
            if (items != null && i < (uint)items.Length && items[i].V != Hole)
            {
                if ((o.Flags & Flag.FrozenItems) != 0)
                    return ReadOnly(Of(o), Of(i));
                items[i].V = value;
                return Undefined;
            }
            if (o.Shape == arrayRoot && (o.Flags & Flag.IndexNames) == 0 && HasPlainPrototypes())
                return AddItem(o, i, value);
            for (Obj p = o; ; p = AsObj(p.Shape.Proto << 32))
            {
                if ((p.Flags & Flag.IndexNames) != 0)
                {
                    int at = FindName(p, IndexName(i));
                    if (at >= 0)
                    {
                        int attributes = AttributesAt(p, at);
                        if ((attributes & Attr.Writable) == 0)
                            return SetSpecial(Of(o), Of(i), p, at, attributes, value);
                        if (p.Length == o.Length && Bits(p) == Bits(o))
                        {
                            o.Slots[at].V = value;
                            return Undefined;
                        }
                        break;
                    }
                }
                if (p.Kind == Kind.String && i < AsStr(AsBoxed(Bits(p)).Primitive << 32).Length)
                    return ReadOnly(Of(o), Of(i));
                if (p.Shape.Proto == Null)
                    break;
            }
            return AddItem(o, i, value);
        }

        private static ulong AddItem(Obj o, uint i, ulong value)
        {
            if ((o.Flags & (Flag.Fixed | Flag.FixedLength)) != 0 && ((o.Flags & Flag.Fixed) != 0 || i >= o.Length))
                return Throw(TypeError, "Cannot add property " + Display(Of(i)) + ", object is not extensible");
            uint size = o.Items == null ? 0 : (uint)o.Items.Length;
            if (i >= size)
            {
                if (i > size * 2 + 1024)
                {
                    /* Far away: no space for everything in between. */
                    Append(o, IndexName(i), Attr.All, value);
                    o.Flags |= Flag.IndexNames;
                    if (o.Kind == Kind.Array && i >= o.Length)
                        o.Length = i + 1;
                    return Undefined;
                }
                GrowItems(o, i + 1);
            }
            o.Items[i].V = value;
            if (i >= o.Length && o.Kind == Kind.Array)
                o.Length = i + 1;
            if ((o.Flags & Flag.IsProto) != 0)
                Epoch++;
            return Undefined;
        }

        public static ulong SetLength(Obj array, ulong value)
        {
            double d = ToNumber(value);
            if (Pending != Undefined)
                return Exception;
            uint n = (uint)d;
            if (n != d)
                return Throw(RangeError, "Invalid array length");
            if (n == array.Length)
                return Undefined;
            if ((array.Flags & (Flag.FixedLength | Flag.FrozenItems)) != 0)
                return ReadOnly(Of(array), Names.Length);
            if (n < array.Length)
            {
                if ((array.Flags & Flag.IndexNames) != 0)
                    for (int k = array.Shape.Count - 1; k >= 0; k = Math.Min(k, array.Shape.Count) - 1)
                    {
                        ulong key = array.Shape.Table.Keys[k].V;
                        if (IsString(key) && AsStr(key << 32).IsIndex && AsStr(key << 32).Index >= n)
                        {
                            if ((AttributesAt(array, k) & Attr.Configurable) == 0)
                                return Throw(TypeError, "Cannot delete property '" + Display(key) + "' of " + DisplayObject(Of(array)));
                            Remove(array, k);
                        }
                    }
                uint size = array.Items == null ? 0 : (uint)array.Items.Length;
                if (n < size)
                {
                    if ((array.Flags & Flag.SealedItems) != 0)
                        return Throw(TypeError, "Cannot delete property '" + Display(Of(array.Length - 1)) + "' of " + DisplayObject(Of(array)));
                    FillHoles(array.Items, n, size);
                }
            }
            array.Length = n;
            return Undefined;
        }

        /// <summary>Creates or replaces a property with normal attributes, as object and array literals do.</summary>
        public static void Define(Obj o, ulong key, ulong value) => Define(o, key, value, Attr.All);

        public static void Define(Obj o, ulong key, ulong value, int attributes)
        {
            if (IsNumber(key))
            {
                uint i = (uint)MathOps.DoubleOf(key);
                uint size = o.Items == null ? 0 : (uint)o.Items.Length;
                if (attributes == Attr.All && (o.Flags & Flag.IndexNames) == 0 && i <= size * 2 + 1024)
                {
                    if (i >= size)
                        GrowItems(o, i + 1);
                    o.Items[i].V = value;
                    if (o.Kind == Kind.Array && i >= o.Length)
                        o.Length = i + 1;
                    if ((o.Flags & Flag.IsProto) != 0)
                        Epoch++;
                    return;
                }
                if (i < size)
                    o.Items[i].V = Hole;
                if (o.Kind == Kind.Array && i >= o.Length)
                    o.Length = i + 1;
                key = IndexName(i);
                o.Flags |= Flag.IndexNames;
            }
            int at = FindName(o, key);
            if (at < 0)
            {
                Append(o, key, attributes, value);
                return;
            }
            o.Slots[at].V = value;
            Change(o, at, attributes);
        }

        /// <summary>Adds a getter or setter, and keeps the other one.</summary>
        public static void DefineAccessor(Obj o, ulong key, ulong function, bool setter, int attributes)
        {
            Accessor a = new Accessor();
            if (GetOwn(o, key) && (ownAttributes & Attr.Accessor) != 0)
            {
                a.Get = AsAccessor(ownValue << 32).Get;
                a.Set = AsAccessor(ownValue << 32).Set;
            }
            if (setter)
                a.Set = function;
            else
                a.Get = function;
            Define(o, key, (ulong)BlockTag << 48 | Bits(a) >> 32, attributes & ~Attr.Writable | Attr.Accessor);
        }

        private static ulong CannotRedefine(ulong key) => Throw(TypeError, "Cannot redefine property: " + Display(key));

        /// <summary>Object.defineProperty. Gives the exception mark or undefined.</summary>
        public static ulong DefineOwn(Obj o, ulong key, Descriptor d)
        {
            bool accessor = d.HasGet || d.HasSet;
            bool exists = GetOwn(o, key);
            int old = ownAttributes;
            ulong oldValue = ownValue;
            if (!exists)
            {
                if ((o.Flags & Flag.Fixed) != 0 || ((o.Flags & Flag.FixedLength) != 0 && IsNumber(key) && MathOps.DoubleOf(key) >= o.Length))
                    return Throw(TypeError, "Cannot define property " + Display(key) + ", object is not extensible");
                old = 0;
            }
            int attributes = old & ~d.Given | d.Attributes;
            if (exists && (old & Attr.Configurable) == 0)
            {
                bool wasAccessor = (old & Attr.Accessor) != 0;
                if ((attributes & (Attr.Configurable | Attr.Enumerable)) != (old & (Attr.Configurable | Attr.Enumerable))
                    || (wasAccessor && (d.HasValue || (d.Given & Attr.Writable) != 0)) || (!wasAccessor && accessor))
                    return CannotRedefine(key);
                if (wasAccessor)
                {
                    if ((d.HasGet && d.Get != AsAccessor(oldValue << 32).Get) || (d.HasSet && d.Set != AsAccessor(oldValue << 32).Set))
                        return CannotRedefine(key);
                }
                else if ((old & Attr.Writable) == 0 && ((attributes & Attr.Writable) != 0 || (d.HasValue && !SameValue(d.Value, oldValue))))
                    return CannotRedefine(key);
            }
            if (key == Names.Length && o.Kind == Kind.Array)
            {
                if (d.HasValue && SetLength(o, d.Value) == Exception)
                    return Exception;
                if ((attributes & Attr.Writable) == 0)
                    o.Flags |= Flag.FixedLength;
                return Undefined;
            }
            if (accessor)
            {
                Accessor a = new Accessor();
                if (exists && (old & Attr.Accessor) != 0)
                {
                    a.Get = AsAccessor(oldValue << 32).Get;
                    a.Set = AsAccessor(oldValue << 32).Set;
                }
                if (d.HasGet)
                    a.Get = d.Get;
                if (d.HasSet)
                    a.Set = d.Set;
                Define(o, key, (ulong)BlockTag << 48 | Bits(a) >> 32, attributes & ~Attr.Writable | Attr.Accessor);
                return Undefined;
            }
            if (d.HasValue || (d.Given & Attr.Writable) != 0)
            {
                if ((old & Attr.Accessor) != 0)
                {
                    attributes = attributes & ~(Attr.Accessor | Attr.Writable) | d.Attributes & Attr.Writable;
                    oldValue = Undefined;
                }
            }
            ulong value = d.HasValue ? d.Value : exists ? oldValue : Undefined;
            if (IsNumber(key) && exists && attributes == old && (o.Flags & (Flag.FrozenItems | Flag.SealedItems)) != 0)
            {
                uint i = (uint)MathOps.DoubleOf(key);
                if (o.Items != null && i < (uint)o.Items.Length && o.Items[i].V != Hole)
                {
                    o.Items[i].V = value; /* stays where it is */
                    return Undefined;
                }
            }
            Define(o, key, value, attributes);
            return Undefined;
        }

        /// <summary>`delete`. True, or the exception mark.</summary>
        public static ulong Delete(ulong target, ulong key)
        {
            if (!IsObject(target))
                return IsNullish(target) ? Throw(TypeError, "Cannot convert undefined or null to object") : True;
            Obj o = AsObj(target << 32);
            if (!GetOwn(o, key))
                return True;
            if ((ownAttributes & Attr.Configurable) == 0)
                return Throw(TypeError, "Cannot delete property '" + Display(key) + "' of " + DisplayObject(target));
            if (IsNumber(key))
            {
                uint i = (uint)MathOps.DoubleOf(key);
                if (o.Items != null && i < (uint)o.Items.Length && o.Items[i].V != Hole)
                {
                    o.Items[i].V = Hole;
                    if ((o.Flags & Flag.IsProto) != 0)
                        Epoch++;
                    return True;
                }
            }
            Remove(o, FindName(o, NameOf(key)));
            return True;
        }

        /* ---- Whole objects ------------------------------------------------- */

        public const int KeyStrings = 1, KeySymbols = 2, KeyHidden = 4;

        /// <summary>The names of the properties in the order of the language: indices, strings, symbols.</summary>
        public static List OwnKeys(Obj o, int what)
        {
            if ((o.Flags & Flag.Lazy) != 0)
                Complete(AsFn(Bits(o)));
            List result = new List();
            Shape s = o.Shape;
            if ((what & KeyStrings) != 0)
            {
                if (o.Kind == Kind.String)
                    for (uint i = 0; i < AsStr(AsBoxed(Bits(o)).Primitive << 32).Length; i++)
                        result.Add(Of(i));
                if (o.Items != null)
                    for (int i = 0; i < o.Items.Length; i++)
                        if (o.Items[i].V != Hole)
                            result.Add(Of(i));
                if ((o.Flags & Flag.IndexNames) != 0)
                {
                    for (int i = 0; i < s.Count; i++)
                    {
                        ulong key = s.Table.Keys[i].V;
                        if (!IsString(key) || !AsStr(key << 32).IsIndex || ((s.Table.Attributes[i] & Attr.Enumerable) == 0 && (what & KeyHidden) == 0))
                            continue;
                        /* Into its place */
                        double index = AsStr(key << 32).Index;
                        int at = result.Count;
                        result.Add(0);
                        for (; at > 0 && MathOps.DoubleOf(result[at - 1]) > index; at--)
                            result.Data[at].V = result.Data[at - 1].V;
                        result.Data[at].V = Of(index);
                    }
                }
                if ((what & KeyHidden) != 0 && (o.Kind == Kind.Array || o.Kind == Kind.String))
                    result.Add(Names.Length);
            }
            for (int pass = 1; pass <= 2; pass++)
            {
                if ((what & pass) == 0)
                    continue;
                for (int i = 0; i < s.Count; i++)
                {
                    ulong key = s.Table.Keys[i].V;
                    int attributes = s.Table.Attributes[i];
                    if (key == Hole || (attributes & Attr.Private) != 0 || ((attributes & Attr.Enumerable) == 0 && (what & KeyHidden) == 0))
                        continue;
                    if (pass == 1 ? !IsString(key) || AsStr(key << 32).IsIndex : !IsSymbol(key))
                        continue;
                    result.Add(key);
                }
            }
            return result;
        }

        public static ulong SetPrototype(Obj o, ulong proto)
        {
            Shape s = o.Shape;
            if (s.Proto == proto)
                return Undefined;
            if ((o.Flags & Flag.Fixed) != 0)
                return Throw(TypeError, "#<Object> is not extensible");
            for (ulong p = proto; p != Null; p = AsObj(p << 32).Shape.Proto)
                if (p == Of(o))
                    return Throw(TypeError, "Cyclic __proto__ value");
            if ((o.Flags & Flag.Lazy) != 0)
                Complete(AsFn(Bits(o)));
            s = o.Shape;
            Shape root = RootOf(proto);
            if (s.Owned)
            {
                Shape copy = new Shape(proto);
                copy.Owned = true;
                copy.Table = s.Table;
                copy.Count = s.Count;
                copy.Removed = s.Removed;
                root = copy;
            }
            else
                for (int i = 0; i < s.Count; i++)
                    root = root.With(s.Table.Keys[i].V, s.Table.Attributes[i]);
            o.Shape = root;
            if ((o.Flags & Flag.IsProto) != 0)
                Epoch++;
            return Undefined;
        }

        /// <summary>Object.freeze, or Object.seal.</summary>
        public static void Freeze(Obj o, bool values)
        {
            if ((o.Flags & Flag.Lazy) != 0)
                Complete(AsFn(Bits(o)));
            o.Flags |= Flag.Fixed;
            o.Flags |= values ? (byte)(Flag.FrozenItems | Flag.SealedItems | Flag.FixedLength) : Flag.SealedItems;
            for (int i = 0; i < o.Shape.Count; i++)
            {
                int a = AttributesAt(o, i);
                if (o.Shape.Table.Keys[i].V != Hole && (a & Attr.Private) == 0)
                    Change(o, i, a & ~(values ? Attr.Configurable | Attr.Writable : Attr.Configurable));
            }
        }

        public static bool IsFrozen(Obj o, bool values)
        {
            if ((o.Flags & Flag.Lazy) != 0)
                Complete(AsFn(Bits(o)));
            if ((o.Flags & Flag.Fixed) == 0)
                return false;
            List keys = OwnKeys(o, KeyStrings | KeySymbols | KeyHidden);
            for (int i = 0; i < keys.Count; i++)
                if (GetOwn(o, keys[i]) && (ownAttributes & (values ? Attr.Configurable | Attr.Writable : Attr.Configurable)) != 0)
                    return false;
            return true;
        }

        /// <summary>The names for `for (… in …)`: also inherited ones, each once.</summary>
        public static ulong ForInKeys(ulong v)
        {
            List result = new List();
            if (IsNullish(v))
                return ArrayOf(result);
            Obj o = AsObj(ToObject(v) << 32);
            Obj seen = null;
            while (true)
            {
                List keys = OwnKeys(o, KeyStrings | KeyHidden);
                bool last = o.Shape.Proto == Null;
                for (int i = 0; i < keys.Count; i++)
                {
                    ulong key = keys[i];
                    if (seen != null && GetOwn(seen, key))
                        continue;
                    if (!GetOwn(o, key))
                        continue;
                    if ((ownAttributes & Attr.Enumerable) != 0)
                        result.Add(KeyToValue(key));
                    if (!last)
                    {
                        if (seen == null)
                            seen = NewObject(Null, Kind.Plain);
                        Define(seen, key, True);
                    }
                }
                if (last)
                    return ArrayOf(result);
                o = AsObj(o.Shape.Proto << 32);
            }
        }
    }
}
