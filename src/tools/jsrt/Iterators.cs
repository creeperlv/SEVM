// Iteration, and generators.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>What a loop knows about its iterator. Compiled code has it as a value with the tag of a block.</summary>
    public class Iteration
    {
        [SevmTagged] public ulong Iterator;
        [SevmTagged] public ulong NextMethod;
        /// <summary>One of this runtime, where a result needs no object.</summary>
        public Cursor Cursor;
        public Gen Generator;
        /* Of for…in */
        public Obj Array;
        [SevmTagged] public ulong Source;
        public uint Index;
        /// <summary>The iterator has ended or failed, so it must not be closed.</summary>
        public bool Done;
    }

    /// <summary>An iterator of the library.</summary>
    public class Cursor : Obj
    {
        public const byte ArrayValues = 0, ArrayKeys = 1, ArrayEntries = 2, StringParts = 3, MapKeys = 4, MapValues = 5, MapEntries = 6, SetValues = 7, SetEntries = 8;

        [SevmTagged] public ulong Target;
        public MapTable Table;  /* of a Map or Set */
        public uint Position;
        public byte What;
    }

    /// <summary>A generator.</summary>
    public class Gen : Obj
    {
        public const int Start = 0, Waiting = 1, Running = 2, Done = 3;

        public MemPtr Resume;   /* ulong Resume(MemPtr state, int mode, ulong value) */
        public MemPtr State;    /* its variables while it waits. The second word tells why it returned */
        public int Status;
        /* Only of asynchronous ones: the calls that wait for their turn */
        public Request First, Last;
    }

    public class Request
    {
        public int Mode;
        [SevmTagged] public ulong Value;
        [SevmTagged] public ulong Promise;
        public Request Next;
    }

    public static unsafe partial class Rt
    {
        [SevmReinterpret] private static extern ulong Bits(Iteration i);
        [SevmReinterpret] private static extern Iteration AsIteration(ulong pointer);
        [SevmReinterpret] private static extern Cursor AsCursor(ulong pointer);
        [SevmReinterpret] private static extern Gen AsGen(ulong pointer);
        private static ulong OfBlock(Iteration i) => (ulong)BlockTag << 48 | Bits(i) >> 32;

        /* How a generator goes on */
        public const int ModeNext = 0, ModeThrow = 1, ModeReturn = 2;
        /* Why it returned */
        public const int KindYield = 0, KindAwait = 1, KindReturn = 2, KindResult = 3;

        /* ---- Loops --------------------------------------------------------- */

        private static readonly Value[] cursorNext = new Value[9];
        [SevmTagged] private static ulong generatorNext;

        /// <summary>Starts an iteration. Null after an exception.</summary>
        public static Iteration Iterate(ulong v)
        {
            ulong method = IsNullish(v) ? Undefined : Get(v, Names.Iterator);
            if (method == Exception)
                return null;
            if (!IsCallable(method))
            {
                Throw(TypeError, DisplayValue(v) + " is not iterable");
                return null;
            }
            ulong iterator = Call(method, v);
            if (iterator == Exception)
                return null;
            return IterationOf(iterator);
        }

        /// <summary>A value in messages, where strings have quotes.</summary>
        private static string DisplayValue(ulong v) => IsString(v) ? "\"" + Display(v) + "\"" : IsObject(v) && !IsCallable(v) ? "object is not iterable (cannot read property Symbol(Symbol.iterator))" : TypeText(v);

        private static string TypeText(ulong v) => IsNullish(v) ? Display(v) : ToText(AsStr(TypeOf(v) << 32)) + " " + Display(v);

        private static Iteration IterationOf(ulong iterator)
        {
            if (!IsObject(iterator))
            {
                Throw(TypeError, "Result of the Symbol.iterator method is not an object");
                return null;
            }
            Iteration it = new Iteration();
            it.Iterator = iterator;
            it.NextMethod = Get(iterator, Names.Next);
            if (it.NextMethod == Exception)
                return null;
            Obj o = AsObj(iterator << 32);
            if (o.Kind == Kind.Iterator && it.NextMethod == cursorNext[AsCursor(iterator << 32).What].V)
                it.Cursor = AsCursor(iterator << 32);
            else if (o.Kind == Kind.Generator && it.NextMethod == generatorNext)
                it.Generator = AsGen(iterator << 32);
            return it;
        }

        [SevmExport("js_iterate", Direct = true)]
        public static ulong IterateValue(ulong v)
        {
            Iteration it = Iterate(v);
            return it == null ? Exception : OfBlock(it);
        }

        /// <summary>The next value. Hole at the end, or the exception mark.</summary>
        [SevmExport("js_next", Direct = true)]
        public static ulong NextValue(ulong iteration)
        {
            Iteration it = AsIteration(iteration << 32);
            Cursor c = it.Cursor;
            if (c != null && c.What == Cursor.ArrayValues && c.Target != Undefined)
            {
                /* An element of an array that exists */
                Obj o = AsObj(c.Target << 32);
                uint i = c.Position;
                if (o.Kind == Kind.Array && i < o.Length && o.Items != null && i < (uint)o.Items.Length)
                {
                    ulong v = o.Items[i].V;
                    if (v != Hole)
                    {
                        c.Position = i + 1;
                        return v;
                    }
                }
            }
            return Next(it);
        }

        public static ulong Next(Iteration it)
        {
            if (it.Array != null)
                return NextName(it);
            ulong v;
            if (it.Cursor != null)
                v = Step(it.Cursor);
            else if (it.Generator != null)
            {
                v = Resume(it.Generator, ModeNext, Undefined);
                if (v != Exception && resumeKind == KindReturn)
                    v = Hole;
                else if (v != Exception && resumeKind == KindResult)
                    v = Get(v, Names.Value);
            }
            else
            {
                v = IsCallable(it.NextMethod) ? Call(it.NextMethod, it.Iterator) : Throw(TypeError, Display(it.NextMethod) + " is not a function");
                v = v == Exception ? v : ValueOfResult(v);
            }
            if (v == Hole || v == Exception)
                it.Done = true;
            return v;
        }

        /// <summary>The value of what `next` returned. Hole if it says that this is the end.</summary>
        private static ulong ValueOfResult(ulong r)
        {
            if (!IsObject(r))
                return Throw(TypeError, "Iterator result " + Display(r) + " is not an object");
            ulong done = Get(r, Names.Done);
            if (done == Exception)
                return done;
            return Truthy(done) ? Hole : Get(r, Names.Value);
        }

        /* for…in leaves out names that were deleted meanwhile. */
        private static ulong NextName(Iteration it)
        {
            while (it.Index < it.Array.Length)
            {
                ulong name = it.Array.Items[it.Index++].V;
                ulong key = ToKey(name);
                if (IsObject(it.Source) ? Has(AsObj(it.Source << 32), key) : true)
                    return name;
            }
            return Hole;
        }

        /// <summary>The next value for a pattern, where the end gives undefined.</summary>
        [SevmExport("js_next_or_undefined", Direct = true)]
        public static ulong NextOrUndefined(ulong iteration)
        {
            Iteration it = AsIteration(iteration << 32);
            if (it.Done)
                return Undefined;
            ulong v = Next(it);
            return v == Hole ? Undefined : v;
        }

        /// <summary>All further values as an array, for `[...rest]` in a pattern.</summary>
        [SevmExport("js_rest_values", Direct = true)]
        public static ulong RestValues(ulong iteration)
        {
            Iteration it = AsIteration(iteration << 32);
            Obj a = NewArray(0, 0);
            while (!it.Done)
            {
                ulong v = Next(it);
                if (v == Exception)
                    return v;
                if (v != Hole)
                    Push(a, v);
            }
            return Of(a);
        }

        /// <summary>Tells the iterator that the loop ends early.</summary>
        [SevmExport("js_close", Direct = true)]
        public static ulong Close(ulong iteration) => Close(AsIteration(iteration << 32));

        public static ulong Close(Iteration it)
        {
            if (it.Done || it.Array != null)
                return Undefined;
            it.Done = true;
            ulong f = Get(it.Iterator, Names.Return);
            if (f == Exception || IsNullish(f))
                return f == Exception ? f : Undefined;
            ulong r = Call(f, it.Iterator);
            if (r == Exception || IsObject(r))
                return r;
            return Throw(TypeError, Display(r) + " is not an object");
        }

        /// <summary>The same after an exception, which stays. Errors of the iterator do not count then.</summary>
        [SevmExport("js_close_after_error", Direct = true)]
        public static void CloseAfterError(ulong iteration) => CloseQuietly(AsIteration(iteration << 32));

        public static void CloseQuietly(Iteration it)
        {
            ulong pending = Pending;
            Pending = Undefined;
            Close(it);
            Pending = pending;
        }

        /* ---- Iterators of the library -------------------------------------- */

        private static readonly Value[] cursorProtos = new Value[9];

        public static ulong NewCursor(ulong target, byte what)
        {
            Cursor c = new Cursor();
            c.Shape = RootOf(cursorProtos[what].V);
            c.Kind = Kind.Iterator;
            c.What = what;
            c.Target = target;
            return Of(c);
        }

        private static ulong Pair(ulong a, ulong b)
        {
            Obj p = NewArray(2, 2);
            p.Items[0].V = a;
            p.Items[1].V = b;
            return Of(p);
        }

        /// <summary>The next value of an iterator of the library, or Hole.</summary>
        private static ulong Step(Cursor c)
        {
            if (c.Target == Undefined)
                return Hole;
            uint i = c.Position;
            Obj o = AsObj(c.Target << 32);
            if (c.What <= Cursor.ArrayEntries)
            {
                double length = o.Length;
                if (o.Kind != Kind.Array)
                {
                    length = LengthOf(c.Target);
                    if (Pending != Undefined)
                        return Exception;
                }
                if (i >= length)
                {
                    c.Target = Undefined;
                    return Hole;
                }
                c.Position = i + 1;
                if (c.What == Cursor.ArrayKeys)
                    return Of(i);
                ulong v = o.Items != null && i < (uint)o.Items.Length ? o.Items[i].V : Hole;
                if (v == Hole)
                    v = Get(c.Target, Of(i));
                return v == Exception || c.What == Cursor.ArrayValues ? v : Pair(Of(i), v);
            }
            if (c.What == Cursor.StringParts)
            {
                Str s = Flat(AsStr(c.Target << 32));
                if (i >= s.Length)
                {
                    c.Target = Undefined;
                    return Hole;
                }
                uint n = PairAt(s, i) ? 2u : 1u;
                c.Position = i + n;
                return Substring(s, i, i + n);
            }
            MapTable m = c.Table = Current(c.Table, ref c.Position);
            i = c.Position;
            while (i < (uint)m.Used && m.Keys[i].V == Hole)
                i++;
            if (i >= (uint)m.Used)
            {
                c.Table = null;
                c.Target = Undefined;
                return Hole;
            }
            c.Position = i + 1;
            ulong key = m.Keys[i].V;
            switch (c.What)
            {
                case Cursor.MapKeys:
                case Cursor.SetValues: return key;
                case Cursor.MapValues: return m.Values[i].V;
                case Cursor.SetEntries: return Pair(key, key);
                default: return Pair(key, m.Values[i].V);
            }
        }

        /// <summary>Whether two units at this position are one character.</summary>
        private static bool PairAt(Str flat, uint i) =>
            i + 1 < flat.Length && (UnitAt(flat, i) & 0xFC00) == 0xD800 && (UnitAt(flat, i + 1) & 0xFC00) == 0xDC00;

        private static Shape resultShape;

        /// <summary>{ value, done }</summary>
        public static ulong Result(ulong value, bool done)
        {
            Obj o = NewObject();
            o.Slots = new Value[2];
            o.Slots[0].V = value;
            o.Slots[1].V = Of(done);
            if (resultShape == null)
                resultShape = o.Shape.With(Names.Value, Attr.All).With(Names.Done, Attr.All);
            o.Shape = resultShape;
            return Of(o);
        }

        private static ulong CursorNext(ulong self, ulong a, ulong b, ulong c)
        {
            if (!IsObject(self) || AsObj(self << 32).Kind != Kind.Iterator)
                return Throw(TypeError, "next method called on incompatible receiver " + Display(self));
            ulong v = Step(AsCursor(self << 32));
            return v == Exception ? v : v == Hole ? Result(Undefined, true) : Result(v, false);
        }

        private static ulong ReturnSelf(ulong self, ulong a, ulong b, ulong c) => self;

        /* ---- Generators ---------------------------------------------------- */

        /// <summary>What a generator function returns. Its first part has run already.</summary>
        [SevmExport("js_generator", Direct = true)]
        public static ulong NewGenerator(ulong function, MemPtr resume, MemPtr state)
        {
            bool isAsync = (AsFn(function << 32).Type & FnType.Async) != 0;
            Shape s = InstanceShape(function, isAsync ? AsyncGeneratorProto : GeneratorProto);
            if (s == null)
                return Exception;
            Gen g = new Gen();
            g.Shape = s;
            g.Kind = isAsync ? Kind.AsyncGenerator : Kind.Generator;
            g.Resume = resume;
            g.State = state;
            return Of(g);
        }

        private static int resumeKind;

        private static ulong RunCode(MemPtr code, MemPtr state, int mode, ulong value)
        {
            ulong r = ((delegate*<MemPtr, int, ulong, ulong>)(ulong)code)(state, mode, value);
            resumeKind = r == Exception ? KindReturn : (int)Memory.LoadUInt64(state + 8);
            return r;
        }

        /// <summary>Lets a generator go on. The kind of the result is in resumeKind.</summary>
        private static ulong Resume(Gen g, int mode, ulong value)
        {
            if (g.Status == Gen.Running)
                return Throw(TypeError, "Generator is already running");
            if (g.Status == Gen.Start && mode != ModeNext)
                g.Status = Gen.Done;
            if (g.Status == Gen.Done)
            {
                resumeKind = KindReturn;
                g.State = default(MemPtr);
                return mode == ModeThrow ? Throw(value) : mode == ModeReturn ? value : Undefined;
            }
            g.Status = Gen.Running;
            ulong r = RunCode(g.Resume, g.State, mode, value);
            g.Status = Gen.Waiting;
            if (resumeKind == KindReturn)
            {
                g.Status = Gen.Done;
                g.State = default(MemPtr);
            }
            return r;
        }

        private static ulong Resumed(ulong self, int mode, ulong value, string name)
        {
            if (!IsObject(self) || AsObj(self << 32).Kind != Kind.Generator)
                return Throw(TypeError, name + " method called on incompatible receiver " + Display(self));
            ulong r = Resume(AsGen(self << 32), mode, value);
            return r == Exception || resumeKind == KindResult ? r : Result(r, resumeKind == KindReturn);
        }

        private static ulong GeneratorNext(ulong self, ulong v, ulong b, ulong c) => Resumed(self, ModeNext, v, "next");
        private static ulong GeneratorThrow(ulong self, ulong v, ulong b, ulong c) => Resumed(self, ModeThrow, v, "throw");
        private static ulong GeneratorReturn(ulong self, ulong v, ulong b, ulong c) => Resumed(self, ModeReturn, v, "return");

        /* yield*: compiled code repeats Delegate, a wait in asynchronous generators, and DelegateResult. */

        /// <summary>Passes a call on to the inner iterator. Hole if it has no `return`, which ends the outer one too.</summary>
        [SevmExport("js_delegate", Direct = true)]
        public static ulong Delegate(ulong iteration, int mode, ulong value)
        {
            Iteration it = AsIteration(iteration << 32);
            if (mode == ModeNext)
                return IsCallable(it.NextMethod) ? Call1(it.NextMethod, it.Iterator, value) : Throw(TypeError, Display(it.NextMethod) + " is not a function");
            ulong f = Get(it.Iterator, mode == ModeThrow ? Names.Throw : Names.Return);
            if (f == Exception)
                return f;
            if (!IsNullish(f))
                return Call1(f, it.Iterator, value);
            if (mode == ModeReturn)
                return Hole;
            f = Close(it);
            return f == Exception ? f : Throw(TypeError, "The iterator does not provide a 'throw' method");
        }

        private static bool delegateDone;

        /// <summary>The result if the inner iterator goes on, for `yield`. Else its value, and js_delegate_done tells so.</summary>
        [SevmExport("js_delegate_result", Direct = true)]
        public static ulong DelegateResult(ulong r, bool wantsValue)
        {
            delegateDone = false;
            if (!IsObject(r))
                return Throw(TypeError, "Iterator result " + Display(r) + " is not an object");
            ulong done = Get(r, Names.Done);
            if (done == Exception)
                return done;
            delegateDone = Truthy(done);
            return delegateDone || wantsValue ? Get(r, Names.Value) : r;
        }

        [SevmExport("js_delegate_done", Direct = true)]
        public static bool DelegateDone() => delegateDone;
    }
}
