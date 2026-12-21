// The class Promise. How promises work is in Promises.cs.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>A new promise of any class, with its functions.</summary>
    public class Capability
    {
        [SevmTagged] public ulong Promise = Rt.Undefined;
        [SevmTagged] public ulong Resolve = Rt.Undefined;
        [SevmTagged] public ulong Reject = Rt.Undefined;
    }

    public static unsafe partial class Rt
    {
        [SevmReinterpret] private static extern ulong Bits(Capability c);
        [SevmReinterpret] private static extern Capability AsCapability(ulong pointer);

        private static void CreatePromise()
        {
            ulong p = PromiseProto = NewProto(ObjectProto);
            promiseShape = RootOf(p);
            ulong c = PromiseConstructor = Constructor("Promise", &PromiseConstruct, 1, p);
            Getter_(c, Names.Species, &ReturnSelf);
            Method(c, "all", &PromiseAll, 1);
            Method(c, "allSettled", &PromiseAllSettled, 1);
            Method(c, "any", &PromiseAny, 1);
            Method(c, "race", &PromiseRace, 1);
            Method(c, "reject", &PromiseReject, 1);
            Method(c, "resolve", &PromiseResolve, 1);
            Method(c, "try", &PromiseTry, 1);
            Method(c, "withResolvers", &PromiseWithResolvers, 0);
            Method(p, "catch", &PromiseCatch, 1);
            Method(p, "finally", &PromiseFinally, 1);
            Method(p, "then", &PromiseThen, 2);
            Tag(p, "Promise");
            Method(Global, "queueMicrotask", &QueueMicrotask, 1);
        }

        private static ulong QueueMicrotask(ulong self, ulong f, ulong b, ulong c)
        {
            if (!IsCallable(f))
                return Throw(TypeError, "The \"callback\" argument must be of type function. Received " + Display(f));
            Job j = new Job();
            j.Function = f;
            AddJob(j);
            return Undefined;
        }

        private static ulong PromiseConstruct(ulong f, ulong self, uint argc, Value[] a)
        {
            if ((argc & IsNew) == 0)
                return Throw(TypeError, "Promise constructor cannot be invoked without 'new'");
            if (!IsCallable(a[0].V))
                return Throw(TypeError, "Promise resolver " + Display(a[0].V) + " is not a function");
            Promise p = new Promise();
            if (Instance(p, Kind.Promise, PromiseProto) == null)
                return Exception;
            Value[] r = ResolvingFunctions(p);
            if (Call2(a[0].V, Undefined, r[0].V, r[1].V) == Exception)
                Call1(r[1].V, Undefined, Catch());
            return Of(p);
        }

        /* ---- One promise --------------------------------------------------- */

        private static ulong TakeFunctions(ulong f, ulong self, uint argc, ulong resolve, ulong reject)
        {
            Capability c = AsCapability(AsFn(f << 32).Extra << 32);
            if (c.Resolve != Undefined || c.Reject != Undefined)
                return Throw(TypeError, "Promise executor has already been invoked with non-undefined arguments");
            c.Resolve = (argc & ~IsNew) > 0 ? resolve : Undefined;
            c.Reject = (argc & ~IsNew) > 1 ? reject : Undefined;
            return Undefined;
        }

        /// <summary>Null after an exception.</summary>
        private static Capability NewCapability(ulong type)
        {
            Capability c = new Capability();
            if (type == PromiseConstructor)
            {
                Promise p = NewPromise();
                Value[] r = ResolvingFunctions(p);
                c.Promise = Of(p);
                c.Resolve = r[0].V;
                c.Reject = r[1].V;
                return c;
            }
            if (!IsConstructor(type))
            {
                Throw(TypeError, "PromiseResolve called on non-object");
                return null;
            }
            Fn f = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong, ulong>)&TakeFunctions, 2);
            f.Extra = (ulong)BlockTag << 48 | Bits(c) >> 32;
            c.Promise = New1(type, Of(f));
            if (c.Promise == Exception)
                return null;
            if (!IsCallable(c.Resolve) || !IsCallable(c.Reject))
            {
                Throw(TypeError, "Promise resolve or reject function is not callable");
                return null;
            }
            return c;
        }

        private static ulong PromiseResolve(ulong self, ulong v, ulong b, ulong c)
        {
            if (!IsObject(self))
                return Throw(TypeError, "PromiseResolve called on non-object");
            if (IsObject(v) && AsObj(v << 32).Kind == Kind.Promise)
            {
                ulong type = Get(v, Names.Constructor);
                if (type == self || type == Exception)
                    return type == self ? v : type;
            }
            Capability p = NewCapability(self);
            return p == null || Call1(p.Resolve, Undefined, v) == Exception ? Exception : p.Promise;
        }

        private static ulong PromiseReject(ulong self, ulong v, ulong b, ulong c)
        {
            Capability p = NewCapability(self);
            return p == null || Call1(p.Reject, Undefined, v) == Exception ? Exception : p.Promise;
        }

        private static ulong PromiseTry(ulong self, ulong f, ulong b, ulong c)
        {
            Capability p = NewCapability(self);
            if (p == null)
                return Exception;
            ulong r = Call(f, Undefined);
            r = r == Exception ? Call1(p.Reject, Undefined, Catch()) : Call1(p.Resolve, Undefined, r);
            return r == Exception ? r : p.Promise;
        }

        private static ulong PromiseWithResolvers(ulong self, ulong a, ulong b, ulong c)
        {
            Capability p = NewCapability(self);
            if (p == null)
                return Exception;
            Obj o = NewObject();
            Append(o, Atom("promise"), Attr.All, p.Promise);
            Append(o, Names.Resolve, Attr.All, p.Resolve);
            Append(o, Names.Reject, Attr.All, p.Reject);
            return Of(o);
        }

        /* The class for new promises that follow this one. */
        private static ulong PromiseSpecies(ulong promise)
        {
            ulong type = Get(promise, Names.Constructor);
            if (type == Exception || type == PromiseConstructor)
                return type;
            if (type == Undefined)
                return PromiseConstructor;
            if (!IsObject(type))
                return Throw(TypeError, "The .constructor property is not an object");
            type = Get(type, Names.Species);
            return IsNullish(type) ? PromiseConstructor : type;
        }

        private static ulong PromiseThen(ulong self, ulong onFulfilled, ulong onRejected, ulong c)
        {
            if (!IsObject(self) || AsObj(self << 32).Kind != Kind.Promise)
                return Throw(TypeError, "Method Promise.prototype.then called on incompatible receiver " + Display(self));
            ulong type = PromiseSpecies(self);
            if (type == Exception)
                return type;
            Reaction r = new Reaction();
            r.OnFulfilled = IsCallable(onFulfilled) ? onFulfilled : Undefined;
            r.OnRejected = IsCallable(onRejected) ? onRejected : Undefined;
            ulong result;
            if (type == PromiseConstructor)
            {
                r.Derived = NewPromise();
                result = Of(r.Derived);
            }
            else
            {
                Capability p = NewCapability(type);
                if (p == null)
                    return Exception;
                r.Resolve = p.Resolve;
                r.Reject = p.Reject;
                result = p.Promise;
            }
            Then(AsPromise(self << 32), r);
            return result;
        }

        private static ulong CallThen(ulong promise, ulong a, ulong b)
        {
            ulong then = Get(promise, Names.Then);
            return then == Exception ? then : Call2(then, promise, a, b);
        }

        private static ulong PromiseCatch(ulong self, ulong f, ulong b, ulong c) => CallThen(self, Undefined, f);

        /* The functions of `finally` have it in Extra, the class in Home, and in Fields whether the promise was rejected. */
        private static ulong FinallyFunction(ulong f, ulong type, bool rejected)
        {
            Fn fn = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&FinallyEntry, 1);
            fn.Extra = f;
            fn.Home = type;
            fn.Fields = Of(rejected);
            return Of(fn);
        }

        private static ulong PromiseFinally(ulong self, ulong f, ulong b, ulong c)
        {
            if (!IsObject(self))
                return Throw(TypeError, "Promise.prototype.finally called on a non-object");
            ulong type = PromiseSpecies(self);
            if (type == Exception)
                return type;
            return IsCallable(f) ? CallThen(self, FinallyFunction(f, type, false), FinallyFunction(f, type, true)) : CallThen(self, f, f);
        }

        private static ulong FinallyEntry(ulong f, ulong self, uint argc, ulong v)
        {
            Fn fn = AsFn(f << 32);
            ulong r = Call(fn.Extra, Undefined);
            if (r == Exception)
                return r;
            ulong p = PromiseResolve(fn.Home, r, 0, 0);
            if (p == Exception)
                return p;
            Fn after = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong>)&FinallyResult, 0);
            after.Extra = (argc & ~IsNew) > 0 ? v : Undefined;
            after.Fields = fn.Fields;
            return CallThen(p, Of(after), Undefined);
        }

        private static ulong FinallyResult(ulong f, ulong self, uint argc) =>
            AsFn(f << 32).Fields == True ? Throw(AsFn(f << 32).Extra) : AsFn(f << 32).Extra;

        /* ---- Several promises ---------------------------------------------- */

        private const int AllValues = 0, AllSettled = 1, AnyValue = 2, Race = 3;

        private static ulong PromiseAll(ulong self, ulong items, ulong b, ulong c) => Combine(self, items, AllValues);
        private static ulong PromiseAllSettled(ulong self, ulong items, ulong b, ulong c) => Combine(self, items, AllSettled);
        private static ulong PromiseAny(ulong self, ulong items, ulong b, ulong c) => Combine(self, items, AnyValue);
        private static ulong PromiseRace(ulong self, ulong items, ulong b, ulong c) => Combine(self, items, Race);

        /* The functions of one call share an array: how many results are missing, the function for the end, the results. */
        private static ulong Combine(ulong type, ulong items, int what)
        {
            Capability p = NewCapability(type);
            if (p == null)
                return Exception;
            Iteration it = null;
            ulong resolve = Get(type, Names.Resolve);
            if (resolve != Exception && !IsCallable(resolve))
                resolve = Throw(TypeError, "Promise resolve or reject function is not callable");
            if (resolve != Exception)
                it = Iterate(items);
            if (it == null)
                return RejectWithPending(p);
            Obj values = NewArray(0, 0), shared = NewArray(0, 3);
            Push(shared, Of(1));
            Push(shared, what == AnyValue ? p.Reject : p.Resolve);
            Push(shared, Of(values));
            for (uint i = 0; ; i++)
            {
                ulong v = Next(it);
                if (v == Exception)
                    return RejectWithPending(p);
                if (v == Hole)
                    break;
                if (what != Race)
                {
                    Push(values, Undefined);
                    shared.Items[0].V = Of(MathOps.DoubleOf(shared.Items[0].V) + 1);
                }
                ulong next = Call1(resolve, type, v);
                ulong ok = what == Race || what == AnyValue ? p.Resolve : Element(shared, i, what == AllSettled ? 1 : 0, null);
                ulong bad = what == Race || what == AllValues ? p.Reject
                    : what == AllSettled ? Element(shared, i, 2, AsFn(ok << 32).Bound) : Element(shared, i, 3, null);
                if (next == Exception || CallThen(next, ok, bad) == Exception)
                {
                    CloseQuietly(it);
                    return RejectWithPending(p);
                }
            }
            return what != Race && CountDown(shared, what == AnyValue) == Exception ? RejectWithPending(p) : p.Promise;
        }

        private static ulong RejectWithPending(Capability p) => Call1(p.Reject, Undefined, Catch()) == Exception ? Exception : p.Promise;

        /* `mode`: 0 value, 1 fulfilled, 2 rejected, 3 error. The two functions of an element share the mark that it is done. */
        private static ulong Element(Obj shared, uint index, int mode, Value[] mark)
        {
            Fn f = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ElementReady, 1);
            f.Extra = Of(shared);
            f.Home = Of(index);
            f.Fields = Of(mode);
            f.Bound = mark != null ? mark : new Value[1];
            return Of(f);
        }

        private static ulong ElementReady(ulong f, ulong self, uint argc, ulong v)
        {
            Fn fn = AsFn(f << 32);
            if (fn.Bound[0].V != 0)
                return Undefined;
            fn.Bound[0].V = True;
            if ((argc & ~IsNew) == 0)
                v = Undefined;
            Obj shared = AsObj(fn.Extra << 32);
            int mode = (int)MathOps.DoubleOf(fn.Fields);
            if (mode == 1 || mode == 2)
            {
                Obj o = NewObject();
                Append(o, Names.Status, Attr.All, mode == 1 ? Names.Fulfilled : Names.Rejected);
                Append(o, mode == 1 ? Names.Value : Names.Reason, Attr.All, v);
                v = Of(o);
            }
            AsObj(shared.Items[2].V << 32).Items[(int)MathOps.DoubleOf(fn.Home)].V = v;
            return CountDown(shared, mode == 3);
        }

        private static ulong CountDown(Obj shared, bool any)
        {
            double left = MathOps.DoubleOf(shared.Items[0].V) - 1;
            shared.Items[0].V = Of(left);
            if (left > 0)
                return Undefined;
            ulong r = shared.Items[2].V;
            if (any)
            {
                r = NewError(AggregateError, Of("All promises were rejected"));
                Append(AsObj(r << 32), Names.Errors, Attr.Hidden, shared.Items[2].V);
            }
            return Call1(shared.Items[1].V, Undefined, r);
        }
    }
}
