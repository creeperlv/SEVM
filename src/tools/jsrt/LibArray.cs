// Array. All methods also work on other objects with a length, as the language wants it.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        [SevmTagged] private static ulong arrayConstructor;

        /* Longer arrays do not exist, and other objects are read only up to here. */
        private const uint MaxLength = 0xFFFFFFFF;

        /// <summary>The property `length` as a number from 0 to 2^53 - 1. Sets Pending after an exception.</summary>
        public static double LengthOf(ulong v)
        {
            ulong n = Get(v, Names.Length);
            if (n == Exception)
                return 0;
            double d = ToInteger(n);
            return d <= 0 ? 0 : d > 9007199254740991 ? 9007199254740991 : d;
        }

        public static uint ArrayLength(ulong v)
        {
            if (IsObject(v) && AsObj(v << 32).Kind == Kind.Array)
                return AsObj(v << 32).Length;
            double d = LengthOf(v);
            return d >= MaxLength ? MaxLength - 1 : (uint)d;
        }

        /// <summary>An element. Can be the exception mark.</summary>
        public static ulong At(ulong v, uint i)
        {
            if (IsObject(v))
            {
                Value[] items = AsObj(v << 32).Items;
                if (items != null && i < (uint)items.Length && items[i].V != Hole)
                    return items[i].V;
            }
            return Get(v, Of(i));
        }

        /// <summary>The same, but Hole if there is none.</summary>
        private static ulong AtOrHole(ulong o, uint i)
        {
            Value[] items = AsObj(o << 32).Items;
            if (items != null && i < (uint)items.Length && items[i].V != Hole)
                return items[i].V;
            return Has(AsObj(o << 32), Of(i)) ? Get(o, Of(i)) : Hole;
        }

        /// <summary>A position from an argument that can be negative, between 0 and the length.</summary>
        private static uint Position(ulong v, uint length, uint missing)
        {
            if (v == Undefined)
                return missing;
            double d = ToInteger(v);
            if (d < 0)
                d = Math.Max(d + length, 0.0);
            return d > length ? length : (uint)d;
        }

        private static bool IsPlainArray(ulong v) => IsObject(v) && AsObj(v << 32).Kind == Kind.Array && AsObj(v << 32).Shape == arrayRoot
            && (AsObj(v << 32).Flags & (Flag.IndexNames | Flag.Fixed | Flag.FixedLength | Flag.FrozenItems | Flag.IsProto)) == 0;

        /* The array for a result: subclasses give one of their own. */
        private static ulong Species(ulong self, uint length)
        {
            if (IsObject(self) && AsObj(self << 32).Kind == Kind.Array)
            {
                ulong c = Get(self, Names.Constructor);
                if (c == Exception)
                    return c;
                if (IsObject(c) && c != arrayConstructor)
                {
                    c = Get(c, Names.Species);
                    if (c == Exception)
                        return c;
                    if (c == Null)
                        c = Undefined;
                }
                if (c != Undefined && c != arrayConstructor)
                    return IsConstructor(c) ? New1(c, Of(length)) : Throw(TypeError, "object.constructor[Symbol.species] is not a constructor");
            }
            return Of(NewArray(0, 0));
        }

        private static ulong Put(ulong to, uint i, ulong v)
        {
            Obj o = AsObj(to << 32);
            if (o.Kind == Kind.Array && o.Length == i && (o.Flags & (Flag.IndexNames | Flag.Fixed | Flag.FixedLength)) == 0)
            {
                Push(o, v);
                return Undefined;
            }
            Descriptor d = new Descriptor();
            d.Value = v;
            d.HasValue = true;
            d.Given = d.Attributes = Attr.All;
            return DefineOwn(o, Of(i), d);
        }

        private static void CreateArray()
        {
            ulong c = arrayConstructor = Constructor("Array", &ArrayConstructor, 1, ArrayProto);
            Method(c, "isArray", &ArrayIsArray, 1);
            Method(c, "from", &ArrayFrom, 1);
            ManyMethod(c, "of", &ArrayOfMethod, 0);
            Getter_(c, Names.Species, &ReturnSelf);
            ulong p = ArrayProto;
            Method(p, "at", &ArrayAt, 1);
            ManyMethod(p, "concat", &ArrayConcat, 1);
            Method(p, "copyWithin", &ArrayCopyWithin, 2);
            Method(p, "entries", &ArrayEntries, 0);
            Method(p, "every", &ArrayEvery, 1);
            Method(p, "fill", &ArrayFill, 1);
            Method(p, "filter", &ArrayFilter, 1);
            Method(p, "find", &ArrayFind, 1);
            Method(p, "findIndex", &ArrayFindIndex, 1);
            Method(p, "findLast", &ArrayFindLast, 1);
            Method(p, "findLastIndex", &ArrayFindLastIndex, 1);
            Method(p, "flat", &ArrayFlat, 0);
            Method(p, "flatMap", &ArrayFlatMap, 1);
            Method(p, "forEach", &ArrayForEach, 1);
            Method(p, "includes", &ArrayIncludes, 1);
            Method(p, "indexOf", &ArrayIndexOf, 1);
            Method(p, "join", &ArrayJoin, 1);
            Method(p, "keys", &ArrayKeys, 0);
            ManyMethod(p, "lastIndexOf", &ArrayLastIndexOf, 1);
            Method(p, "map", &ArrayMap, 1);
            Method(p, "pop", &ArrayPop, 0);
            Fn push = NewMany(Atom("push"), (ulong)(delegate*<ulong, ulong, uint, Value[], ulong>)&ArrayPush, 1);
            push.Code = (MemPtr)(ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)&PushEntry;
            Append(AsObj(p << 32), Atom("push"), Attr.Hidden, Of(push));
            ManyMethod(p, "reduce", &ArrayReduce, 1);
            ManyMethod(p, "reduceRight", &ArrayReduceRight, 1);
            Method(p, "reverse", &ArrayReverse, 0);
            Method(p, "shift", &ArrayShift, 0);
            Method(p, "slice", &ArraySlice, 2);
            Method(p, "some", &ArraySome, 1);
            Method(p, "sort", &ArraySort, 1);
            ManyMethod(p, "splice", &ArraySplice, 2);
            Method(p, "toReversed", &ArrayToReversed, 0);
            Method(p, "toSorted", &ArrayToSorted, 1);
            ManyMethod(p, "toSpliced", &ArrayToSpliced, 2);
            Method(p, "toString", &ArrayToString, 0);
            ManyMethod(p, "unshift", &ArrayUnshift, 1);
            ArrayValues = Method(p, "values", &ArrayValuesMethod, 0);
            Method(p, "with", &ArrayWith, 2);
            Append(AsObj(p << 32), Names.Iterator, Attr.Hidden, ArrayValues);
        }

        private static ulong ArrayConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            if ((argc & IsNew) == 0)
                NewTarget = f;
            uint n = argc & ~IsNew;
            Obj o;
            if (n == 1 && IsNumber(a[0].V))
            {
                double d = MathOps.DoubleOf(a[0].V);
                if ((uint)d != d)
                    return Throw(RangeError, "Invalid array length");
                o = NewArray((uint)d, (uint)Math.Min(d, 1024.0));
            }
            else
                o = ArrayOf(a, 0, n);
            return Instance(o, Kind.Array, ArrayProto) == null ? Exception : Of(o);
        }

        private static ulong ArrayIsArray(ulong self, ulong v, ulong b, ulong c) => Of(IsObject(v) && AsObj(v << 32).Kind == Kind.Array);

        private static ulong ArrayOfMethod(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong to = IsConstructor(self) && self != arrayConstructor ? New1(self, Of(argc)) : Of(NewArray(0, argc));
            if (to == Exception)
                return to;
            for (uint i = 0; i < argc; i++)
                if (Put(to, i, a[i].V) == Exception)
                    return Exception;
            return Set(to, Names.Length, Of(argc)) == Exception ? Exception : to;
        }

        private static ulong ArrayFrom(ulong self, ulong items, ulong map, ulong mapThis)
        {
            if (map != Undefined && !IsCallable(map))
                return NotCallable(map);
            if (IsNullish(items))
                return Throw(TypeError, Display(items) + " is not iterable");
            ulong method = Get(items, Names.Iterator);
            if (method == Exception)
                return method;
            bool own = IsConstructor(self) && self != arrayConstructor;
            uint n = 0;
            ulong to;
            if (!IsNullish(method))
            {
                to = own ? New(self, self, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, default(MemPtr)) : Of(NewArray(0, 0));
                if (to == Exception)
                    return to;
                Iteration it = Iterate(items);
                if (it == null)
                    return Exception;
                for (; ; n++)
                {
                    ulong v = Next(it);
                    if (v == Hole)
                        break;
                    if (v == Exception)
                        return v;
                    if (map != Undefined)
                        v = Call2(map, mapThis, v, Of(n));
                    if (v == Exception || Put(to, n, v) == Exception)
                    {
                        CloseQuietly(it);
                        return Exception;
                    }
                }
                return Set(to, Names.Length, Of(n)) == Exception ? Exception : to;
            }
            items = ToObject(items);
            n = ArrayLength(items);
            if (Pending != Undefined)
                return Exception;
            to = own ? New1(self, Of(n)) : Of(NewArray(0, 0));
            if (to == Exception)
                return to;
            for (uint i = 0; i < n; i++)
            {
                ulong v = At(items, i);
                if (v != Exception && map != Undefined)
                    v = Call2(map, mapThis, v, Of(i));
                if (v == Exception || Put(to, i, v) == Exception)
                    return Exception;
            }
            return Set(to, Names.Length, Of(n)) == Exception ? Exception : to;
        }

        /* ---- One element --------------------------------------------------- */

        private static ulong ArrayAt(ulong self, ulong index, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            double i = ToInteger(index);
            if (Pending != Undefined)
                return Exception;
            if (i < 0)
                i += n;
            return i < 0 || i >= n ? Undefined : At(self, (uint)i);
        }

        /* One value for a normal array needs no array of arguments. */
        private static ulong PushEntry(ulong f, ulong self, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            if (argc != 1 || !IsPlainArray(self))
                return ManyEntry(f, self, argc, a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, more);
            Push(AsObj(self << 32), a0);
            return Of(AsObj(self << 32).Length);
        }

        private static ulong ArrayPush(ulong f, ulong self, uint argc, Value[] a)
        {
            if (IsPlainArray(self))
            {
                Obj o = AsObj(self << 32);
                for (uint i = 0; i < argc; i++)
                    Push(o, a[i].V);
                return Of(o.Length);
            }
            self = ToObject(self);
            if (self == Exception)
                return self;
            double n = LengthOf(self);
            if (Pending != Undefined)
                return Exception;
            for (uint i = 0; i < argc; i++)
            {
                ulong key = ToKey(Of(n + i));
                if (Set(self, key, a[i].V) == Exception)
                    return Exception;
            }
            n += argc;
            return Set(self, Names.Length, Of(n)) == Exception ? Exception : Of(n);
        }

        private static ulong ArrayPop(ulong self, ulong a, ulong b, ulong c)
        {
            if (IsPlainArray(self))
            {
                Obj o = AsObj(self << 32);
                if (o.Length == 0)
                    return Undefined;
                uint i = o.Length - 1;
                ulong last = At(self, i);
                if (last == Exception)
                    return last;
                if (o.Items != null && i < (uint)o.Items.Length)
                    o.Items[i].V = Hole;
                o.Length = i;
                return last;
            }
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (n == 0)
                return Set(self, Names.Length, Of(0)) == Exception ? Exception : Undefined;
            ulong v = At(self, n - 1);
            if (v == Exception || Delete(self, Of(n - 1)) == Exception || Set(self, Names.Length, Of(n - 1)) == Exception)
                return Exception;
            return v;
        }

        /* Moves `count` elements, also those that do not exist. */
        private static ulong Move(ulong o, uint from, uint to, uint count)
        {
            for (uint k = 0; k < count; k++)
            {
                uint i = from < to ? count - 1 - k : k;
                ulong v = AtOrHole(o, from + i);
                if (v == Exception || (v == Hole ? Delete(o, Of(to + i)) : Set(o, Of(to + i), v)) == Exception)
                    return Exception;
            }
            return Undefined;
        }

        /* Whether all elements are in Items, so that they can be copied as memory. */
        private static bool IsDense(ulong self)
        {
            if (!IsPlainArray(self))
                return false;
            Obj o = AsObj(self << 32);
            return o.Length == 0 || (o.Items != null && o.Length <= (uint)o.Items.Length);
        }

        private static void MoveItems(Obj o, uint from, uint to, uint count)
        {
            if (count > 0)
            {
                MemPtr data = Memory.DataOf(o.Items);
                Memory.Copy(data + from * 8L, data + to * 8L, count * 8UL);
            }
        }

        private static ulong ArrayShift(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v;
            if (IsDense(self))
            {
                Obj o = AsObj(self << 32);
                if (o.Length == 0)
                    return Undefined;
                v = At(self, 0);
                if (v == Exception)
                    return v;
                MoveItems(o, 1, 0, o.Length - 1);
                o.Items[--o.Length].V = Hole;
                return v;
            }
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (n == 0)
                return Set(self, Names.Length, Of(0)) == Exception ? Exception : Undefined;
            v = At(self, 0);
            if (v == Exception || Move(self, 1, 0, n - 1) == Exception || Delete(self, Of(n - 1)) == Exception || Set(self, Names.Length, Of(n - 1)) == Exception)
                return Exception;
            return v;
        }

        private static ulong ArrayUnshift(ulong f, ulong self, uint argc, Value[] a)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (argc > 0)
            {
                if (IsDense(self))
                {
                    Obj o = AsObj(self << 32);
                    if (o.Items == null || n + argc > (uint)o.Items.Length)
                        GrowItems(o, n + argc);
                    MoveItems(o, 0, argc, n);
                    o.Length = n + argc;
                    for (uint i = 0; i < argc; i++)
                        o.Items[i].V = a[i].V;
                    return Of(o.Length);
                }
                if (Move(self, 0, argc, n) == Exception)
                    return Exception;
                for (uint i = 0; i < argc; i++)
                    if (Set(self, Of(i), a[i].V) == Exception)
                        return Exception;
            }
            return Set(self, Names.Length, Of(n + argc)) == Exception ? Exception : Of(n + argc);
        }

        private static ulong ArrayWith(ulong self, ulong index, ulong value, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            double i = ToInteger(index);
            if (Pending != Undefined)
                return Exception;
            if (i < 0)
                i += n;
            if (i < 0 || i >= n)
                return Throw(RangeError, "Invalid index : " + Display(Of(ToInteger(index))));
            ulong copy = CopyOf(self, n);
            if (copy != Exception)
                AsObj(copy << 32).Items[(uint)i].V = value;
            return copy;
        }

        /* A new array with all elements, where missing ones are undefined. */
        private static ulong CopyOf(ulong self, uint n)
        {
            Obj o = NewArray(0, n);
            for (uint i = 0; i < n; i++)
            {
                ulong v = At(self, i);
                if (v == Exception)
                    return v;
                Push(o, v);
            }
            return Of(o);
        }

        /* ---- Search -------------------------------------------------------- */

        private static ulong ArrayIndexOf(ulong self, ulong what, ulong from, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), start = Position(from, n, 0);
            if (Pending != Undefined)
                return Exception;
            for (uint i = start; i < n; i++)
            {
                ulong v = AtOrHole(self, i);
                if (v == Exception)
                    return v;
                if (v != Hole && StrictEquals(v, what))
                    return Of(i);
            }
            return Of(-1);
        }

        private static ulong ArrayLastIndexOf(ulong f, ulong self, uint argc, Value[] a)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            double from = argc > 1 ? ToInteger(a[1].V) : n - 1.0;
            if (Pending != Undefined)
                return Exception;
            if (from < 0)
                from += argc > 1 ? n : 0;
            for (double i = Math.Min(from, n - 1.0); i >= 0; i--)
            {
                ulong v = AtOrHole(self, (uint)i);
                if (v == Exception)
                    return v;
                if (v != Hole && StrictEquals(v, a[0].V))
                    return Of(i);
            }
            return Of(-1);
        }

        private static ulong ArrayIncludes(ulong self, ulong what, ulong from, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), start = Position(from, n, 0);
            if (Pending != Undefined)
                return Exception;
            for (uint i = start; i < n; i++)
            {
                ulong v = At(self, i);
                if (v == Exception)
                    return v;
                if (StrictEquals(v, what) || (IsNumber(v) && IsNumber(what) && SameValue(v, what)))
                    return True;
            }
            return False;
        }

        private static ulong Find(ulong self, ulong f, ulong target, bool last, bool index)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (!IsCallable(f))
                return NotCallable(f);
            for (uint k = 0; k < n; k++)
            {
                uint i = last ? n - 1 - k : k;
                ulong v = At(self, i);
                ulong r = v == Exception ? v : Call3(f, target, v, Of(i), self);
                if (r == Exception)
                    return r;
                if (Truthy(r))
                    return index ? Of(i) : v;
            }
            return index ? Of(-1) : Undefined;
        }

        private static ulong ArrayFind(ulong self, ulong f, ulong target, ulong c) => Find(self, f, target, false, false);
        private static ulong ArrayFindIndex(ulong self, ulong f, ulong target, ulong c) => Find(self, f, target, false, true);
        private static ulong ArrayFindLast(ulong self, ulong f, ulong target, ulong c) => Find(self, f, target, true, false);
        private static ulong ArrayFindLastIndex(ulong self, ulong f, ulong target, ulong c) => Find(self, f, target, true, true);

        /* ---- Callbacks ----------------------------------------------------- */

        private const int ForEach = 0, Some = 1, Every = 2, MapAll = 3, Filter = 4;

        private static ulong Visit(ulong self, ulong f, ulong target, int what)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (!IsCallable(f))
                return NotCallable(f);
            ulong result = Undefined;
            uint count = 0;
            if (what >= MapAll)
            {
                result = Species(self, what == MapAll ? n : 0);
                if (result == Exception)
                    return result;
            }
            for (uint i = 0; i < n; i++)
            {
                ulong v = AtOrHole(self, i);
                if (v == Hole)
                    continue;
                ulong r = v == Exception ? v : Call3(f, target, v, Of(i), self);
                if (r == Exception)
                    return r;
                if (what == Some && Truthy(r))
                    return True;
                if (what == Every && !Truthy(r))
                    return False;
                if ((what == MapAll && Put(result, i, r) == Exception) || (what == Filter && Truthy(r) && Put(result, count++, v) == Exception))
                    return Exception;
            }
            if (what == MapAll && AsObj(result << 32).Kind == Kind.Array && AsObj(result << 32).Length < n)
                AsObj(result << 32).Length = n; /* holes at the end */
            return what == Some ? False : what == Every ? True : result;
        }

        private static ulong ArrayForEach(ulong self, ulong f, ulong target, ulong c) => Visit(self, f, target, ForEach);
        private static ulong ArraySome(ulong self, ulong f, ulong target, ulong c) => Visit(self, f, target, Some);
        private static ulong ArrayEvery(ulong self, ulong f, ulong target, ulong c) => Visit(self, f, target, Every);
        private static ulong ArrayMap(ulong self, ulong f, ulong target, ulong c) => Visit(self, f, target, MapAll);
        private static ulong ArrayFilter(ulong self, ulong f, ulong target, ulong c) => Visit(self, f, target, Filter);

        private static ulong Reduce(ulong self, uint argc, Value[] a, bool right)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            if (!IsCallable(a[0].V))
                return NotCallable(a[0].V);
            ulong r = argc > 1 ? a[1].V : Hole;
            for (uint k = 0; k < n; k++)
            {
                uint i = right ? n - 1 - k : k;
                ulong v = AtOrHole(self, i);
                if (v == Hole)
                    continue;
                if (v != Exception)
                    v = r == Hole ? v : CallMany4(a[0].V, r, v, Of(i), self);
                if (v == Exception)
                    return v;
                r = v;
            }
            return r == Hole ? Throw(TypeError, "Reduce of empty array with no initial value") : r;
        }

        private static ulong CallMany4(ulong f, ulong a, ulong b, ulong c, ulong d) =>
            ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong>)(ulong)AsObj(f << 32).Code)(f, Undefined, 4, a, b, c, d);

        private static ulong ArrayReduce(ulong f, ulong self, uint argc, Value[] a) => Reduce(self, argc, a, false);
        private static ulong ArrayReduceRight(ulong f, ulong self, uint argc, Value[] a) => Reduce(self, argc, a, true);

        /* ---- Parts --------------------------------------------------------- */

        private static ulong ArraySlice(ulong self, ulong from, ulong to, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), start = Position(from, n, 0), end = Position(to, n, n);
            if (Pending != Undefined)
                return Exception;
            uint count = end > start ? end - start : 0;
            if (IsDense(self) && AsObj(self << 32).Length == n)
                return Of(ArrayOf(AsObj(self << 32).Items, start, count));
            ulong result = Species(self, count);
            for (uint i = 0; i < count && result != Exception; i++)
            {
                ulong v = AtOrHole(self, start + i);
                if (v == Exception || (v != Hole && Put(result, i, v) == Exception))
                    return Exception;
            }
            return result == Exception || Set(result, Names.Length, Of(count)) == Exception ? Exception : result;
        }

        private static ulong ArrayConcat(ulong f, ulong self, uint argc, Value[] a)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            ulong result = Species(self, 0);
            if (result == Exception)
                return result;
            uint n = 0;
            for (int k = -1; k < (int)argc; k++)
            {
                ulong e = k < 0 ? self : a[k].V;
                bool spread = false;
                if (IsObject(e))
                {
                    ulong wanted = Get(e, Names.Spreadable);
                    if (wanted == Exception)
                        return wanted;
                    spread = wanted == Undefined ? AsObj(e << 32).Kind == Kind.Array : Truthy(wanted);
                }
                if (!spread)
                {
                    if (Put(result, n++, e) == Exception)
                        return Exception;
                    continue;
                }
                uint count = ArrayLength(e);
                for (uint i = 0; i < count; i++)
                {
                    ulong v = AtOrHole(e, i);
                    if (v == Exception || (v != Hole && Put(result, n + i, v) == Exception))
                        return Exception;
                }
                n += count;
            }
            return Set(result, Names.Length, Of(n)) == Exception ? Exception : result;
        }

        private static ulong ArraySplice(ulong f, ulong self, uint argc, Value[] a)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), start = Position(a[0].V, n, 0);
            double wanted = argc == 0 ? 0 : argc == 1 ? n - start : ToInteger(a[1].V);
            if (Pending != Undefined)
                return Exception;
            uint count = (uint)Math.Min(Math.Max(wanted, 0.0), (double)(n - start)), added = argc > 2 ? argc - 2 : 0;
            ulong removed = Species(self, count);
            if (removed == Exception)
                return removed;
            uint rest = n - start - count;
            for (uint i = 0; i < count; i++)
            {
                ulong v = AtOrHole(self, start + i);
                if (v == Exception || (v != Hole && Put(removed, i, v) == Exception))
                    return Exception;
            }
            if (Set(removed, Names.Length, Of(count)) == Exception)
                return Exception;
            Obj o = AsObj(self << 32);
            if (IsDense(self) && o.Length == n)
            {
                uint size = n - count + added;
                if (o.Items == null || size > (uint)o.Items.Length)
                    GrowItems(o, size);
                MoveItems(o, start + count, start + added, rest);
                if (size < n)
                    FillHoles(o.Items, size, n);
                o.Length = size;
                for (uint i = 0; i < added; i++)
                    o.Items[start + i].V = a[i + 2].V;
                return removed;
            }
            if (added != count && Move(self, start + count, start + added, rest) == Exception)
                return Exception;
            for (uint i = n; i > n - count + added; i--)
                if (Delete(self, Of(i - 1)) == Exception)
                    return Exception;
            for (uint i = 0; i < added; i++)
                if (Set(self, Of(start + i), a[i + 2].V) == Exception)
                    return Exception;
            return Set(self, Names.Length, Of(n - count + added)) == Exception ? Exception : removed;
        }

        private static ulong ArrayToSpliced(ulong f, ulong self, uint argc, Value[] a)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            ulong copy = Pending != Undefined ? Exception : CopyOf(self, n);
            return copy == Exception || ArraySplice(f, copy, argc, a) == Exception ? Exception : copy;
        }

        private static ulong ArrayFill(ulong self, ulong value, ulong from, ulong to)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), start = Position(from, n, 0), end = Position(to, n, n);
            if (Pending != Undefined)
                return Exception;
            Obj o = AsObj(self << 32);
            if (IsPlainArray(self) && HasPlainPrototypes() && o.Items != null && end <= (uint)o.Items.Length && end <= o.Length)
            {
                for (uint i = start; i < end; i++)
                    o.Items[i].V = value;
                return self;
            }
            for (uint i = start; i < end; i++)
                if (Set(self, Of(i), value) == Exception)
                    return Exception;
            return self;
        }

        private static ulong ArrayCopyWithin(ulong self, ulong target, ulong from, ulong to)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self), at = Position(target, n, 0), start = Position(from, n, 0), end = Position(to, n, n);
            if (Pending != Undefined)
                return Exception;
            uint count = end > start ? Math.Min(end - start, n - at) : 0;
            return Move(self, start, at, count) == Exception ? Exception : self;
        }

        private static ulong Flatten(ulong to, ulong from, double depth, ulong map, ulong target)
        {
            uint n = ArrayLength(from);
            for (uint i = 0; i < n; i++)
            {
                ulong v = AtOrHole(from, i);
                if (v == Hole)
                    continue;
                if (v != Exception && map != Undefined)
                    v = Call3(map, target, v, Of(i), from);
                if (v == Exception)
                    return v;
                if (depth > 0 && IsObject(v) && AsObj(v << 32).Kind == Kind.Array)
                    v = Flatten(to, v, depth - 1, Undefined, Undefined);
                else
                    v = Put(to, AsObj(to << 32).Length, v);
                if (v == Exception)
                    return v;
            }
            return Undefined;
        }

        private static ulong ArrayFlat(ulong self, ulong depth, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            double d = depth == Undefined ? 1 : ToInteger(depth);
            if (Pending != Undefined)
                return Exception;
            ulong to = Species(self, 0);
            return to == Exception || Flatten(to, self, d, Undefined, Undefined) == Exception ? Exception : to;
        }

        private static ulong ArrayFlatMap(ulong self, ulong f, ulong target, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            if (!IsCallable(f))
                return Throw(TypeError, "flatMap mapper function is not callable");
            ulong to = Species(self, 0);
            return to == Exception || Flatten(to, self, 1, f, target) == Exception ? Exception : to;
        }

        private static ulong ArrayReverse(ulong self, ulong a, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            for (uint i = 0; i < n / 2; i++)
            {
                ulong v = AtOrHole(self, i), w = v == Exception ? v : AtOrHole(self, n - 1 - i);
                if (w == Exception
                    || (w == Hole ? Delete(self, Of(i)) : Set(self, Of(i), w)) == Exception
                    || (v == Hole ? Delete(self, Of(n - 1 - i)) : Set(self, Of(n - 1 - i), v)) == Exception)
                    return Exception;
            }
            return self;
        }

        private static ulong ArrayToReversed(ulong self, ulong a, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            ulong copy = Pending != Undefined ? Exception : CopyOf(self, n);
            return copy == Exception ? copy : ArrayReverse(copy, a, b, c);
        }

        /* ---- Text ---------------------------------------------------------- */

        private static List joining = new List();

        private static ulong ArrayJoin(ulong self, ulong separator, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            ulong s = separator == Undefined ? Of(",") : ToStringOf(separator);
            if (s == Exception)
                return s;
            /* An array inside of itself gives an empty string. */
            for (int i = 0; i < joining.Count; i++)
                if (joining[i] == self)
                    return Empty;
            joining.Add(self);
            Builder text = new Builder();
            bool failed = false;
            for (uint i = 0; i < n && !failed; i++)
            {
                if (i > 0)
                    text.Add(AsStr(s << 32));
                ulong v = At(self, i);
                if (v != Exception && !IsNullish(v))
                    v = ToStringOf(v);
                failed = v == Exception;
                if (IsString(v))
                    text.Add(AsStr(v << 32));
            }
            joining.Count--;
            return failed ? Exception : text.Finish();
        }

        private static ulong ArrayToString(ulong self, ulong a, ulong b, ulong c)
        {
            self = ToObject(self);
            if (self == Exception)
                return self;
            ulong f = Get(self, Names.Join);
            return f == Exception ? f : IsCallable(f) ? Call(f, self) : ObjectToString(self, a, b, c);
        }

        /* ---- Order --------------------------------------------------------- */

        /// <summary>Negative, 0 or positive. Sets Pending after an exception.</summary>
        private static double Order(ulong a, ulong b, ulong f)
        {
            if (f == Undefined)
                return Compare(AsStr(a << 32), AsStr(b << 32));
            ulong r = Call2(f, Undefined, a, b);
            if (r == Exception)
                return 0;
            double d = ToNumber(r);
            return Double.IsNaN(d) ? 0 : d;
        }

        /* Merge sort, which keeps the order of equal elements. Without a function, `keys` has the texts. */
        private static bool Sort(Value[] v, Value[] keys, uint n, ulong f)
        {
            Value[] w = new Value[n], otherKeys = keys == null ? null : new Value[n];
            for (uint width = 1; width < n; width *= 2)
            {
                for (uint at = 0; at < n; at += width * 2)
                {
                    uint i = at, middle = Math.Min(at + width, n), j = middle, end = Math.Min(at + width * 2, n);
                    for (uint k = at; k < end; k++)
                    {
                        bool left = i < middle && (j >= end
                            || Order(keys == null ? v[i].V : keys[i].V, keys == null ? v[j].V : keys[j].V, f) <= 0);
                        if (Pending != Undefined)
                            return false;
                        uint from = left ? i++ : j++;
                        w[k].V = v[from].V;
                        if (keys != null)
                            otherKeys[k].V = keys[from].V;
                    }
                }
                Value[] t = v;
                v = w;
                w = t;
                t = keys;
                keys = otherKeys;
                otherKeys = t;
            }
            sorted = v;
            return true;
        }

        private static Value[] sorted;

        /* The elements in order, those that are undefined at the end. Null after an exception. */
        private static Value[] SortedItems(ulong self, uint n, ulong f, bool holes, out uint count)
        {
            Value[] v = new Value[n];
            uint undefined = 0;
            count = 0;
            for (uint i = 0; i < n; i++)
            {
                ulong e = holes ? AtOrHole(self, i) : At(self, i);
                if (e == Exception)
                    return null;
                if (e == Undefined)
                    undefined++;
                else if (e != Hole)
                    v[count++].V = e;
            }
            Value[] keys = null;
            if (f == Undefined)
            {
                keys = new Value[count];
                for (uint i = 0; i < count; i++)
                {
                    ulong s = ToStringOf(v[i].V);
                    if (s == Exception)
                        return null;
                    keys[i].V = Of(Flat(AsStr(s << 32)));
                }
            }
            if (!Sort(v, keys, count, f))
                return null;
            v = sorted;
            sorted = null;
            if (undefined > 0)
            {
                Value[] all = new Value[count + undefined];
                Memory.Copy(Memory.DataOf(v), Memory.DataOf(all), count * 8UL);
                for (; undefined > 0; undefined--)
                    all[count++].V = Undefined;
                v = all;
            }
            return v;
        }

        private static ulong CheckOrder(ulong f) =>
            f == Undefined || IsCallable(f) ? Undefined : Throw(TypeError, "The comparison function must be either a function or undefined");

        private static ulong ArraySort(ulong self, ulong f, ulong b, ulong c)
        {
            if (CheckOrder(f) == Exception)
                return Exception;
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            uint count;
            Value[] v = SortedItems(self, n, f, true, out count);
            if (v == null)
                return Exception;
            for (uint i = 0; i < count; i++)
                if (Set(self, Of(i), v[i].V) == Exception)
                    return Exception;
            for (uint i = count; i < n; i++)
                if (Delete(self, Of(i)) == Exception)
                    return Exception;
            return self;
        }

        private static ulong ArrayToSorted(ulong self, ulong f, ulong b, ulong c)
        {
            if (CheckOrder(f) == Exception)
                return Exception;
            self = ToObject(self);
            if (self == Exception)
                return self;
            uint n = ArrayLength(self);
            if (Pending != Undefined)
                return Exception;
            uint count;
            Value[] v = SortedItems(self, n, f, false, out count);
            return v == null ? Exception : Of(ArrayOf(v, 0, count));
        }

        /* ---- Iterators ----------------------------------------------------- */

        private static ulong ArrayCursor(ulong self, byte what)
        {
            self = ToObject(self);
            return self == Exception ? self : NewCursor(self, what);
        }

        private static ulong ArrayValuesMethod(ulong self, ulong a, ulong b, ulong c) => ArrayCursor(self, Cursor.ArrayValues);
        private static ulong ArrayKeys(ulong self, ulong a, ulong b, ulong c) => ArrayCursor(self, Cursor.ArrayKeys);
        private static ulong ArrayEntries(ulong self, ulong a, ulong b, ulong c) => ArrayCursor(self, Cursor.ArrayEntries);
    }
}
