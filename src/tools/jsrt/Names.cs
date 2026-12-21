// Strings and symbols that the runtime itself uses.
using sevmciltcore;

namespace Js
{
    public static class Names
    {
        [SevmTagged] public static ulong Length;
        [SevmTagged] public static ulong Prototype;
        [SevmTagged] public static ulong Constructor;
        [SevmTagged] public static ulong Name;
        [SevmTagged] public static ulong Message;
        [SevmTagged] public static ulong Cause;
        [SevmTagged] public static ulong Errors;
        [SevmTagged] public static ulong Get;
        [SevmTagged] public static ulong Set;
        [SevmTagged] public static ulong Value;
        [SevmTagged] public static ulong Writable;
        [SevmTagged] public static ulong Enumerable;
        [SevmTagged] public static ulong Configurable;
        [SevmTagged] public static ulong Next;
        [SevmTagged] public static ulong Done;
        [SevmTagged] public static ulong Return;
        [SevmTagged] public static ulong Throw;
        [SevmTagged] public static ulong Then;
        [SevmTagged] public static ulong ToStringName;
        [SevmTagged] public static ulong ValueOf;
        [SevmTagged] public static ulong ToJson;
        [SevmTagged] public static ulong Index;
        [SevmTagged] public static ulong NaN;
        [SevmTagged] public static ulong Infinity;
        [SevmTagged] public static ulong MinusInfinity;
        [SevmTagged] public static ulong Undefined;
        [SevmTagged] public static ulong Null;
        [SevmTagged] public static ulong True;
        [SevmTagged] public static ulong False;
        [SevmTagged] public static ulong Default;
        [SevmTagged] public static ulong Number;
        [SevmTagged] public static ulong String;
        [SevmTagged] public static ulong Boolean;
        [SevmTagged] public static ulong Symbol;
        [SevmTagged] public static ulong Object;
        [SevmTagged] public static ulong Function;
        [SevmTagged] public static ulong Join;
        [SevmTagged] public static ulong Add;
        [SevmTagged] public static ulong Resolve;
        [SevmTagged] public static ulong Proto;
        [SevmTagged] public static ulong Status;
        [SevmTagged] public static ulong Reason;
        [SevmTagged] public static ulong Raw;
        [SevmTagged] public static ulong Callee;
        [SevmTagged] public static ulong Fulfilled;
        [SevmTagged] public static ulong Rejected;
        [SevmTagged] public static ulong Size;
        [SevmTagged] public static ulong Has;
        [SevmTagged] public static ulong Keys;
        [SevmTagged] public static ulong Module;
        [SevmTagged] public static ulong Reject;
        [SevmTagged] public static ulong Iterator;
        [SevmTagged] public static ulong AsyncIterator;
        [SevmTagged] public static ulong HasInstance;
        [SevmTagged] public static ulong ToPrimitive;
        [SevmTagged] public static ulong ToStringTag;
        [SevmTagged] public static ulong Species;
        [SevmTagged] public static ulong Spreadable;
        /// <summary>In an object that is a prototype: the shape of objects without properties that have it.</summary>
        [SevmTagged] public static ulong Root;

        private static Shape symbolShape;

        public static ulong NewSymbol(ulong description, bool isPrivate)
        {
            if (symbolShape == null)
                symbolShape = new Shape(Rt.Null);
            Sym s = new Sym();
            s.Shape = symbolShape; /* no object has it, so no cache */
            s.Description = description;
            s.IsPrivate = isPrivate;
            return Rt.Of(s);
        }

        public static void Create()
        {
            Rt.Empty = Rt.Atom("");
            Length = Rt.Atom("length");
            Prototype = Rt.Atom("prototype");
            Constructor = Rt.Atom("constructor");
            Name = Rt.Atom("name");
            Message = Rt.Atom("message");
            Cause = Rt.Atom("cause");
            Errors = Rt.Atom("errors");
            Get = Rt.Atom("get");
            Set = Rt.Atom("set");
            Value = Rt.Atom("value");
            Writable = Rt.Atom("writable");
            Enumerable = Rt.Atom("enumerable");
            Configurable = Rt.Atom("configurable");
            Next = Rt.Atom("next");
            Done = Rt.Atom("done");
            Return = Rt.Atom("return");
            Throw = Rt.Atom("throw");
            Then = Rt.Atom("then");
            ToStringName = Rt.Atom("toString");
            ValueOf = Rt.Atom("valueOf");
            ToJson = Rt.Atom("toJSON");
            Index = Rt.Atom("index");
            NaN = Rt.Atom("NaN");
            Infinity = Rt.Atom("Infinity");
            MinusInfinity = Rt.Atom("-Infinity");
            Undefined = Rt.Atom("undefined");
            Null = Rt.Atom("null");
            True = Rt.Atom("true");
            False = Rt.Atom("false");
            Default = Rt.Atom("default");
            Number = Rt.Atom("number");
            String = Rt.Atom("string");
            Boolean = Rt.Atom("boolean");
            Symbol = Rt.Atom("symbol");
            Object = Rt.Atom("object");
            Function = Rt.Atom("function");
            Join = Rt.Atom("join");
            Add = Rt.Atom("add");
            Resolve = Rt.Atom("resolve");
            Proto = Rt.Atom("__proto__");
            Status = Rt.Atom("status");
            Reason = Rt.Atom("reason");
            Raw = Rt.Atom("raw");
            Callee = Rt.Atom("callee");
            Fulfilled = Rt.Atom("fulfilled");
            Rejected = Rt.Atom("rejected");
            Size = Rt.Atom("size");
            Has = Rt.Atom("has");
            Keys = Rt.Atom("keys");
            Module = Rt.Atom("Module");
            Reject = Rt.Atom("reject");
            Iterator = NewSymbol(Rt.Atom("Symbol.iterator"), false);
            AsyncIterator = NewSymbol(Rt.Atom("Symbol.asyncIterator"), false);
            HasInstance = NewSymbol(Rt.Atom("Symbol.hasInstance"), false);
            ToPrimitive = NewSymbol(Rt.Atom("Symbol.toPrimitive"), false);
            Spreadable = NewSymbol(Rt.Atom("Symbol.isConcatSpreadable"), false);
            ToStringTag = NewSymbol(Rt.Atom("Symbol.toStringTag"), false);
            Species = NewSymbol(Rt.Atom("Symbol.species"), false);
            Root = NewSymbol(Rt.Undefined, true);
        }
    }
}
