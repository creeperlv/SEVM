// The start of the runtime, and what compiled modules need to begin.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        [SevmTagged] public static ulong ObjectProto, FunctionProto, ArrayProto, StringProto, NumberProto, BooleanProto, SymbolProto,
            IteratorProto, AsyncIteratorProto, GeneratorProto, AsyncGeneratorProto, GeneratorFunctionProto, AsyncFunctionProto, AsyncGeneratorFunctionProto;
        [SevmExport("js_global", Direct = true)] [SevmTagged] public static ulong Global;
        [SevmTagged] public static ulong ArrayValues, FunctionHasInstance;
        private static bool started;

        /// <summary>Every module calls this first. It is the only export that gives a thread its shadow stack and
        /// initialises this module.</summary>
        [SevmExport("js_start")]
        public static void Start()
        {
            if (started)
                return;
            started = true;
            for (int i = 0; i < holes.Length; i++)
                holes[i].V = Hole;
            Names.Create();
            nullRoot = new Shape(Null);
            Obj o = new Obj();
            o.Shape = nullRoot;
            ObjectProto = Of(o);
            objectRoot = RootOf(ObjectProto);
            /* Function.prototype is a function that returns undefined. */
            Fn function = NewSimple(0, (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&Nothing, 0);
            function.Shape = objectRoot;
            function.Flags = 0;
            FunctionProto = Of(function);
            functionRoot = RootOf(FunctionProto);
            Obj array = NewObject(ObjectProto, Kind.Array);
            ArrayProto = Of(array);
            arrayRoot = RootOf(ArrayProto);
            CreateLibrary();
        }

        private static ulong Nothing(ulong self, ulong a, ulong b, ulong c) => Undefined;

        /* A table in compiled code: uint count, then for each string: uint length in units, with bit 31 for two bytes
         * for each unit, and the units. All become atoms. */
        [SevmExport("js_strings", Direct = true)]
        public static void ReadStrings(MemPtr table, MemPtr target)
        {
            uint n = Memory.LoadUInt32(table);
            table += 4;
            for (uint i = 0; i < n; i++)
            {
                uint length = Memory.LoadUInt32(table);
                bool wide = length >> 31 != 0;
                length &= 0x7FFFFFFF;
                ulong bytes = (ulong)length << (wide ? 1 : 0);
                Str s = NewStr(length, wide);
                Memory.Copy(table + 4, DataOf(s), bytes);
                Memory.Store(target + i * 8, Of(Intern(s)));
                table += 4 + (long)bytes;
            }
        }

        /// <summary>A string from UTF-8, for hosts and other modules.</summary>
        [SevmExport("js_from_text", Direct = true)]
        public static ulong FromTextOf(MemPtr utf8, uint bytes) => Of(FromUtf8(utf8, bytes));

        /// <summary>A value as text: the address of uint length, UTF-8, NUL. Null after an exception.</summary>
        [SevmExport("js_to_text", Direct = true)]
        public static string ToTextOf(ulong v)
        {
            v = ToStringOf(v);
            return v == Exception ? null : ToText(AsStr(v << 32));
        }

        /// <summary>For an exception that nothing caught: ends the program with its text.</summary>
        [SevmExport("js_uncaught", Direct = true)]
        public static void Uncaught()
        {
            ulong v = Catch();
            ulong text = IsObject(v) && AsObj(v << 32).Kind == Kind.Error ? ToStringOf(v) : IsSymbol(v) ? Of(SymbolText(v)) : ToStringOf(v);
            if (text == Exception)
            {
                Pending = Undefined;
                text = Names.Object;
            }
            Fail("Uncaught " + ToText(AsStr(text << 32)));
        }

        public static string SymbolText(ulong v)
        {
            ulong d = AsSym(v << 32).Description;
            return "Symbol(" + (d == Undefined ? "" : ToText(AsStr(d << 32))) + ")";
        }
    }
}
