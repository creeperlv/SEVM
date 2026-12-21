// Shapes: the list of property names that objects share if they were built in the same way.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>Attributes of a property.</summary>
    public static class Attr
    {
        public const int Writable = 1, Enumerable = 2, Configurable = 4;
        /// <summary>The slot has an Accessor.</summary>
        public const int Accessor = 8;
        /// <summary>A private name of a class, or a secret of the runtime. Nothing lists it.</summary>
        public const int Private = 16;
        public const int All = 7, Hidden = Writable | Configurable;
    }

    /// <summary>Names of properties. Shapes that follow each other share one table, and each uses the first `Count` names.</summary>
    public class Table
    {
        public Value[] Keys = new Value[4];
        public byte[] Attributes = new byte[4];
        public int[] Index; /* hash table of positions + 1, for more than 8 names */
        public int Used;

        private static uint Hash(ulong key) => (uint)key * 2654435769 >> 7;

        public int Find(ulong key, int count)
        {
            MemPtr keys = Memory.DataOf(Keys);
            if (Index == null)
            {
                for (int i = 0; i < count; i++)
                    if (Memory.LoadUInt64(keys + i * 8L) == key)
                        return i;
                return -1;
            }
            int[] index = Index;
            uint mask = (uint)index.Length - 1;
            for (uint h = Hash(key) & mask; ; h = (h + 1) & mask)
            {
                int at = index[h] - 1;
                if (at < 0)
                    return -1;
                if (Memory.LoadUInt64(keys + at * 8L) == key)
                    return at < count ? at : -1;
            }
        }

        private void Enter(int at)
        {
            uint mask = (uint)Index.Length - 1, h = Hash(Keys[at].V) & mask;
            while (Index[h] != 0)
                h = (h + 1) & mask;
            Index[h] = at + 1;
        }

        public void Append(ulong key, int attributes)
        {
            int at = Used;
            if (at == Keys.Length)
            {
                Value[] keys = new Value[at * 2];
                byte[] more = new byte[at * 2];
                Memory.Copy(Memory.DataOf(Keys), Memory.DataOf(keys), (ulong)at * 8);
                Memory.Copy(Memory.DataOf(Attributes), Memory.DataOf(more), (ulong)at);
                Keys = keys;
                Attributes = more;
            }
            Keys[at].V = key;
            Attributes[at] = (byte)attributes;
            Used = at + 1;
            if (at < 8)
                return;
            if (Index != null && Used * 2 <= Index.Length)
            {
                Enter(at);
                return;
            }
            Index = new int[Index == null ? 32 : Index.Length * 2];
            for (int i = 0; i < Used; i++)
                Enter(i);
        }
    }

    public class Shape
    {
        [SevmTagged] public ulong Proto;
        public Table Table;
        public int Count;
        /// <summary>Belongs to one object, and changes with it. Never in a cache.</summary>
        public bool Owned;
        public int Removed;
        /* How it follows from the previous shape, and what follows from it */
        [SevmTagged] public ulong LastKey;
        public int LastAttributes;
        public Shape Child, Sibling;
        public int Children;
        /* The shape without names. It knows how many slots its objects needed so far. */
        public Shape Root;
        public int Space;

        private const int MaxShared = 64;

        public Shape(ulong proto) { Proto = proto; }

        public int Find(ulong key) => Table == null ? -1 : Table.Find(key, Count);

        /// <summary>The same names in a shape for one object.</summary>
        public Shape Own()
        {
            if (Owned)
                return this;
            Shape s = new Shape(Proto);
            s.Owned = true;
            s.Table = CopyTable();
            s.Count = Count;
            s.Removed = Removed;
            return s;
        }

        private Table CopyTable()
        {
            Table t = new Table();
            for (int i = 0; i < Count; i++)
                t.Append(Table.Keys[i].V, Table.Attributes[i]);
            return t;
        }

        /// <summary>The shape with one more name.</summary>
        public Shape With(ulong key, int attributes)
        {
            if (!Owned)
            {
                for (Shape c = Child; c != null; c = c.Sibling)
                    if (c.LastKey == key && c.LastAttributes == attributes)
                        return c;
                if (Count < MaxShared && Children < MaxShared)
                {
                    Shape s = new Shape(Proto);
                    s.Table = Table != null && Table.Used == Count ? Table : CopyTable();
                    s.Table.Append(key, attributes);
                    s.Count = Count + 1;
                    s.Root = Root ?? this;
                    s.LastKey = key;
                    s.LastAttributes = attributes;
                    s.Sibling = Child;
                    Child = s;
                    Children++;
                    return s;
                }
            }
            Shape own = Own();
            own.Table.Append(key, attributes);
            own.Count++;
            return own;
        }
    }
}
