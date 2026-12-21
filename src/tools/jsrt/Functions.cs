// Functions and calls.
using System;
using sevmciltcore;

namespace Js
{
    public class Fn : Obj
    {
        public MemPtr Scope;    /* of compiled code */
        public MemPtr Native;   /* of functions of this runtime, see Rt.NativeEntry */
        [SevmTagged] public ulong Name;
        [SevmTagged] public ulong Home;     /* where `super` looks */
        [SevmTagged] public ulong Fields;   /* of a class: initialises a new object. Of a bound function: the target */
        [SevmTagged] public ulong Extra;    /* of a bound function: `this`. Of others: what they need */
        public Value[] Bound;               /* arguments of a bound function */
        public Shape Instance;              /* for `new`, as long as the prototype is the one below */
        public Shape InstanceFrom;          /* with this shape, the prototype is in the slot below. Can be null */
        public int InstanceSlot;
        [SevmTagged] public ulong InstanceProto;
        public uint Parameters;
        public int Type;
    }

    /// <summary>Kinds of functions. The compiler uses the same numbers.</summary>
    public static class FnType
    {
        public const int Constructor = 1, Class = 2, Derived = 4, Generator = 8, Async = 16, Native = 32, Bound = 64;
    }

    public static unsafe partial class Rt
    {
        [SevmReinterpret] public static extern Fn AsFn(ulong pointer);
        [SevmReinterpret] private static extern Value[] AsValues(MemPtr p);

        public const uint IsNew = 0x80000000;

        /// <summary>`new.target` of the call that starts, if it is one with `new`.</summary>
        [SevmExport("js_new_target", Direct = true)] [SevmTagged] public static ulong NewTarget;

        /* ---- Creation ------------------------------------------------------ */

        private static Shape functionRoot;

        /// <summary>A function of compiled code.</summary>
        [SevmExport("js_closure", Direct = true)]
        public static ulong NewClosure(MemPtr code, MemPtr scope, ulong name, uint parameters, int type)
        {
            Fn f = new Fn();
            f.Shape = (type & (FnType.Generator | FnType.Async)) == 0 ? functionRoot : RootOf(SpecialFunctionProto(type));
            f.Kind = Kind.Function;
            f.Flags = Flag.Lazy;
            f.Code = code;
            f.Scope = scope;
            f.Name = name;
            f.Parameters = parameters;
            f.Type = type;
            return Of(f);
        }

        private static ulong SpecialFunctionProto(int type) =>
            (type & FnType.Generator) == 0 ? AsyncFunctionProto : (type & FnType.Async) == 0 ? GeneratorFunctionProto : AsyncGeneratorFunctionProto;

        private static Fn NewNative(ulong name, MemPtr code, int parameters)
        {
            Fn f = new Fn();
            f.Shape = functionRoot;
            f.Kind = Kind.Function;
            f.Flags = Flag.Lazy;
            f.Code = code;
            f.Name = name;
            f.Parameters = (uint)parameters;
            f.Type = FnType.Native;
            return f;
        }

        /// <summary>A function with up to three parameters: static ulong F(ulong self, ulong a, ulong b, ulong c).</summary>
        public static Fn NewSimple(ulong name, ulong code, int parameters)
        {
            Fn f = NewNative(name, (MemPtr)(ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong>)&NativeEntry, parameters);
            f.Native = (MemPtr)code;
            return f;
        }

        /// <summary>A function that gets the registers of a call: static ulong F(ulong f, ulong self, uint argc, ulong a0, …).</summary>
        public static Fn NewRaw(ulong name, ulong code, int parameters) => NewNative(name, (MemPtr)code, parameters);

        private static ulong NativeEntry(ulong f, ulong self, uint argc, ulong a, ulong b, ulong c)
        {
            argc &= ~IsNew;
            if (argc < 3)
            {
                if (argc < 1)
                    a = Undefined;
                if (argc < 2)
                    b = Undefined;
                c = Undefined;
            }
            return ((delegate*<ulong, ulong, ulong, ulong, ulong>)(ulong)AsFn(f << 32).Native)(self, a, b, c);
        }

        /// <summary>Creates the properties that every function has. They wait until somebody looks.</summary>
        private static void Complete(Fn f)
        {
            f.Flags = (byte)(f.Flags & ~Flag.Lazy);
            Append(f, Names.Length, Attr.Configurable, Of(f.Parameters));
            Append(f, Names.Name, Attr.Configurable, f.Name == 0 ? Empty : f.Name);
            if ((f.Type & (FnType.Constructor | FnType.Generator)) == 0 || (f.Type & (FnType.Native | FnType.Class)) != 0)
                return;
            Obj p = (f.Type & FnType.Generator) == 0 ? NewObject()
                : NewObject((f.Type & FnType.Async) == 0 ? GeneratorProto : AsyncGeneratorProto, Kind.Plain);
            if ((f.Type & FnType.Generator) == 0)
                Append(p, Names.Constructor, Attr.Hidden, Of(f));
            Append(f, Names.Prototype, Attr.Writable, Of(p));
        }

        /* ---- Calls --------------------------------------------------------- */

        public static bool IsCallable(ulong v) => v >> 48 == ObjectTag && !Memory.IsNull(AsObj(v << 32).Code);

        public static ulong NotCallable(ulong f) => Throw(TypeError, Display(f) + " is not a function");

        public static ulong Call(ulong f, ulong self)
        {
            if (!IsCallable(f))
                return NotCallable(f);
            return ((delegate*<ulong, ulong, uint, ulong>)(ulong)AsObj(f << 32).Code)(f, self, 0);
        }

        public static ulong Call1(ulong f, ulong self, ulong a)
        {
            if (!IsCallable(f))
                return NotCallable(f);
            return ((delegate*<ulong, ulong, uint, ulong, ulong>)(ulong)AsObj(f << 32).Code)(f, self, 1, a);
        }

        public static ulong Call2(ulong f, ulong self, ulong a, ulong b)
        {
            if (!IsCallable(f))
                return NotCallable(f);
            return ((delegate*<ulong, ulong, uint, ulong, ulong, ulong>)(ulong)AsObj(f << 32).Code)(f, self, 2, a, b);
        }

        public static ulong Call3(ulong f, ulong self, ulong a, ulong b, ulong c)
        {
            if (!IsCallable(f))
                return NotCallable(f);
            return ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong>)(ulong)AsObj(f << 32).Code)(f, self, 3, a, b, c);
        }

        /// <summary>A call with any number of arguments from an array without holes. `argc` can have IsNew.</summary>
        public static ulong CallMany(ulong f, ulong self, uint argc, Value[] v)
        {
            MemPtr code = AsObj(f << 32).Code;
            uint n = argc & ~IsNew;
            if (n <= 3)
                return ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong>)(ulong)code)(f, self, argc,
                    n > 0 ? v[0].V : 0, n > 1 ? v[1].V : 0, n > 2 ? v[2].V : 0);
            MemPtr rest = default(MemPtr);
            if (n > 12)
            {
                Value[] more = new Value[n - 12];
                Memory.Copy(Memory.DataOf(v) + 12 * 8, Memory.DataOf(more), (n - 12) * 8UL);
                rest = Memory.AddressOf(more) + 4;
            }
            return ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)(ulong)code)
                (f, self, argc, v[0].V, v[1].V, v[2].V, v[3].V, n > 4 ? v[4].V : 0, n > 5 ? v[5].V : 0, n > 6 ? v[6].V : 0, n > 7 ? v[7].V : 0,
                n > 8 ? v[8].V : 0, n > 9 ? v[9].V : 0, n > 10 ? v[10].V : 0, n > 11 ? v[11].V : 0, rest);
        }

        /// <summary>The arguments of a call from `start` on, as an array.</summary>
        [SevmExport("js_rest", Direct = true)]
        public static ulong Rest(uint start, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            argc &= ~IsNew;
            if (argc <= start)
                return Of(NewArray(0, 0));
            Value[] all = new Value[Math.Max(argc, 12)];
            MemPtr to = Memory.DataOf(all);
            Memory.Store(to, a0);
            Memory.Store(to + 8, a1);
            Memory.Store(to + 16, a2);
            Memory.Store(to + 24, a3);
            Memory.Store(to + 32, a4);
            Memory.Store(to + 40, a5);
            Memory.Store(to + 48, a6);
            Memory.Store(to + 56, a7);
            Memory.Store(to + 64, a8);
            Memory.Store(to + 72, a9);
            Memory.Store(to + 80, a10);
            Memory.Store(to + 88, a11);
            if (argc > 12)
                Memory.Copy(more, to + 96, (argc - 12) * 8UL);
            return Of(ArrayOf(all, start, argc - start));
        }

        /// <summary>The object `arguments`.</summary>
        [SevmExport("js_arguments", Direct = true)]
        public static ulong Arguments(ulong array)
        {
            Obj a = AsObj(array << 32), o = NewObject(ObjectProto, Kind.Arguments);
            o.Items = a.Items;
            Append(o, Names.Length, Attr.Hidden, Of(a.Length));
            Append(o, Names.Iterator, Attr.Hidden, ArrayValues);
            return Of(o);
        }

        /// <summary>A call with arguments from an array, for spread and apply.</summary>
        [SevmExport("js_call_array", Direct = true)]
        public static ulong CallArray(ulong f, ulong self, ulong array)
        {
            if (!IsCallable(f))
                return NotCallable(f);
            return CallMany(f, self, AsObj(array << 32).Length, AsObj(array << 32).Items);
        }

        /* ---- Construction -------------------------------------------------- */

        public static bool IsConstructor(ulong v) =>
            IsObject(v) && AsObj(v << 32).Kind == Kind.Function && (AsFn(v << 32).Type & FnType.Constructor) != 0;

        /// <summary>The shape of objects that a constructor creates, or null after an exception.</summary>
        private static Shape InstanceShape(ulong newTarget, ulong fallback)
        {
            Fn f = AsFn(newTarget << 32);
            if (f.InstanceFrom != null && f.Shape == f.InstanceFrom && f.Slots[f.InstanceSlot].V == f.InstanceProto)
                return f.Instance;
            int at = FindName(f, Names.Prototype);
            ulong proto = at >= 0 ? f.Slots[at].V : Undefined;
            if (at < 0 || proto >> 48 == BlockTag)
            {
                proto = Get(newTarget, Names.Prototype);
                if (proto == Exception)
                    return null;
            }
            if (f.Instance != null && proto == f.InstanceProto)
                return f.Instance;
            if (!IsObject(proto))
                return RootOf(fallback);
            f.InstanceProto = proto;
            if (at >= 0 && !f.Shape.Owned)
            {
                f.InstanceFrom = f.Shape;
                f.InstanceSlot = at;
            }
            return f.Instance = RootOf(proto);
        }

        /// <summary>`this` for a function of this runtime that was called with `new`. Null after an exception.</summary>
        private static Obj Instance(Obj o, byte kind, ulong fallback)
        {
            Shape s = InstanceShape(NewTarget, fallback);
            if (s == null)
                return null;
            o.Shape = s;
            o.Kind = kind;
            return o;
        }

        /// <summary>The first half of `new f(…)`, or of `super(…)` with another new.target: gives `this` for the call that
        /// follows. Uninit if the constructor creates the object itself.</summary>
        [SevmExport("js_new_object", Direct = true)]
        public static ulong NewInstance(ulong f, ulong newTarget)
        {
            if (!IsConstructor(f))
                return Throw(TypeError, Display(f) + " is not a constructor");
            ulong self = Uninit;
            if ((AsFn(f << 32).Type & (FnType.Native | FnType.Derived)) == 0)
            {
                Shape s = InstanceShape(newTarget, ObjectProto);
                if (s == null)
                    return Exception;
                Obj o = new Obj();
                o.Shape = s;
                if (s.Space > 0)
                    o.Slots = new Value[s.Space];
                self = Of(o);
            }
            NewTarget = newTarget;
            return self;
        }

        public static ulong New(ulong f, ulong newTarget, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            ulong self = NewInstance(f, newTarget);
            if (self == Exception)
                return self;
            Fn fn = AsFn(f << 32);
            ulong r;
            if (argc <= 3)
                r = ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong>)(ulong)fn.Code)(f, self, argc | IsNew, a0, a1, a2);
            else
                r = ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)(ulong)fn.Code)
                    (f, self, argc | IsNew, a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, more);
            return r == Exception || IsObject(r) ? r : self;
        }

        [SevmExport("js_new_array", Direct = true)]
        public static ulong NewWithArray(ulong f, ulong newTarget, ulong array)
        {
            Value[] v = AsObj(array << 32).Items;
            uint n = AsObj(array << 32).Length;
            MemPtr rest = default(MemPtr);
            if (n > 12)
            {
                Value[] more = new Value[n - 12];
                Memory.Copy(Memory.DataOf(v) + 12 * 8, Memory.DataOf(more), (n - 12) * 8UL);
                rest = Memory.AddressOf(more) + 4;
            }
            return New(f, newTarget, n, n > 0 ? v[0].V : 0, n > 1 ? v[1].V : 0, n > 2 ? v[2].V : 0, n > 3 ? v[3].V : 0, n > 4 ? v[4].V : 0,
                n > 5 ? v[5].V : 0, n > 6 ? v[6].V : 0, n > 7 ? v[7].V : 0, n > 8 ? v[8].V : 0, n > 9 ? v[9].V : 0, n > 10 ? v[10].V : 0,
                n > 11 ? v[11].V : 0, rest);
        }

        public static ulong New1(ulong f, ulong a) => New(f, f, 1, a, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, default(MemPtr));
    }
}
