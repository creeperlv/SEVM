// Caches of compiled code: each place that uses a property by name remembers where it was the last time.
//
// A cache is in the static data of the compiled module. Shapes are in it twice: as their address, to compare them, and as
// a value, which keeps them. Without that, a new shape could get the address of an old one. A shape that belongs to one
// object is never in a cache, because it changes.
//
// What a cache tells about the prototypes is valid only as long as Epoch stays.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        private static ulong BlockOf(Shape s) => (ulong)BlockTag << 48 | Bits(s) >> 32;

        /* Where a slot is, from the start of the array. */
        private static ulong SlotOffset(int at) => (ulong)at * 8 + 4;

        /* Functions create these properties when they are used first. */
        private static bool IsLate(ulong atom) => atom == Names.Prototype || atom == Names.Name || atom == Names.Length;

        /* Words of a cache for reading:
         *   0 shape, 1 the same as a value, 2 offset of the slot        a property of the object itself
         *   3 shape, 4 the same as a value, 5 epoch, 6 address of the slot        an inherited one. For strings, the shape is their tag */
        /// <summary>The property `atom`, and a cache for the next time.</summary>
        [SevmExport("js_get_cached", Direct = true)]
        public static ulong GetCached(ulong target, ulong atom, MemPtr cache)
        {
            Obj o;
            bool isString = IsString(target);
            if (IsObject(target))
            {
                o = AsObj(target << 32);
                int own = FindName(o, atom);
                if (own >= 0)
                {
                    ulong v = o.Slots[own].V;
                    if (v >> 48 == BlockTag)
                        return Read(v, target);
                    if (!o.Shape.Owned)
                    {
                        Memory.Store(cache, Bits(o.Shape));
                        Memory.Store(cache + 8, BlockOf(o.Shape));
                        Memory.Store(cache + 16, SlotOffset(own));
                    }
                    return v;
                }
            }
            else if (isString)
                o = AsObj(StringProto << 32);
            else
                return Get(target, atom);
            Shape s = o.Shape;
            if (IsLate(atom) || (s.Owned && !isString))
                return Get(target, atom);
            Obj p = o;
            if (!isString)
            {
                if (s.Proto == Null)
                    return Undefined;
                p = AsObj(s.Proto << 32);
            }
            while (true)
            {
                int at = FindName(p, atom);
                if (at >= 0)
                {
                    ulong v = p.Slots[at].V;
                    if (v >> 48 == BlockTag)
                        return Read(v, target);
                    Memory.Store(cache + 24, isString ? StringTag : Bits(s));
                    Memory.Store(cache + 32, isString ? 0 : BlockOf(s));
                    Memory.Store(cache + 40, (ulong)Epoch);
                    Memory.Store(cache + 48, Bits(Memory.DataOf(p.Slots) + at * 8L));
                    return v;
                }
                if (p.Shape.Proto == Null)
                    return Undefined;
                p = AsObj(p.Shape.Proto << 32);
            }
        }

        /* Words of a cache for writing:
         *   0 shape, 1 the same as a value, 2 offset of the slot        a property that exists
         *   3 shape, 4 the same as a value, 5 the shape after it, 6 the same as a value, 7 epoch, 8 number of the slot, 9 its offset        a new one */
        /// <summary>Writes the property `atom`, and a cache for the next time.</summary>
        [SevmExport("js_set_cached", Direct = true)]
        public static ulong SetCached(ulong target, ulong atom, ulong value, MemPtr cache)
        {
            if (!IsObject(target) || IsLate(atom))
                return Set(target, atom, value);
            Obj o = AsObj(target << 32);
            Shape s = o.Shape;
            int at = FindName(o, atom);
            if (s.Owned || (at < 0 && o.Flags != 0))
                return Set(target, atom, value);
            if (at >= 0)
            {
                if ((AttributesAt(o, at) & Attr.Writable) == 0)
                    return Set(target, atom, value);
                Memory.Store(cache, Bits(s));
                Memory.Store(cache + 8, BlockOf(s));
                Memory.Store(cache + 16, SlotOffset(at));
                o.Slots[at].V = value;
                return Undefined;
            }
            for (ulong p = s.Proto; p != Null; p = AsObj(p << 32).Shape.Proto)
                if (FindName(AsObj(p << 32), atom) >= 0)
                    return Set(target, atom, value); /* perhaps a setter */
            Append(o, atom, Attr.All, value);
            if (!o.Shape.Owned)
            {
                Memory.Store(cache + 24, Bits(s));
                Memory.Store(cache + 32, BlockOf(s));
                Memory.Store(cache + 40, Bits(o.Shape));
                Memory.Store(cache + 48, BlockOf(o.Shape));
                Memory.Store(cache + 56, (ulong)Epoch);
                Memory.Store(cache + 64, (ulong)s.Count);
                Memory.Store(cache + 72, SlotOffset(s.Count));
            }
            return Undefined;
        }

        /* Words: 0 epoch, 1 address of the slot. The global object counts as a prototype, so that new names change the epoch. */
        [SevmExport("js_global_cached", Direct = true)]
        public static ulong GetGlobalCached(ulong atom, MemPtr cache)
        {
            Obj g = AsObj(Global << 32);
            int at = FindName(g, atom);
            if (at < 0 || g.Slots[at].V >> 48 == BlockTag)
                return GetGlobal(atom);
            Memory.Store(cache, (ulong)Epoch);
            Memory.Store(cache + 8, Bits(Memory.DataOf(g.Slots) + at * 8L));
            return g.Slots[at].V;
        }

        /// <summary>For object literals: the shape with one more name, as a value. 0 is the one without names. Only the
        /// literal knows the result, so it can be used again even if the shape before has too many followers. Cannot throw.</summary>
        [SevmExport("js_literal_shape", Direct = true)]
        public static ulong LiteralShape(ulong shape, ulong atom)
        {
            Shape s = (shape == 0 ? objectRoot : AsShape(shape << 32)).With(atom, Attr.All);
            s.Owned = false;
            return BlockOf(s);
        }

        /// <summary>An object with this shape, whose properties the compiled code writes next. Cannot throw.</summary>
        [SevmExport("js_literal", Direct = true)]
        public static ulong NewLiteral(ulong shape, int count)
        {
            Obj o = new Obj();
            o.Shape = AsShape(shape << 32);
            o.Slots = new Value[count];
            return Of(o);
        }
    }
}
