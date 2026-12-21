// The library: helpers to define it, and Object, Function, Symbol, Boolean and the errors.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        /* ---- Definitions --------------------------------------------------- */

        /* The most common form: up to three arguments, where missing ones are undefined. */
        private static ulong Method(ulong target, ulong name, delegate*<ulong, ulong, ulong, ulong, ulong> code, int parameters)
        {
            ulong f = Of(NewSimple(IsSymbol(name) ? Of("[" + ToText(AsStr(AsSym(name << 32).Description << 32)) + "]") : name, (ulong)code, parameters));
            Append(AsObj(target << 32), name, Attr.Hidden, f);
            return f;
        }

        private static ulong Method(ulong target, string name, delegate*<ulong, ulong, ulong, ulong, ulong> code, int parameters) =>
            Method(target, Atom(name), code, parameters);

        /* All arguments in an array: F(function, this, argc with IsNew, arguments). */
        private static ulong ManyMethod(ulong target, string name, delegate*<ulong, ulong, uint, Value[], ulong> code, int parameters)
        {
            ulong key = Atom(name);
            ulong f = Of(NewMany(key, (ulong)code, parameters));
            Append(AsObj(target << 32), key, Attr.Hidden, f);
            return f;
        }

        public static Fn NewMany(ulong name, ulong code, int parameters)
        {
            Fn f = NewNative(name, (MemPtr)(ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)&ManyEntry, parameters);
            f.Native = (MemPtr)code;
            return f;
        }

        private static ulong ManyEntry(ulong f, ulong self, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            /* At least three elements, so that most functions need no check. */
            uint n = argc & ~IsNew;
            Value[] v = new Value[Math.Max(n, 3)];
            v[0].V = n > 0 ? a0 : Undefined;
            v[1].V = n > 1 ? a1 : Undefined;
            v[2].V = n > 2 ? a2 : Undefined;
            if (n > 3)
            {
                Obj all = AsObj(Rest(0, argc, a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, more) << 32);
                v = all.Items;
            }
            return ((delegate*<ulong, ulong, uint, Value[], ulong>)(ulong)AsFn(f << 32).Native)(f, self, argc, v);
        }

        /// <summary>A global constructor. Its prototype object exists already.</summary>
        private static ulong Constructor(string name, delegate*<ulong, ulong, uint, Value[], ulong> code, int parameters, ulong proto)
        {
            ulong key = Atom(name);
            Fn f = NewMany(key, (ulong)code, parameters);
            f.Type |= FnType.Constructor;
            Complete(f);
            ulong v = Of(f);
            if (proto != 0)
            {
                Append(f, Names.Prototype, 0, proto);
                Append(AsObj(proto << 32), Names.Constructor, Attr.Hidden, v);
            }
            Append(AsObj(Global << 32), key, Attr.Hidden, v);
            return v;
        }

        private static void Getter_(ulong target, ulong name, delegate*<ulong, ulong, ulong, ulong, ulong> code)
        {
            ulong f = Of(NewSimple(NameFrom(name, "get "), (ulong)code, 0));
            DefineAccessor(AsObj(target << 32), name, f, false, Attr.Configurable);
        }

        private static void Constant(ulong target, string name, ulong value) => Append(AsObj(target << 32), Atom(name), 0, value);
        private static void Tag(ulong target, string text) => Append(AsObj(target << 32), Names.ToStringTag, Attr.Configurable, Of(text));

        private static ulong NewProto(ulong parent) => Of(NewObject(parent, Kind.Plain));

        private static void CreateLibrary()
        {
            Global = Of(NewObject());
            AsObj(Global << 32).Flags |= Flag.IsProto; /* see js_global_cached */
            Obj g = AsObj(Global << 32);
            Append(g, Atom("globalThis"), Attr.Hidden, Global);
            Append(g, Names.Undefined, 0, Undefined);
            Append(g, Names.NaN, 0, CanonicalNaN);
            Append(g, Names.Infinity, 0, Of(1.0 / 0.0));
            CreateObject();
            CreateFunction();
            CreateErrors();
            CreateSymbol();
            CreateBoolean();
            CreateIterators();
            CreateArray();
            CreateString();
            CreateNumber();
            CreateMath();
            CreateCollections();
            CreateJson();
            CreatePromise();
            CreateHost();
        }

        /* ---- Object -------------------------------------------------------- */

        private static void CreateObject()
        {
            ulong c = Constructor("Object", &ObjectConstructor, 1, ObjectProto);
            ManyMethod(c, "assign", &ObjectAssign, 2);
            Method(c, "create", &ObjectCreate, 2);
            Method(c, "defineProperties", &ObjectDefineProperties, 2);
            Method(c, "defineProperty", &ObjectDefineProperty, 3);
            Method(c, "entries", &ObjectEntries, 1);
            Method(c, "freeze", &ObjectFreeze, 1);
            Method(c, "fromEntries", &ObjectFromEntries, 1);
            Method(c, "getOwnPropertyDescriptor", &ObjectDescriptor, 2);
            Method(c, "getOwnPropertyDescriptors", &ObjectDescriptors, 1);
            Method(c, "getOwnPropertyNames", &ObjectNames, 1);
            Method(c, "getOwnPropertySymbols", &ObjectSymbols, 1);
            Method(c, "getPrototypeOf", &ObjectGetPrototype, 1);
            Method(c, "groupBy", &ObjectGroupBy, 2);
            Method(c, "hasOwn", &ObjectHasOwn, 2);
            Method(c, "is", &ObjectIs, 2);
            Method(c, "isExtensible", &ObjectIsExtensible, 1);
            Method(c, "isFrozen", &ObjectIsFrozen, 1);
            Method(c, "isSealed", &ObjectIsSealed, 1);
            Method(c, "keys", &ObjectKeys, 1);
            Method(c, "preventExtensions", &ObjectPreventExtensions, 1);
            Method(c, "seal", &ObjectSeal, 1);
            Method(c, "setPrototypeOf", &ObjectSetPrototype, 2);
            Method(c, "values", &ObjectValues, 1);

            ulong p = ObjectProto;
            Method(p, "hasOwnProperty", &HasOwnProperty, 1);
            Method(p, "isPrototypeOf", &IsPrototypeOf, 1);
            Method(p, "propertyIsEnumerable", &PropertyIsEnumerable, 1);
            Method(p, "toLocaleString", &ObjectToLocaleString, 0);
            Method(p, "toString", &ObjectToString, 0);
            Method(p, "valueOf", &ObjectValueOf, 0);
            ulong get = Of(NewSimple(Of("get __proto__"), (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&GetProto, 0));
            ulong set = Of(NewSimple(Of("set __proto__"), (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&SetProto, 1));
            DefineAccessor(AsObj(p << 32), Names.Proto, get, false, Attr.Configurable);
            DefineAccessor(AsObj(p << 32), Names.Proto, set, true, Attr.Configurable);
        }

        private static ulong ObjectConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            if ((argc & IsNew) != 0 && NewTarget != f)
            {
                Obj o = Instance(new Obj(), Kind.Plain, ObjectProto);
                return o == null ? Exception : Of(o);
            }
            return IsNullish(a[0].V) ? Of(NewObject()) : ToObject(a[0].V);
        }

        private static ulong ObjectAssign(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong to = ToObject(a[0].V);
            if (to == Exception)
                return to;
            for (uint i = 1; i < argc; i++)
            {
                if (IsNullish(a[i].V))
                    continue;
                ulong from = ToObject(a[i].V);
                List keys = OwnKeys(AsObj(from << 32), KeyStrings | KeySymbols);
                for (int k = 0; k < keys.Count; k++)
                {
                    if (!GetOwn(AsObj(from << 32), keys[k]) || (ownAttributes & Attr.Enumerable) == 0)
                        continue;
                    ulong v = Read(ownValue, from);
                    if (v == Exception || Set(to, keys[k], v) == Exception)
                        return Exception;
                }
            }
            return to;
        }

        private static ulong ObjectCreate(ulong self, ulong proto, ulong properties, ulong c)
        {
            if (!IsObject(proto) && proto != Null)
                return Throw(TypeError, "Object prototype may only be an Object or null: " + Display(proto));
            ulong o = Of(NewObject(proto, Kind.Plain));
            return properties == Undefined ? o : ObjectDefineProperties(self, o, properties, c);
        }

        private static ulong NotAnObject(string function) => Throw(TypeError, "Object." + function + " called on non-object");

        private static ulong ObjectDefineProperties(ulong self, ulong o, ulong properties, ulong c)
        {
            if (!IsObject(o))
                return NotAnObject("defineProperties");
            properties = ToObject(properties);
            if (properties == Exception)
                return properties;
            Obj from = AsObj(properties << 32);
            List keys = OwnKeys(from, KeyStrings | KeySymbols);
            Descriptor[] all = new Descriptor[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                ulong v = Get(properties, keys[i]);
                if (v == Exception || (all[i] = ToDescriptor(v)) == null)
                    return Exception;
            }
            for (int i = 0; i < keys.Count; i++)
                if (DefineOwn(AsObj(o << 32), keys[i], all[i]) == Exception)
                    return Exception;
            return o;
        }

        private static ulong ObjectDefineProperty(ulong self, ulong o, ulong key, ulong descriptor)
        {
            if (!IsObject(o))
                return NotAnObject("defineProperty");
            key = ToKey(key);
            if (key == Exception)
                return key;
            Descriptor d = ToDescriptor(descriptor);
            return d == null || DefineOwn(AsObj(o << 32), key, d) == Exception ? Exception : o;
        }

        /* Reads one member of a descriptor. Hole if it is missing. */
        private static ulong Member(ulong o, ulong key) => Has(AsObj(o << 32), key) ? Get(o, key) : Hole;

        private static bool Attribute(Descriptor d, ulong o, ulong key, int bit)
        {
            ulong v = Member(o, key);
            if (v == Exception)
                return false;
            if (v != Hole)
            {
                d.Given |= bit;
                if (Truthy(v))
                    d.Attributes |= bit;
            }
            return true;
        }

        /// <summary>Null after an exception.</summary>
        private static Descriptor ToDescriptor(ulong o)
        {
            if (!IsObject(o))
            {
                Throw(TypeError, "Property description must be an object: " + Display(o));
                return null;
            }
            Descriptor d = new Descriptor();
            if (!Attribute(d, o, Names.Enumerable, Attr.Enumerable) || !Attribute(d, o, Names.Configurable, Attr.Configurable))
                return null;
            ulong v = Member(o, Names.Value);
            if (v == Exception || !Attribute(d, o, Names.Writable, Attr.Writable))
                return null;
            if (v != Hole)
            {
                d.HasValue = true;
                d.Value = v;
            }
            v = Member(o, Names.Get);
            if (v == Exception)
                return null;
            if (v != Hole)
            {
                d.HasGet = true;
                d.Get = v;
            }
            ulong w = Member(o, Names.Set);
            if (w == Exception)
                return null;
            if (w != Hole)
            {
                d.HasSet = true;
                d.Set = w;
            }
            if ((d.HasGet && d.Get != Undefined && !IsCallable(d.Get)) || (d.HasSet && d.Set != Undefined && !IsCallable(d.Set)))
            {
                bool getter = d.HasGet && d.Get != Undefined && !IsCallable(d.Get);
                Throw(TypeError, (getter ? "Getter" : "Setter") + " must be a function: " + Display(getter ? d.Get : d.Set));
                return null;
            }
            if ((d.HasGet || d.HasSet) && (d.HasValue || (d.Given & Attr.Writable) != 0))
            {
                Throw(TypeError, "Invalid property descriptor. Cannot both specify accessors and a value or writable attribute");
                return null;
            }
            return d;
        }

        private static ulong DescriptorOf(Obj o, ulong key)
        {
            if (!GetOwn(o, key))
                return Undefined;
            int attributes = ownAttributes;
            ulong v = ownValue;
            Obj d = NewObject();
            if ((attributes & Attr.Accessor) != 0 && Memory.IsNull(AsAccessor(v << 32).Cell))
            {
                Append(d, Names.Get, Attr.All, AsAccessor(v << 32).Get);
                Append(d, Names.Set, Attr.All, AsAccessor(v << 32).Set);
            }
            else
            {
                if ((attributes & Attr.Accessor) != 0)
                {
                    v = Read(v, Undefined);
                    if (v == Exception)
                        return v;
                    attributes |= Attr.Writable;
                }
                Append(d, Names.Value, Attr.All, v);
                Append(d, Names.Writable, Attr.All, Of((attributes & Attr.Writable) != 0));
            }
            Append(d, Names.Enumerable, Attr.All, Of((attributes & Attr.Enumerable) != 0));
            Append(d, Names.Configurable, Attr.All, Of((attributes & Attr.Configurable) != 0));
            return Of(d);
        }

        private static ulong ObjectDescriptor(ulong self, ulong o, ulong key, ulong c)
        {
            o = ToObject(o);
            if (o == Exception)
                return o;
            key = ToKey(key);
            return key == Exception ? key : DescriptorOf(AsObj(o << 32), key);
        }

        private static ulong ObjectDescriptors(ulong self, ulong o, ulong b, ulong c)
        {
            o = ToObject(o);
            if (o == Exception)
                return o;
            Obj result = NewObject();
            List keys = OwnKeys(AsObj(o << 32), KeyStrings | KeySymbols | KeyHidden);
            for (int i = 0; i < keys.Count; i++)
            {
                ulong d = DescriptorOf(AsObj(o << 32), keys[i]);
                if (d == Exception)
                    return d;
                Define(result, keys[i], d);
            }
            return Of(result);
        }

        private static ulong Listed(ulong o, int what)
        {
            o = ToObject(o);
            if (o == Exception)
                return o;
            List keys = OwnKeys(AsObj(o << 32), what);
            for (int i = 0; i < keys.Count; i++)
                keys.Data[i].V = KeyToValue(keys[i]);
            return ArrayOf(keys);
        }

        private static ulong ObjectNames(ulong self, ulong o, ulong b, ulong c) => Listed(o, KeyStrings | KeyHidden);
        private static ulong ObjectSymbols(ulong self, ulong o, ulong b, ulong c) => Listed(o, KeySymbols | KeyHidden);
        private static ulong ObjectKeys(ulong self, ulong o, ulong b, ulong c) => Listed(o, KeyStrings);

        private static ulong Members(ulong o, bool pairs)
        {
            o = ToObject(o);
            if (o == Exception)
                return o;
            List keys = OwnKeys(AsObj(o << 32), KeyStrings), result = new List();
            for (int i = 0; i < keys.Count; i++)
            {
                if (!GetOwn(AsObj(o << 32), keys[i]) || (ownAttributes & Attr.Enumerable) == 0)
                    continue;
                ulong v = Read(ownValue, o);
                if (v == Exception)
                    return v;
                result.Add(pairs ? Pair(KeyToValue(keys[i]), v) : v);
            }
            return ArrayOf(result);
        }

        private static ulong ObjectValues(ulong self, ulong o, ulong b, ulong c) => Members(o, false);
        private static ulong ObjectEntries(ulong self, ulong o, ulong b, ulong c) => Members(o, true);

        private static ulong ObjectFromEntries(ulong self, ulong entries, ulong b, ulong c)
        {
            if (IsNullish(entries))
                return Throw(TypeError, Display(entries) + " is not iterable");
            Iteration it = Iterate(entries);
            if (it == null)
                return Exception;
            Obj o = NewObject();
            while (true)
            {
                ulong e = Next(it);
                if (e == Hole)
                    return Of(o);
                if (e == Exception)
                    return e;
                ulong key = IsObject(e) ? Get(e, Of(0)) : Throw(TypeError, "Iterator value " + Display(e) + " is not an entry object");
                ulong v = key == Exception ? key : Get(e, Of(1));
                if (v != Exception)
                    key = ToKey(key);
                if (v == Exception || key == Exception)
                {
                    CloseQuietly(it);
                    return Exception;
                }
                Define(o, key, v);
            }
        }

        private static ulong ObjectGroupBy(ulong self, ulong items, ulong callback, ulong c)
        {
            if (!IsCallable(callback))
                return NotCallable(callback);
            Iteration it = Iterate(items);
            if (it == null)
                return Exception;
            Obj o = NewObject(Null, Kind.Plain);
            for (uint i = 0; ; i++)
            {
                ulong v = Next(it);
                if (v == Hole)
                    return Of(o);
                if (v == Exception)
                    return v;
                ulong key = Call2(callback, Undefined, v, Of(i));
                if (key != Exception)
                    key = ToKey(key);
                if (key == Exception)
                {
                    CloseQuietly(it);
                    return key;
                }
                if (!GetOwn(o, key))
                    Define(o, key, ownValue = Of(NewArray(0, 0)));
                Push(AsObj(ownValue << 32), v);
            }
        }

        private static ulong ObjectFreeze(ulong self, ulong o, ulong b, ulong c)
        {
            if (IsObject(o))
                Freeze(AsObj(o << 32), true);
            return o;
        }

        private static ulong ObjectSeal(ulong self, ulong o, ulong b, ulong c)
        {
            if (IsObject(o))
                Freeze(AsObj(o << 32), false);
            return o;
        }

        private static ulong ObjectPreventExtensions(ulong self, ulong o, ulong b, ulong c)
        {
            if (IsObject(o))
                AsObj(o << 32).Flags |= Flag.Fixed;
            return o;
        }

        private static ulong ObjectIsFrozen(ulong self, ulong o, ulong b, ulong c) => Of(!IsObject(o) || IsFrozen(AsObj(o << 32), true));
        private static ulong ObjectIsSealed(ulong self, ulong o, ulong b, ulong c) => Of(!IsObject(o) || IsFrozen(AsObj(o << 32), false));
        private static ulong ObjectIsExtensible(ulong self, ulong o, ulong b, ulong c) => Of(IsObject(o) && (AsObj(o << 32).Flags & Flag.Fixed) == 0);
        private static ulong ObjectIs(ulong self, ulong a, ulong b, ulong c) => Of(SameValue(a, b));

        private static ulong ObjectGetPrototype(ulong self, ulong o, ulong b, ulong c)
        {
            o = ToObject(o);
            return o == Exception ? o : AsObj(o << 32).Shape.Proto;
        }

        private static ulong ObjectSetPrototype(ulong self, ulong o, ulong proto, ulong c)
        {
            if (IsNullish(o))
                return Throw(TypeError, "Object.setPrototypeOf called on null or undefined");
            if (!IsObject(proto) && proto != Null)
                return Throw(TypeError, "Object prototype may only be an Object or null: " + Display(proto));
            return IsObject(o) && SetPrototype(AsObj(o << 32), proto) == Exception ? Exception : o;
        }

        private static ulong ObjectHasOwn(ulong self, ulong o, ulong key, ulong c)
        {
            o = ToObject(o);
            if (o == Exception)
                return o;
            key = ToKey(key);
            return key == Exception ? key : Of(GetOwn(AsObj(o << 32), key));
        }

        private static ulong HasOwnProperty(ulong self, ulong key, ulong b, ulong c)
        {
            key = ToKey(key);
            if (key == Exception)
                return key;
            self = ToObject(self);
            return self == Exception ? self : Of(GetOwn(AsObj(self << 32), key));
        }

        private static ulong IsPrototypeOf(ulong self, ulong v, ulong b, ulong c)
        {
            if (IsObject(v))
                for (v = AsObj(v << 32).Shape.Proto; v != Null; v = AsObj(v << 32).Shape.Proto)
                    if (v == self)
                        return True;
            return False;
        }

        private static ulong PropertyIsEnumerable(ulong self, ulong key, ulong b, ulong c)
        {
            key = ToKey(key);
            if (key == Exception)
                return key;
            self = ToObject(self);
            return self == Exception ? self : Of(GetOwn(AsObj(self << 32), key) && (ownAttributes & Attr.Enumerable) != 0);
        }

        private static ulong ObjectToLocaleString(ulong self, ulong a, ulong b, ulong c)
        {
            ulong f = Get(self, Names.ToStringName);
            return f == Exception ? f : Call(f, self);
        }

        private static ulong ObjectToString(ulong self, ulong a, ulong b, ulong c)
        {
            if (IsNullish(self))
                return Of(self == Undefined ? "[object Undefined]" : "[object Null]");
            ulong o = ToObject(self);
            byte kind = AsObj(o << 32).Kind;
            ulong tag = Get(o, Names.ToStringTag);
            if (tag == Exception)
                return tag;
            if (!IsString(tag))
                tag = Of(kind == Kind.Array ? "Array" : IsCallable(o) ? "Function" : kind == Kind.Error ? "Error" : kind == Kind.Boolean ? "Boolean"
                    : kind == Kind.Number ? "Number" : kind == Kind.String ? "String" : kind == Kind.Arguments ? "Arguments" : "Object");
            return Concat(Concat(Of("[object "), tag), Of("]"));
        }

        private static ulong ObjectValueOf(ulong self, ulong a, ulong b, ulong c) => ToObject(self);
        private static ulong GetProto(ulong self, ulong a, ulong b, ulong c) => ObjectGetPrototype(Undefined, self, b, c);
        private static ulong SetProto(ulong self, ulong proto, ulong b, ulong c)
        {
            if (IsNullish(self))
                return Throw(TypeError, "Object.prototype.__proto__ called on null or undefined");
            return IsObject(self) && (IsObject(proto) || proto == Null) ? SetPrototype(AsObj(self << 32), proto) : Undefined;
        }

        /* ---- Function ------------------------------------------------------ */

        private static void CreateFunction()
        {
            Obj p = AsObj(FunctionProto << 32);
            Append(p, Names.Length, Attr.Configurable, Of(0));
            Append(p, Names.Name, Attr.Configurable, Empty);
            Constructor("Function", &FunctionConstructor, 1, FunctionProto);
            ulong key = Atom("call");
            Append(p, key, Attr.Hidden, Of(NewRaw(key, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)&FunctionCall, 1)));
            Method(FunctionProto, "apply", &FunctionApply, 2);
            ManyMethod(FunctionProto, "bind", &FunctionBind, 1);
            Method(FunctionProto, "toString", &FunctionToString, 0);
            FunctionHasInstance = Of(NewSimple(Of("[Symbol.hasInstance]"), (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&HasInstance, 1));
            Append(p, Names.HasInstance, 0, FunctionHasInstance);
            AsyncFunctionProto = NewProto(FunctionProto);
            Tag(AsyncFunctionProto, "AsyncFunction");
            KindConstructor("AsyncFunction", AsyncFunctionProto);
        }

        /* The constructors that programs find only through a function. */
        private static void KindConstructor(string name, ulong proto)
        {
            Fn f = NewMany(Atom(name), (ulong)(delegate*<ulong, ulong, uint, Value[], ulong>)&FunctionConstructor, 1);
            f.Type |= FnType.Constructor;
            Complete(f);
            Append(f, Names.Prototype, 0, proto);
            Append(AsObj(proto << 32), Names.Constructor, Attr.Configurable, Of(f));
        }

        private static ulong FunctionConstructor(ulong f, ulong self, uint argc, Value[] a) =>
            Throw(EvalError, "Code generation from strings disallowed for this context");

        /* Moves the arguments by one register. */
        private static ulong FunctionCall(ulong f, ulong self, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            if (!IsCallable(self))
                return Throw(TypeError, "Function.prototype.call was called on " + Display(self) + ", which is not a function");
            argc &= ~IsNew;
            if (argc == 0)
                return Call(self, Undefined);
            if (argc <= 12)
                return ((delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong>)(ulong)AsObj(self << 32).Code)
                    (self, a0, argc - 1, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11);
            Obj rest = AsObj(Rest(1, argc, a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, more) << 32);
            return CallMany(self, a0, argc - 1, rest.Items);
        }

        /// <summary>The elements of an array-like object. Null after an exception.</summary>
        private static Obj ListOf(ulong v)
        {
            if (IsNullish(v))
                return NewArray(0, 0);
            if (!IsObject(v))
            {
                Throw(TypeError, "CreateListFromArrayLike called on non-object");
                return null;
            }
            uint n = ArrayLength(v);
            if (Pending != Undefined)
                return null;
            Obj list = NewArray(0, n);
            for (uint i = 0; i < n; i++)
            {
                ulong e = At(v, i);
                if (e == Exception)
                    return null;
                Push(list, e);
            }
            return list;
        }

        private static ulong FunctionApply(ulong self, ulong target, ulong arguments, ulong c)
        {
            if (!IsCallable(self))
                return Throw(TypeError, "Function.prototype.apply was called on " + Display(self) + ", which is not a function");
            Obj list = ListOf(arguments);
            return list == null ? Exception : list.Length == 0 ? Call(self, target) : CallMany(self, target, list.Length, list.Items);
        }

        private static ulong FunctionBind(ulong f, ulong self, uint argc, Value[] a)
        {
            if (!IsCallable(self))
                return Throw(TypeError, "Bind must be called on a function");
            uint bound = argc > 0 ? argc - 1 : 0;
            double length = 0;
            if (GetOwn(AsObj(self << 32), Names.Length))
            {
                ulong n = Get(self, Names.Length);
                if (n == Exception)
                    return n;
                if (IsNumber(n))
                    length = Math.Max(0.0, ToInteger(n) - bound);
            }
            ulong name = Get(self, Names.Name);
            if (name == Exception)
                return name;
            Fn b = NewRaw(Concat(Of("bound "), IsString(name) ? name : Empty),
                (ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, ulong, MemPtr, ulong>)&BoundEntry, 0);
            b.Type |= FnType.Bound | (IsConstructor(self) ? FnType.Constructor : 0);
            Obj target = AsObj(self << 32);
            if (target.Shape.Proto != FunctionProto)
                b.Shape = RootOf(target.Shape.Proto);
            b.Fields = self;
            b.Extra = a[0].V;
            b.Bound = new Value[bound];
            for (uint i = 0; i < bound; i++)
                b.Bound[i].V = a[i + 1].V;
            Complete(b);
            b.Slots[0].V = Of(length);
            return Of(b);
        }

        private static ulong BoundEntry(ulong f, ulong self, uint argc, ulong a0, ulong a1, ulong a2, ulong a3, ulong a4, ulong a5,
            ulong a6, ulong a7, ulong a8, ulong a9, ulong a10, ulong a11, MemPtr more)
        {
            Fn b = AsFn(f << 32);
            ulong newTarget = NewTarget;
            Obj given = AsObj(Rest(0, argc, a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, more) << 32);
            Obj all = NewArray(0, (uint)b.Bound.Length + given.Length);
            for (int i = 0; i < b.Bound.Length; i++)
                Push(all, b.Bound[i].V);
            for (uint i = 0; i < given.Length; i++)
                Push(all, given.Items[i].V);
            if ((argc & IsNew) != 0)
                return NewWithArray(b.Fields, newTarget == f ? b.Fields : newTarget, Of(all));
            return all.Length == 0 ? Call(b.Fields, b.Extra) : CallMany(b.Fields, b.Extra, all.Length, all.Items);
        }

        private static ulong FunctionToString(ulong self, ulong a, ulong b, ulong c)
        {
            if (!IsCallable(self))
                return Throw(TypeError, "Function.prototype.toString requires that 'this' be a Function");
            ulong name = AsFn(self << 32).Name;
            return Concat(Concat(Of("function "), IsString(name) ? name : Empty), Of("() { [native code] }"));
        }

        private static ulong HasInstance(ulong self, ulong v, ulong b, ulong c) => OrdinaryHasInstance(self, v);

        /* ---- Errors -------------------------------------------------------- */

        private static ulong errorConstructor;

        private static void CreateErrors()
        {
            string[] names = { "Error", "TypeError", "RangeError", "SyntaxError", "ReferenceError", "EvalError", "URIError", "AggregateError" };
            for (int i = 0; i < names.Length; i++)
            {
                ulong proto = NewProto(i == 0 ? ObjectProto : errorProtos[0].V);
                errorProtos[i].V = proto;
                ulong c = Constructor(names[i], &ErrorConstructor, i == AggregateError ? 2 : 1, proto);
                AsFn(c << 32).Extra = Of(i);
                if (i == 0)
                    errorConstructor = c;
                else
                    SetPrototype(AsObj(c << 32), errorConstructor);
                Append(AsObj(proto << 32), Names.Name, Attr.Hidden, Atom(names[i]));
                Append(AsObj(proto << 32), Names.Message, Attr.Hidden, Empty);
            }
            Method(errorProtos[0].V, "toString", &ErrorToString, 0);
            Method(errorConstructor, "isError", &ErrorIsError, 1);
        }

        private static ulong ErrorIsError(ulong self, ulong v, ulong b, ulong c) => Of(IsObject(v) && AsObj(v << 32).Kind == Kind.Error);

        private static ulong ErrorConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            if ((argc & IsNew) == 0)
                NewTarget = f;
            int type = (int)MathOps.DoubleOf(AsFn(f << 32).Extra);
            Obj o = Instance(new Obj(), Kind.Error, errorProtos[type].V);
            if (o == null)
                return Exception;
            uint at = type == AggregateError ? 1u : 0u;
            if (a[at].V != Undefined)
            {
                ulong message = ToStringOf(a[at].V);
                if (message == Exception)
                    return message;
                Append(o, Names.Message, Attr.Hidden, message);
            }
            ulong options = a[at + 1].V;
            if (IsObject(options) && Has(AsObj(options << 32), Names.Cause))
            {
                ulong cause = Get(options, Names.Cause);
                if (cause == Exception)
                    return cause;
                Append(o, Names.Cause, Attr.Hidden, cause);
            }
            if (type == AggregateError)
            {
                ulong list = Of(NewArray(0, 0));
                if (PushAll(list, a[0].V) == Exception)
                    return Exception;
                Append(o, Names.Errors, Attr.Hidden, list);
            }
            return Of(o);
        }

        private static ulong ErrorToString(ulong self, ulong a, ulong b, ulong c)
        {
            if (!IsObject(self))
                return Throw(TypeError, "Error.prototype.toString requires that 'this' be a JSReceiver");
            ulong name = Get(self, Names.Name);
            if (name == Exception)
                return name;
            name = name == Undefined ? Of("Error") : ToStringOf(name);
            if (name == Exception)
                return name;
            ulong message = Get(self, Names.Message);
            if (message == Exception)
                return message;
            message = message == Undefined ? Empty : ToStringOf(message);
            if (message == Exception)
                return message;
            if (AsStr(name << 32).Length == 0)
                return message;
            return AsStr(message << 32).Length == 0 ? name : Concat(Concat(name, Of(": ")), message);
        }

        /* ---- Symbol -------------------------------------------------------- */

        private static Obj registry; /* for Symbol.for */

        private static void CreateSymbol()
        {
            registry = NewObject(Null, Kind.Plain);
            SymbolProto = NewProto(ObjectProto);
            ulong c = Constructor("Symbol", &SymbolConstructor, 0, SymbolProto);
            Method(c, "for", &SymbolFor, 1);
            Method(c, "keyFor", &SymbolKeyFor, 1);
            Constant(c, "iterator", Names.Iterator);
            Constant(c, "asyncIterator", Names.AsyncIterator);
            Constant(c, "hasInstance", Names.HasInstance);
            Constant(c, "toPrimitive", Names.ToPrimitive);
            Constant(c, "toStringTag", Names.ToStringTag);
            Constant(c, "species", Names.Species);
            Constant(c, "isConcatSpreadable", Names.Spreadable);
            Method(SymbolProto, "toString", &SymbolToString, 0);
            Method(SymbolProto, "valueOf", &SymbolValueOf, 0);
            Getter_(SymbolProto, Atom("description"), &SymbolDescription);
            Method(SymbolProto, Names.ToPrimitive, &SymbolValueOf, 1);
            Change(AsObj(SymbolProto << 32), FindName(AsObj(SymbolProto << 32), Names.ToPrimitive), Attr.Configurable);
            Tag(SymbolProto, "Symbol");
        }

        private static ulong SymbolConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            if ((argc & IsNew) != 0)
                return Throw(TypeError, "Symbol is not a constructor");
            ulong d = a[0].V == Undefined ? Undefined : ToStringOf(a[0].V);
            return d == Exception ? d : Names.NewSymbol(d, false);
        }

        /* The value inside a Boolean, Number, String or Symbol object, or the value itself. Hole if it has another type. */
        private static ulong Unbox(ulong v, byte kind)
        {
            byte own = IsNumber(v) ? Kind.Number : IsString(v) ? Kind.String : IsSymbol(v) ? Kind.Symbol : v == True || v == False ? Kind.Boolean : Kind.Plain;
            if (own == kind)
                return v;
            return IsObject(v) && AsObj(v << 32).Kind == kind ? AsBoxed(v << 32).Primitive : Hole;
        }

        private static ulong WrongThis(string method, ulong self) => Throw(TypeError, method + " was called on incompatible receiver " + Display(self));

        private static ulong SymbolFor(ulong self, ulong key, ulong b, ulong c)
        {
            key = ToStringOf(key);
            if (key == Exception)
                return key;
            key = Of(Intern(AsStr(key << 32)));
            int at = FindName(registry, key);
            if (at >= 0)
                return registry.Slots[at].V;
            ulong s = Names.NewSymbol(key, false);
            Append(registry, key, Attr.All, s);
            return s;
        }

        private static ulong SymbolKeyFor(ulong self, ulong s, ulong b, ulong c)
        {
            if (!IsSymbol(s))
                return Throw(TypeError, Display(s) + " is not a symbol");
            ulong d = AsSym(s << 32).Description;
            int at = IsString(d) && AsStr(d << 32).IsAtom ? FindName(registry, d) : -1;
            return at >= 0 && registry.Slots[at].V == s ? d : Undefined;
        }

        private static ulong SymbolToString(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Symbol);
            return v == Hole ? WrongThis("Symbol.prototype.toString", self) : Of(SymbolText(v));
        }

        private static ulong SymbolValueOf(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Symbol);
            return v == Hole ? WrongThis("Symbol.prototype.valueOf", self) : v;
        }

        private static ulong SymbolDescription(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Symbol);
            return v == Hole ? WrongThis("get Symbol.prototype.description", self) : AsSym(v << 32).Description;
        }

        /* ---- Boolean ------------------------------------------------------- */

        private static void CreateBoolean()
        {
            BooleanProto = Of(NewBoxed(ObjectProto, Kind.Boolean, False));
            Constructor("Boolean", &BooleanConstructor, 1, BooleanProto);
            Method(BooleanProto, "toString", &BooleanToString, 0);
            Method(BooleanProto, "valueOf", &BooleanValueOf, 0);
        }

        private static Boxed NewBoxed(ulong proto, byte kind, ulong value)
        {
            Boxed b = new Boxed();
            b.Shape = RootOf(proto);
            b.Kind = kind;
            b.Primitive = value;
            return b;
        }

        /* `this` for new Boolean, Number and String. */
        private static ulong BoxedInstance(byte kind, ulong proto, ulong value)
        {
            Boxed b = new Boxed();
            b.Primitive = value;
            return Instance(b, kind, proto) == null ? Exception : Of(b);
        }

        private static ulong BooleanConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong v = Of(Truthy(a[0].V));
            return (argc & IsNew) == 0 ? v : BoxedInstance(Kind.Boolean, BooleanProto, v);
        }

        private static ulong BooleanToString(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Boolean);
            return v == Hole ? WrongThis("Boolean.prototype.toString", self) : ToStringOf(v);
        }

        private static ulong BooleanValueOf(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Boolean);
            return v == Hole ? WrongThis("Boolean.prototype.valueOf", self) : v;
        }

        /* ---- Iterators ----------------------------------------------------- */

        private static void CreateIterators()
        {
            IteratorProto = NewProto(ObjectProto);
            Method(IteratorProto, Names.Iterator, &ReturnSelf, 0);
            AsyncIteratorProto = NewProto(ObjectProto);
            Method(AsyncIteratorProto, Names.AsyncIterator, &ReturnSelf, 0);

            string[] tags = { "Array Iterator", "String Iterator", "Map Iterator", "Set Iterator" };
            int[] first = { 0, 3, 4, 7, 9 };
            for (int k = 0; k < 4; k++)
            {
                ulong proto = NewProto(IteratorProto);
                ulong next = Method(proto, "next", &CursorNext, 0);
                Tag(proto, tags[k]);
                for (int what = first[k]; what < first[k + 1]; what++)
                {
                    cursorProtos[what].V = proto;
                    cursorNext[what].V = next;
                }
            }

            /* Functions, their prototype, and what they return */
            GeneratorFunctionProto = NewProto(FunctionProto);
            GeneratorProto = NewProto(IteratorProto);
            generatorNext = Method(GeneratorProto, "next", &GeneratorNext, 1);
            Method(GeneratorProto, "return", &GeneratorReturn, 1);
            Method(GeneratorProto, "throw", &GeneratorThrow, 1);
            Tag(GeneratorProto, "Generator");
            Tag(GeneratorFunctionProto, "GeneratorFunction");
            KindConstructor("GeneratorFunction", GeneratorFunctionProto);
            Append(AsObj(GeneratorFunctionProto << 32), Names.Prototype, Attr.Configurable, GeneratorProto);
            Append(AsObj(GeneratorProto << 32), Names.Constructor, Attr.Configurable, GeneratorFunctionProto);

            AsyncGeneratorFunctionProto = NewProto(FunctionProto);
            AsyncGeneratorProto = NewProto(AsyncIteratorProto);
            Method(AsyncGeneratorProto, "next", &AsyncGeneratorNext, 1);
            Method(AsyncGeneratorProto, "return", &AsyncGeneratorReturn, 1);
            Method(AsyncGeneratorProto, "throw", &AsyncGeneratorThrow, 1);
            Tag(AsyncGeneratorProto, "AsyncGenerator");
            Tag(AsyncGeneratorFunctionProto, "AsyncGeneratorFunction");
            KindConstructor("AsyncGeneratorFunction", AsyncGeneratorFunctionProto);
            Append(AsObj(AsyncGeneratorFunctionProto << 32), Names.Prototype, Attr.Configurable, AsyncGeneratorProto);
            Append(AsObj(AsyncGeneratorProto << 32), Names.Constructor, Attr.Configurable, AsyncGeneratorFunctionProto);
        }
    }
}
