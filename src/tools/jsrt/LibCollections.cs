// Map and Set.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>The entries of a Map or Set in the order in which they came.</summary>
    public class MapTable
    {
        public Value[] Keys = new Value[8], Values;
        public int[] Next = new int[8], Heads = new int[8]; /* chains of positions + 1 */
        public int Used;
        /* For iterators that still look at an older table: the new one, and whether it started empty. */
        public MapTable Newer;
        public bool Cleared;
    }

    public class Map : Obj
    {
        public MapTable Table;
        public uint Size;
    }

    public static unsafe partial class Rt
    {
        [SevmReinterpret] private static extern Map AsMap(ulong pointer);

        [SevmTagged] private static ulong mapAdd, setAdd;

        private static void CreateCollections()
        {
            ulong p = NewProto(ObjectProto);
            ulong c = Constructor("Map", &MapConstructor, 0, p);
            Getter_(c, Names.Species, &ReturnSelf);
            Method(c, "groupBy", &MapGroupBy, 2);
            Method(p, "clear", &MapClear, 0);
            Method(p, "delete", &MapDelete, 1);
            ulong entries = Method(p, "entries", &MapEntries, 0);
            Method(p, "forEach", &MapForEach, 1);
            Method(p, "get", &MapGet, 1);
            Method(p, "has", &MapHas, 1);
            Method(p, "keys", &MapKeys, 0);
            mapAdd = Method(p, "set", &MapSet, 2);
            Getter_(p, Names.Size, &MapSize);
            Method(p, "values", &MapValues, 0);
            Append(AsObj(p << 32), Names.Iterator, Attr.Hidden, entries);
            Tag(p, "Map");

            p = NewProto(ObjectProto);
            c = Constructor("Set", &SetConstructor, 0, p);
            Getter_(c, Names.Species, &ReturnSelf);
            setAdd = Method(p, "add", &SetAdd, 1);
            Method(p, "clear", &SetClear, 0);
            Method(p, "delete", &SetDelete, 1);
            Method(p, "entries", &SetEntries, 0);
            Method(p, "forEach", &SetForEach, 1);
            Method(p, "has", &SetHas, 1);
            Getter_(p, Names.Size, &SetSize);
            ulong values = Method(p, "values", &SetValues, 0);
            Append(AsObj(p << 32), Names.Keys, Attr.Hidden, values);
            Append(AsObj(p << 32), Names.Iterator, Attr.Hidden, values);
            Tag(p, "Set");
        }

        /* ---- Entries ------------------------------------------------------- */

        /* -0 is 0, and there is one NaN. */
        private static ulong MapKey(ulong v) =>
            v >= Undefined ? v : MathOps.DoubleOf(v) == 0 ? 0 : Double.IsNaN(MathOps.DoubleOf(v)) ? CanonicalNaN : v;

        private static uint MapHash(ulong key)
        {
            if (IsString(key))
                return HashOf(Flat(AsStr(key << 32)));
            ulong h = key * 0x9E3779B97F4A7C15;
            return (uint)(h >> 32);
        }

        private static int FindEntry(MapTable t, ulong key)
        {
            bool text = IsString(key);
            int at = t.Heads[MapHash(key) & ((uint)t.Heads.Length - 1)] - 1;
            for (; at >= 0; at = t.Next[at] - 1)
            {
                ulong k = t.Keys[at].V;
                if (k == key || (text && IsString(k) && SameText(AsStr(k << 32), AsStr(key << 32))))
                    return at;
            }
            return -1;
        }

        private static void AddEntry(MapTable t, ulong key, ulong value)
        {
            int at = t.Used++;
            t.Keys[at].V = key;
            if (t.Values != null)
                t.Values[at].V = value;
            uint h = MapHash(key) & ((uint)t.Heads.Length - 1);
            t.Next[at] = t.Heads[h];
            t.Heads[h] = at + 1;
        }

        private static MapTable NewTable(int size, bool values)
        {
            MapTable t = new MapTable();
            if (size > 8)
            {
                t.Keys = new Value[size];
                t.Next = new int[size];
                t.Heads = new int[size];
            }
            if (values)
                t.Values = new Value[size];
            return t;
        }

        private static void PutEntry(Map m, ulong key, ulong value)
        {
            key = MapKey(key);
            MapTable t = m.Table;
            int at = FindEntry(t, key);
            if (at >= 0)
            {
                if (t.Values != null)
                    t.Values[at].V = value;
                return;
            }
            if (t.Used == t.Keys.Length)
            {
                /* Without the deleted ones, and larger if few are deleted */
                MapTable old = t;
                t = NewTable((int)m.Size * 2 > old.Keys.Length ? old.Keys.Length * 2 : old.Keys.Length, old.Values != null);
                for (int i = 0; i < old.Used; i++)
                    if (old.Keys[i].V != Hole)
                        AddEntry(t, old.Keys[i].V, old.Values != null ? old.Values[i].V : 0);
                old.Newer = t;
                m.Table = t;
            }
            AddEntry(t, key, value);
            m.Size++;
        }

        private static bool DropEntry(Map m, ulong key)
        {
            MapTable t = m.Table;
            key = MapKey(key);
            int at = FindEntry(t, key);
            if (at < 0)
                return false;
            uint h = MapHash(key) & ((uint)t.Heads.Length - 1);
            if (t.Heads[h] == at + 1)
                t.Heads[h] = t.Next[at];
            else
            {
                int before = t.Heads[h] - 1;
                while (t.Next[before] != at + 1)
                    before = t.Next[before] - 1;
                t.Next[before] = t.Next[at];
            }
            t.Keys[at].V = Hole;
            if (t.Values != null)
                t.Values[at].V = Undefined;
            m.Size--;
            return true;
        }

        /// <summary>The newest table after this one, where the same entries come next.</summary>
        private static MapTable Current(MapTable t, ref uint position)
        {
            for (; t.Newer != null; t = t.Newer)
            {
                uint kept = 0;
                if (!t.Cleared)
                    for (uint i = 0; i < position; i++)
                        if (t.Keys[i].V != Hole)
                            kept++;
                position = kept;
            }
            return t;
        }

        /* ---- Creation ------------------------------------------------------ */

        private static Map NewMap(byte kind)
        {
            Map m = new Map();
            m.Table = NewTable(8, kind == Kind.Map);
            m.Kind = kind;
            return m;
        }

        private static ulong Collection(ulong f, uint argc, ulong items, byte kind)
        {
            string name = kind == Kind.Map ? "Map" : "Set";
            if ((argc & IsNew) == 0)
                return Throw(TypeError, "Constructor " + name + " requires 'new'");
            Map m = NewMap(kind);
            if (Instance(m, kind, Get(f, Names.Prototype)) == null)
                return Exception;
            ulong self = Of(m);
            if (IsNullish(items))
                return self;
            ulong add = Get(self, kind == Kind.Map ? Names.Set : Names.Add);
            if (add == Exception)
                return add;
            if (!IsCallable(add))
                return Throw(TypeError, "'" + Display(add) + "' returned for property '" + (kind == Kind.Map ? "set" : "add") + "' of object '#<" + name + ">' is not a function");
            Iteration it = Iterate(items);
            if (it == null)
                return Exception;
            while (true)
            {
                ulong v = Next(it);
                if (v == Hole)
                    return self;
                if (v == Exception)
                    return v;
                ulong r;
                if (kind == Kind.Set)
                {
                    r = v;
                    if (add == setAdd)
                        PutEntry(m, v, 0);
                    else
                        r = Call1(add, self, v);
                }
                else
                {
                    ulong key = IsObject(v) ? Get(v, Of(0)) : Throw(TypeError, "Iterator value " + Display(v) + " is not an entry object");
                    r = key == Exception ? key : Get(v, Of(1));
                    if (r != Exception && add == mapAdd)
                        PutEntry(m, key, r);
                    else if (r != Exception)
                        r = Call2(add, self, key, r);
                }
                if (r == Exception)
                {
                    CloseQuietly(it);
                    return r;
                }
            }
        }

        private static ulong MapConstructor(ulong f, ulong self, uint argc, Value[] a) => Collection(f, argc, a[0].V, Kind.Map);
        private static ulong SetConstructor(ulong f, ulong self, uint argc, Value[] a) => Collection(f, argc, a[0].V, Kind.Set);

        private static ulong MapGroupBy(ulong self, ulong items, ulong callback, ulong c)
        {
            if (!IsCallable(callback))
                return NotCallable(callback);
            Iteration it = Iterate(items);
            if (it == null)
                return Exception;
            Map m = NewMap(Kind.Map);
            m.Shape = RootOf(Get(self, Names.Prototype));
            for (uint i = 0; ; i++)
            {
                ulong v = Next(it);
                if (v == Hole)
                    return Of(m);
                if (v == Exception)
                    return v;
                ulong key = Call2(callback, Undefined, v, Of(i));
                if (key == Exception)
                {
                    CloseQuietly(it);
                    return key;
                }
                int at = FindEntry(m.Table, MapKey(key));
                if (at < 0)
                {
                    PutEntry(m, key, Of(NewArray(0, 0)));
                    at = FindEntry(m.Table, MapKey(key));
                }
                Push(AsObj(m.Table.Values[at].V << 32), v);
            }
        }

        /* ---- Methods ------------------------------------------------------- */

        /* `this`, or null after an exception. */
        private static Map ThisMap(ulong self, byte kind, string method)
        {
            if (IsObject(self) && AsObj(self << 32).Kind == kind)
                return AsMap(self << 32);
            Throw(TypeError, "Method " + (kind == Kind.Map ? "Map" : "Set") + ".prototype." + method + " called on incompatible receiver " + Display(self));
            return null;
        }

        private static ulong MapGet(ulong self, ulong key, ulong b, ulong c)
        {
            Map m = ThisMap(self, Kind.Map, "get");
            if (m == null)
                return Exception;
            int at = FindEntry(m.Table, MapKey(key));
            return at < 0 ? Undefined : m.Table.Values[at].V;
        }

        private static ulong MapSet(ulong self, ulong key, ulong value, ulong c)
        {
            Map m = ThisMap(self, Kind.Map, "set");
            if (m == null)
                return Exception;
            PutEntry(m, key, value);
            return self;
        }

        private static ulong SetAdd(ulong self, ulong key, ulong b, ulong c)
        {
            Map m = ThisMap(self, Kind.Set, "add");
            if (m == null)
                return Exception;
            PutEntry(m, key, 0);
            return self;
        }

        private static ulong HasEntry(ulong self, ulong key, byte kind)
        {
            Map m = ThisMap(self, kind, "has");
            return m == null ? Exception : Of(FindEntry(m.Table, MapKey(key)) >= 0);
        }

        private static ulong DropFrom(ulong self, ulong key, byte kind)
        {
            Map m = ThisMap(self, kind, "delete");
            return m == null ? Exception : Of(DropEntry(m, key));
        }

        private static ulong ClearAll(ulong self, byte kind)
        {
            Map m = ThisMap(self, kind, "clear");
            if (m == null)
                return Exception;
            MapTable old = m.Table;
            m.Table = old.Newer = NewTable(8, old.Values != null);
            old.Cleared = true;
            m.Size = 0;
            return Undefined;
        }

        private static ulong SizeOf(ulong self, byte kind)
        {
            Map m = ThisMap(self, kind, "size");
            return m == null ? Exception : Of(m.Size);
        }

        private static ulong ForEachIn(ulong self, ulong f, ulong target, byte kind)
        {
            Map m = ThisMap(self, kind, "forEach");
            if (m == null)
                return Exception;
            if (!IsCallable(f))
                return NotCallable(f);
            Cursor at = new Cursor();
            at.Table = m.Table;
            while (true)
            {
                MapTable t = at.Table = Current(at.Table, ref at.Position);
                uint i = at.Position;
                while (i < (uint)t.Used && t.Keys[i].V == Hole)
                    i++;
                if (i >= (uint)t.Used)
                    return Undefined;
                at.Position = i + 1;
                ulong key = t.Keys[i].V;
                if (Call3(f, target, t.Values != null ? t.Values[i].V : key, key, self) == Exception)
                    return Exception;
            }
        }

        private static ulong MapCursor(ulong self, byte kind, byte what)
        {
            Map m = ThisMap(self, kind, "entries");
            if (m == null)
                return Exception;
            ulong c = NewCursor(self, what);
            AsCursor(c << 32).Table = m.Table;
            return c;
        }

        private static ulong MapHas(ulong self, ulong key, ulong b, ulong c) => HasEntry(self, key, Kind.Map);
        private static ulong SetHas(ulong self, ulong key, ulong b, ulong c) => HasEntry(self, key, Kind.Set);
        private static ulong MapDelete(ulong self, ulong key, ulong b, ulong c) => DropFrom(self, key, Kind.Map);
        private static ulong SetDelete(ulong self, ulong key, ulong b, ulong c) => DropFrom(self, key, Kind.Set);
        private static ulong MapClear(ulong self, ulong a, ulong b, ulong c) => ClearAll(self, Kind.Map);
        private static ulong SetClear(ulong self, ulong a, ulong b, ulong c) => ClearAll(self, Kind.Set);
        private static ulong MapSize(ulong self, ulong a, ulong b, ulong c) => SizeOf(self, Kind.Map);
        private static ulong SetSize(ulong self, ulong a, ulong b, ulong c) => SizeOf(self, Kind.Set);
        private static ulong MapForEach(ulong self, ulong f, ulong target, ulong c) => ForEachIn(self, f, target, Kind.Map);
        private static ulong SetForEach(ulong self, ulong f, ulong target, ulong c) => ForEachIn(self, f, target, Kind.Set);
        private static ulong MapKeys(ulong self, ulong a, ulong b, ulong c) => MapCursor(self, Kind.Map, Cursor.MapKeys);
        private static ulong MapValues(ulong self, ulong a, ulong b, ulong c) => MapCursor(self, Kind.Map, Cursor.MapValues);
        private static ulong MapEntries(ulong self, ulong a, ulong b, ulong c) => MapCursor(self, Kind.Map, Cursor.MapEntries);
        private static ulong SetValues(ulong self, ulong a, ulong b, ulong c) => MapCursor(self, Kind.Set, Cursor.SetValues);
        private static ulong SetEntries(ulong self, ulong a, ulong b, ulong c) => MapCursor(self, Kind.Set, Cursor.SetEntries);
    }
}
