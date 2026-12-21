// What compiled code calls for literals, classes, destructuring and modules.
// A result can be the exception mark, unless the comment says that the function cannot throw.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        [SevmReinterpret] private static extern ulong Bits(MemPtr p);
        [SevmReinterpret] private static extern MemPtr ToPtr(ulong bits);

        /* ---- Objects and arrays -------------------------------------------- */

        /// <summary>{}. Cannot throw.</summary>
        [SevmExport("js_object", Direct = true)]
        public static ulong NewObjectValue() => Of(NewObject());

        /// <summary>[] with space for this many elements. Cannot throw.</summary>
        [SevmExport("js_array", Direct = true)]
        public static ulong NewArrayValue(uint space) => Of(NewArray(0, space));

        /// <summary>Adds an element, or a hole. Cannot throw.</summary>
        [SevmExport("js_push", Direct = true)]
        public static void PushValue(ulong array, ulong value) => Push(AsObj(array << 32), value);

        /// <summary>All values of an iterable, for spread.</summary>
        [SevmExport("js_push_all", Direct = true)]
        public static ulong PushAll(ulong array, ulong iterable)
        {
            Iteration it = Iterate(iterable);
            if (it == null)
                return Exception;
            Obj to = AsObj(array << 32);
            while (true)
            {
                ulong v = Next(it);
                if (v == Hole)
                    return Undefined;
                if (v == Exception)
                    return v;
                Push(to, v);
            }
        }

        /// <summary>A property of a literal whose name is known. Cannot throw.</summary>
        [SevmExport("js_define_name", Direct = true)]
        public static void DefineName(ulong target, ulong key, ulong value)
        {
            Obj o = AsObj(target << 32);
            if (IsNumber(key) || FindName(o, key) >= 0)
                Define(o, key, value);
            else
                Append(o, key, Attr.All, value);
        }

        [SevmExport("js_define", Direct = true)]
        public static ulong DefineValue(ulong target, ulong key, ulong value)
        {
            key = ToKey(key);
            if (key == Exception)
                return key;
            Define(AsObj(target << 32), key, value);
            return Undefined;
        }

        /// <summary>`__proto__: value` in a literal. Other values than an object or null do nothing. Cannot throw.</summary>
        [SevmExport("js_set_prototype", Direct = true)]
        public static void SetPrototype(ulong target, ulong proto)
        {
            if (IsObject(proto) || proto == Null)
                AsObj(target << 32).Shape = RootOf(proto);
        }

        /// <summary>The key of a computed member, converted once.</summary>
        [SevmExport("js_to_key", Direct = true)]
        public static ulong ToKeyValue(ulong v) => ToKey(v);

        /// <summary>Gives a function a name that depends on a key. Cannot throw.</summary>
        [SevmExport("js_name_function", Direct = true)]
        public static void NameFunction(ulong function, ulong key)
        {
            if (!IsObject(function) || AsObj(function << 32).Kind != Kind.Function)
                return;
            Fn f = AsFn(function << 32);
            if (f.Name == 0)
                f.Name = NameFrom(key, null);
        }

        private static ulong NameFrom(ulong key, string prefix)
        {
            ulong name;
            if (IsSymbol(key))
            {
                ulong d = AsSym(key << 32).Description;
                name = d == Undefined ? Empty : AsSym(key << 32).IsPrivate ? d : Concat(Concat(Of("["), d), Of("]"));
            }
            else
                name = KeyToValue(key);
            return prefix == null ? name : Concat(Of(prefix), name);
        }

        public const int Method_ = 0, Getter = 1, Setter = 2, Enumerable = 4;

        /// <summary>A method, getter or setter of a class or a literal. `kind` is one of the above. The key is one that
        /// js_to_key returned. Cannot throw, except for a second property `prototype` of a class.</summary>
        [SevmExport("js_method", Direct = true)]
        public static ulong AddMethod(ulong target, ulong key, ulong function, int kind)
        {
            Fn f = AsFn(function << 32);
            Obj o = AsObj(target << 32);
            f.Home = target;
            int what = kind & 3;
            f.Name = NameFrom(key, what == Getter ? "get " : what == Setter ? "set " : null);
            int attributes = (kind & Enumerable) != 0 ? Attr.All : Attr.Hidden;
            if (key == Names.Prototype && o.Kind == Kind.Function)
                return Throw(TypeError, "Classes may not have a static property named 'prototype'");
            if (what == Method_)
                Define(o, key, function, attributes);
            else
                DefineAccessor(o, key, function, what == Setter, attributes);
            return Undefined;
        }

        /// <summary>{...source}</summary>
        [SevmExport("js_copy_properties", Direct = true)]
        public static ulong CopyProperties(ulong target, ulong source)
        {
            if (IsNullish(source))
                return Undefined;
            source = ToObject(source);
            Obj from = AsObj(source << 32), to = AsObj(target << 32);
            List keys = OwnKeys(from, KeyStrings | KeySymbols);
            for (int i = 0; i < keys.Count; i++)
            {
                if (!GetOwn(from, keys[i]) || (ownAttributes & Attr.Enumerable) == 0)
                    continue;
                ulong v = Read(ownValue, source);
                if (v == Exception)
                    return v;
                Define(to, keys[i], v);
            }
            return Undefined;
        }

        /// <summary>The rest in `{ a, b, ...rest } = source`. The keys that it does not get are in an array.</summary>
        [SevmExport("js_object_rest", Direct = true)]
        public static ulong ObjectRest(ulong source, ulong without)
        {
            source = ToObject(source);
            if (source == Exception)
                return source;
            Obj from = AsObj(source << 32), to = NewObject(), skip = AsObj(without << 32);
            List keys = OwnKeys(from, KeyStrings | KeySymbols);
            for (int i = 0; i < keys.Count; i++)
            {
                bool wanted = true;
                for (uint k = 0; k < skip.Length && wanted; k++)
                    wanted = skip.Items[k].V != keys[i];
                if (!wanted || !GetOwn(from, keys[i]) || (ownAttributes & Attr.Enumerable) == 0)
                    continue;
                ulong v = Read(ownValue, source);
                if (v == Exception)
                    return v;
                Define(to, keys[i], v);
            }
            return Of(to);
        }

        /// <summary>For a pattern that reads nothing: undefined and null are still errors.</summary>
        [SevmExport("js_require_object", Direct = true)]
        public static ulong RequireObject(ulong v) =>
            IsNullish(v) ? Throw(TypeError, "Cannot destructure '" + Display(v) + "' as it is " + Display(v) + ".") : v;

        [SevmExport("js_for_in", Direct = true)]
        public static ulong ForIn(ulong v)
        {
            ulong keys = ForInKeys(v);
            Iteration it = new Iteration();
            it.Array = AsObj(keys << 32);
            it.Source = v;
            return OfBlock(it);
        }

        /// <summary>The object with the texts of a tagged template. Cannot throw.</summary>
        [SevmExport("js_template", Direct = true)]
        public static ulong Template(ulong cooked, ulong raw)
        {
            Obj c = AsObj(cooked << 32), r = AsObj(raw << 32);
            Freeze(r, true);
            Append(c, Names.Raw, 0, raw);
            Freeze(c, true);
            return cooked;
        }

        /* ---- Names --------------------------------------------------------- */

        /// <summary>A property of the global object that must exist.</summary>
        [SevmExport("js_get_global", Direct = true)]
        public static ulong GetGlobal(ulong name)
        {
            Obj g = AsObj(Global << 32);
            int at = FindName(g, name);
            if (at >= 0)
                return Read(g.Slots[at].V, Global);
            return Has(g, name) ? Get(Global, name) : NotDefined(name);
        }

        [SevmExport("js_set_global", Direct = true)]
        public static ulong SetGlobal(ulong name, ulong value) =>
            Has(AsObj(Global << 32), name) ? Set(Global, name, value) : NotDefined(name);

        private static ulong NotDefined(ulong name) => Throw(ReferenceError, Display(name) + " is not defined");

        [SevmExport("js_typeof_global", Direct = true)]
        public static ulong TypeOfGlobal(ulong name)
        {
            ulong v = Get(Global, name);
            return v == Exception ? v : TypeOf(v);
        }

        public const int ErrorUninitialised = 0, ErrorConstant = 1, ErrorNotCallable = 2, ErrorNoSuper = 3, ErrorSuperTwice = 4,
            ErrorNotConstructor = 5, ErrorDerivedResult = 6, ErrorClassCall = 7, ErrorDeleteSuper = 8;

        /// <summary>Throws an error that compiled code found. `text` is a name or the source text of an expression.</summary>
        [SevmExport("js_error", Direct = true)]
        public static ulong Error(int what, ulong text)
        {
            string s = IsString(text) ? ToText(AsStr(text << 32)) : "";
            switch (what)
            {
                case ErrorUninitialised: return Throw(ReferenceError, "Cannot access '" + s + "' before initialization");
                case ErrorConstant: return Throw(TypeError, "Assignment to constant variable.");
                case ErrorNotCallable: return Throw(TypeError, s + " is not a function");
                case ErrorNoSuper: return Throw(ReferenceError, "Must call super constructor in derived class before accessing 'this' or returning from derived constructor");
                case ErrorSuperTwice: return Throw(ReferenceError, "Super constructor may only be called once");
                case ErrorNotConstructor: return Throw(TypeError, s + " is not a constructor");
                case ErrorDerivedResult: return Throw(TypeError, "Derived constructors may only return object or undefined");
                case ErrorClassCall: return Throw(TypeError, "Class constructor " + s + " cannot be invoked without 'new'");
                default: return Throw(ReferenceError, "Unsupported reference to 'super'");
            }
        }

        /* ---- Classes ------------------------------------------------------- */

        /// <summary>A class from its constructor. `parent` is Hole if there is no `extends`.</summary>
        [SevmExport("js_class", Direct = true)]
        public static ulong NewClass(ulong constructor, ulong parent)
        {
            Fn f = AsFn(constructor << 32);
            ulong proto = ObjectProto;
            if (parent != Hole)
            {
                if (parent == Null)
                    proto = Null;
                else
                {
                    if (!IsConstructor(parent))
                        return Throw(TypeError, "Class extends value " + Display(parent) + " is not a constructor or null");
                    proto = Get(parent, Names.Prototype);
                    if (proto == Exception)
                        return proto;
                    if (!IsObject(proto) && proto != Null)
                        return Throw(TypeError, "Class extends value does not have valid prototype property " + Display(proto));
                    f.Shape = RootOf(parent);
                }
            }
            Obj p = NewObject(proto, Kind.Plain);
            Complete(f);
            Append(f, Names.Prototype, 0, Of(p));
            Append(p, Names.Constructor, Attr.Hidden, constructor);
            f.Home = Of(p);
            return constructor;
        }

        /// <summary>The object with the methods of a class. Cannot throw.</summary>
        [SevmExport("js_prototype", Direct = true)]
        public static ulong PrototypeOf(ulong constructor) => AsFn(constructor << 32).Home;

        /// <summary>Where `super` looks in a private method. Cannot throw.</summary>
        [SevmExport("js_set_home", Direct = true)]
        public static void SetHome(ulong function, ulong home) => AsFn(function << 32).Home = home;

        /// <summary>A function that is not visible to programs: initialises objects, or the class itself. Cannot throw.</summary>
        [SevmExport("js_set_fields", Direct = true)]
        public static void SetFields(ulong constructor, ulong function)
        {
            Fn f = AsFn(constructor << 32);
            f.Fields = function;
            AsFn(function << 32).Home = f.Home;
        }

        [SevmExport("js_static_fields", Direct = true)]
        public static ulong RunStatics(ulong constructor, ulong function)
        {
            AsFn(function << 32).Home = constructor;
            return Call(function, constructor);
        }

        /// <summary>Runs the initialisers of fields for a new object.</summary>
        [SevmExport("js_fields", Direct = true)]
        public static ulong InitFields(ulong constructor, ulong self) => Call(AsFn(constructor << 32).Fields, self);

        /// <summary>The target of super(…).</summary>
        [SevmExport("js_super_constructor", Direct = true)]
        public static ulong SuperConstructor(ulong function)
        {
            ulong p = AsObj(function << 32).Shape.Proto;
            return IsConstructor(p) ? p : Throw(TypeError, "Super constructor " + Display(p) + " of anonymous class is not a constructor");
        }

        [SevmExport("js_super_get", Direct = true)]
        public static ulong SuperGet(ulong function, ulong key, ulong self)
        {
            key = ToKey(key);
            if (key == Exception)
                return key;
            ulong p = AsObj(AsFn(function << 32).Home << 32).Shape.Proto;
            return p == Null ? Throw(TypeError, "Cannot read properties of null (reading '" + Display(key) + "')") : GetFor(p, key, self);
        }

        [SevmExport("js_super_set", Direct = true)]
        public static ulong SuperSet(ulong function, ulong key, ulong self, ulong value)
        {
            key = ToKey(key);
            if (key == Exception)
                return key;
            for (ulong p = AsObj(AsFn(function << 32).Home << 32).Shape.Proto; p != Null; p = AsObj(p << 32).Shape.Proto)
            {
                if (!GetOwn(AsObj(p << 32), key))
                    continue;
                if ((ownAttributes & Attr.Accessor) == 0)
                    break;
                ulong setter = AsAccessor(ownValue << 32).Set;
                if (setter == Undefined)
                    return Throw(TypeError, "Cannot set property " + Display(key) + " of " + DisplayObject(self) + " which has only a getter");
                return Call1(setter, self, value) == Exception ? Exception : Undefined;
            }
            if (!IsObject(self))
                return Throw(TypeError, "Cannot create property '" + Display(key) + "'");
            if (GetOwn(AsObj(self << 32), key) || (AsObj(self << 32).Flags & Flag.Fixed) != 0)
                return Set(self, key, value);
            Define(AsObj(self << 32), key, value);
            return Undefined;
        }

        /* ---- Private names ------------------------------------------------- */

        /// <summary>A new private name of a class. Cannot throw.</summary>
        [SevmExport("js_private_name", Direct = true)]
        public static ulong NewPrivateName(ulong text) => Names.NewSymbol(text, true);

        /// <summary>`#name in value`</summary>
        [SevmExport("js_private_has", Direct = true)]
        public static ulong HasPrivate(ulong target, ulong name) =>
            IsObject(target) ? Of(FindName(AsObj(target << 32), name) >= 0) : Throw(TypeError, "Cannot use 'in' operator to search for '" + PrivateText(name) + "' in " + Display(target));

        private static string PrivateText(ulong name) => ToText(AsStr(AsSym(name << 32).Description << 32));

        /// <summary>Adds a field, method, getter or setter to a new object. `kind` is as in js_method, 3 for a field.</summary>
        [SevmExport("js_private_add", Direct = true)]
        public static ulong AddPrivate(ulong target, ulong name, ulong value, int kind)
        {
            Obj o = AsObj(target << 32);
            int at = FindName(o, name);
            bool half = at >= 0 && kind != 3 && kind != Method_ && (AttributesAt(o, at) & Attr.Accessor) != 0
                && (kind == Getter ? AsAccessor(o.Slots[at].V << 32).Get : AsAccessor(o.Slots[at].V << 32).Set) == Undefined;
            if (at >= 0 && !half)
                return Throw(TypeError, "Cannot initialize " + PrivateText(name) + " twice on the same object");
            if (kind == 3)
                Append(o, name, Attr.Private | Attr.Writable, value);
            else if (kind == Method_)
                Append(o, name, Attr.Private, value);
            else
            {
                Accessor a = half ? AsAccessor(o.Slots[at].V << 32) : new Accessor();
                if (kind == Getter)
                    a.Get = value;
                else
                    a.Set = value;
                if (!half)
                    Append(o, name, Attr.Private | Attr.Accessor, (ulong)BlockTag << 48 | Bits(a) >> 32);
            }
            return Undefined;
        }

        [SevmExport("js_private_get", Direct = true)]
        public static ulong GetPrivate(ulong target, ulong name)
        {
            int at = IsObject(target) ? FindName(AsObj(target << 32), name) : -1;
            if (at < 0)
                return Throw(TypeError, "Cannot read private member " + PrivateText(name) + " from an object whose class did not declare it");
            ulong slot = AsObj(target << 32).Slots[at].V;
            if (slot >> 48 == BlockTag && AsAccessor(slot << 32).Get == Undefined)
                return Throw(TypeError, "'" + PrivateText(name) + "' was defined without a getter");
            return Read(slot, target);
        }

        [SevmExport("js_private_set", Direct = true)]
        public static ulong SetPrivate(ulong target, ulong name, ulong value)
        {
            int at = IsObject(target) ? FindName(AsObj(target << 32), name) : -1;
            if (at < 0)
                return Throw(TypeError, "Cannot write private member " + PrivateText(name) + " to an object whose class did not declare it");
            Obj o = AsObj(target << 32);
            int attributes = AttributesAt(o, at);
            if ((attributes & Attr.Accessor) != 0)
            {
                ulong setter = AsAccessor(o.Slots[at].V << 32).Set;
                if (setter == Undefined)
                    return Throw(TypeError, "'" + PrivateText(name) + "' was defined without a setter");
                return Call1(setter, target, value) == Exception ? Exception : Undefined;
            }
            if ((attributes & Attr.Writable) == 0)
                return Throw(TypeError, "Private method '" + PrivateText(name) + "' is not writable");
            o.Slots[at].V = value;
            return Undefined;
        }

        /* ---- Scopes and modules -------------------------------------------- */

        [SevmSyscall(0x00F0, 0x01)] private static extern MemPtr GcAlloc(MemPtr layout, ulong size);
        [SevmSyscall(0x00F0, 0x08)] private static extern void GcAddRoots(MemPtr address, MemPtr layout);

        /// <summary>A new block with the same variables, for the next turn of a loop. Cannot throw.</summary>
        [SevmExport("js_copy_scope", Direct = true)]
        public static MemPtr CopyScope(MemPtr scope, MemPtr layout, uint size)
        {
            MemPtr copy = GcAlloc(layout, size);
            if (Memory.IsNull(copy))
                OutOfMemory();
            Memory.Copy(scope, copy, size);
            return copy;
        }

        [SevmExport("js_out_of_memory", Direct = true)]
        public static void NoMemory() => OutOfMemory();

        /// <summary>The object of `import * as name`. Cannot throw.</summary>
        [SevmExport("js_namespace", Direct = true)]
        public static ulong NewNamespace()
        {
            Obj o = NewObject(Null, Kind.Namespace);
            Append(o, Names.ToStringTag, 0, Names.Module);
            return Of(o);
        }

        /// <summary>An export in a namespace: the address of its variable. These come in the order of their names. Cannot throw.</summary>
        [SevmExport("js_namespace_add", Direct = true)]
        public static void AddExport(ulong space, ulong name, MemPtr cell)
        {
            Accessor a = new Accessor();
            a.Cell = cell;
            a.CellName = name;
            Append(AsObj(space << 32), name, Attr.Enumerable | Attr.Accessor, (ulong)BlockTag << 48 | Bits(a) >> 32);
        }

        [SevmExport("js_namespace_done", Direct = true)]
        public static void FinishNamespace(ulong space) => AsObj(space << 32).Flags |= Flag.Fixed;
    }
}
