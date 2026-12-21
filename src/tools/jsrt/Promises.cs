// Promises, the queue of jobs, and asynchronous functions.
using System;
using sevmciltcore;

namespace Js
{
    public class Promise : Obj
    {
        public const int Pending = 0, Fulfilled = 1, Rejected = 2;

        public int State;
        /// <summary>Somebody handles the rejection.</summary>
        public bool Handled;
        [SevmTagged] public ulong Result = Rt.Undefined;
        public Reaction First, Last;
    }

    /// <summary>What happens when a promise has its result.</summary>
    public class Reaction
    {
        [SevmTagged] public ulong OnFulfilled = Rt.Undefined;
        [SevmTagged] public ulong OnRejected = Rt.Undefined;
        /// <summary>Gets the result of the function. With other classes than Promise, the two functions of it do.</summary>
        public Promise Derived;
        [SevmTagged] public ulong Resolve = Rt.Undefined;
        [SevmTagged] public ulong Reject = Rt.Undefined;
        /// <summary>An asynchronous function that goes on, instead of all above.</summary>
        public Coroutine Waiting;
        public Reaction Next;
    }

    /// <summary>A running asynchronous function, or the body of an asynchronous generator.</summary>
    public class Coroutine
    {
        public MemPtr Resume, State;
        public Promise Promise;
        public Gen Generator;
    }

    /// <summary>A normal iterator for asynchronous code.</summary>
    public class Wrapper : Obj
    {
        public Iteration Inner;
    }

    public class Job
    {
        public Reaction Reaction;
        public bool Failed;
        [SevmTagged] public ulong Value;
        /* Or: calls the `then` of an object */
        [SevmTagged] public ulong Then;
        public Promise Promise;
        /* Or: a function without arguments */
        [SevmTagged] public ulong Function;
        public Job Next;
    }

    public static unsafe partial class Rt
    {
        [SevmReinterpret] private static extern Promise AsPromise(ulong pointer);

        [SevmTagged] public static ulong PromiseProto, PromiseConstructor;
        private static Shape promiseShape;

        /* ---- Jobs ---------------------------------------------------------- */

        private static Job firstJob, lastJob;

        private static void AddJob(Job j)
        {
            if (firstJob == null)
                firstJob = j;
            else
                lastJob.Next = j;
            lastJob = j;
        }

        /* Rejected promises that nothing has handled when all jobs are done. */
        private static List unhandled = new List();

        /// <summary>Runs all jobs. Gives 0, or an unhandled error as an exception.</summary>
        [SevmExport("js_run_jobs", Direct = true)]
        public static ulong RunJobs()
        {
            while (firstJob != null)
            {
                Job j = firstJob;
                firstJob = j.Next;
                if (j.Function != 0)
                {
                    if (Call(j.Function, Undefined) == Exception)
                        return Exception;
                }
                else if (j.Reaction != null)
                    React(j.Reaction, j.Failed, j.Value);
                else
                {
                    Value[] f = ResolvingFunctions(j.Promise);
                    if (Call2(j.Then, j.Value, f[0].V, f[1].V) == Exception)
                        Call1(f[1].V, Undefined, Catch());
                }
            }
            for (int i = 0; i < unhandled.Count; i++)
            {
                Promise p = AsPromise(unhandled[i] << 32);
                if (!p.Handled)
                {
                    unhandled = new List();
                    return Throw(p.Result);
                }
            }
            if (unhandled.Count > 0)
                unhandled = new List();
            return 0;
        }

        private static void React(Reaction r, bool failed, ulong value)
        {
            if (r.Waiting != null)
            {
                RunCoroutine(r.Waiting, failed ? ModeThrow : ModeNext, value);
                return;
            }
            ulong f = failed ? r.OnRejected : r.OnFulfilled;
            if (f != Undefined)
            {
                value = Call1(f, Undefined, value);
                failed = value == Exception;
                if (failed)
                    value = Catch();
            }
            if (r.Derived != null)
            {
                if (failed)
                    Reject(r.Derived, value);
                else
                    Resolve(r.Derived, value);
            }
            else if (r.Resolve != Undefined && Call1(failed ? r.Reject : r.Resolve, Undefined, value) == Exception)
                Catch();
        }

        /* ---- States -------------------------------------------------------- */

        public static Promise NewPromise()
        {
            Promise p = new Promise();
            p.Shape = promiseShape;
            p.Kind = Kind.Promise;
            return p;
        }

        private static void Settle(Promise p, int state, ulong value)
        {
            if (p.State != Promise.Pending)
                return;
            p.State = state;
            p.Result = value;
            Reaction r = p.First;
            p.First = p.Last = null;
            if (state == Promise.Rejected && !p.Handled)
                unhandled.Add(Of(p));
            for (; r != null; r = r.Next)
                AddReaction(p, r);
        }

        private static void AddReaction(Promise p, Reaction r)
        {
            Job j = new Job();
            j.Reaction = r;
            j.Failed = p.State == Promise.Rejected;
            j.Value = p.Result;
            AddJob(j);
        }

        public static void Reject(Promise p, ulong error) => Settle(p, Promise.Rejected, error);

        /// <summary>Gives a promise its value. Another promise, or an object with `then`, first gives its own.</summary>
        public static void Resolve(Promise p, ulong value)
        {
            if (value == Of(p))
            {
                Reject(p, NewError(TypeError, Of("Chaining cycle detected for promise #<Promise>")));
                return;
            }
            if (!IsObject(value))
            {
                Settle(p, Promise.Fulfilled, value);
                return;
            }
            ulong then = Get(value, Names.Then);
            if (then == Exception)
                Reject(p, Catch());
            else if (!IsCallable(then))
                Settle(p, Promise.Fulfilled, value);
            else
            {
                Job j = new Job();
                j.Then = then;
                j.Value = value;
                j.Promise = p;
                AddJob(j);
            }
        }

        private static void Then(Promise p, Reaction r)
        {
            p.Handled = true;
            if (p.State != Promise.Pending)
                AddReaction(p, r);
            else
            {
                if (p.First == null)
                    p.First = r;
                else
                    p.Last.Next = r;
                p.Last = r;
            }
        }

        /* The functions that a program gets. Only the first call of the two counts: they share an object. */
        private static Value[] ResolvingFunctions(Promise p)
        {
            Obj shared = NewArray(0, 1);
            shared.Items[0].V = Of(p);
            Value[] f = new Value[2];
            for (int i = 0; i < 2; i++)
            {
                Fn fn = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ResolveOrReject, 1);
                fn.Extra = Of(shared);
                fn.Fields = Of(i);
                f[i].V = Of(fn);
            }
            return f;
        }

        private static ulong ResolveOrReject(ulong f, ulong self, uint argc, ulong value)
        {
            Fn fn = AsFn(f << 32);
            Obj shared = AsObj(fn.Extra << 32);
            ulong p = shared.Items[0].V;
            if (p == Hole)
                return Undefined;
            shared.Items[0].V = Hole;
            if ((argc & ~IsNew) == 0)
                value = Undefined;
            if (fn.Fields == 0)
                Resolve(AsPromise(p << 32), value);
            else
                Reject(AsPromise(p << 32), value);
            return Undefined;
        }

        /* ---- Asynchronous functions ---------------------------------------- */

        /// <summary>The promise for a value, as `await` needs it. Null after an exception.</summary>
        public static Promise PromiseFor(ulong v)
        {
            if (IsObject(v) && AsObj(v << 32).Kind == Kind.Promise)
            {
                ulong c = Get(v, Names.Constructor);
                if (c == Exception)
                    return null;
                if (c == PromiseConstructor)
                    return AsPromise(v << 32);
            }
            Promise p = NewPromise();
            Resolve(p, v);
            return p;
        }

        /// <summary>What an asynchronous function returns. Runs it up to its first `await`.</summary>
        [SevmExport("js_async", Direct = true)]
        public static ulong StartAsync(MemPtr resume, MemPtr state)
        {
            Coroutine c = new Coroutine();
            c.Resume = resume;
            c.State = state;
            c.Promise = NewPromise();
            RunCoroutine(c, ModeNext, Undefined);
            return Of(c.Promise);
        }

        /// <summary>The same if its parameters have failed.</summary>
        [SevmExport("js_async_failed", Direct = true)]
        public static ulong FailedAsync()
        {
            Promise p = NewPromise();
            Reject(p, Catch());
            return Of(p);
        }

        private static void RunCoroutine(Coroutine c, int mode, ulong value)
        {
            while (true)
            {
                ulong r = RunCode(c.Resume, c.State, mode, value);
                if (r != Exception && resumeKind == KindAwait)
                {
                    Promise p = PromiseFor(r);
                    if (p == null)
                    {
                        mode = ModeThrow;
                        value = Catch();
                        continue;
                    }
                    Reaction reaction = new Reaction();
                    reaction.Waiting = c;
                    Then(p, reaction);
                    return;
                }
                if (c.Generator != null)
                {
                    AfterStep(c.Generator, r);
                    return;
                }
                if (r == Exception)
                    Reject(c.Promise, Catch());
                else
                    Resolve(c.Promise, r);
                return;
            }
        }

        /// <summary>import(): a promise. The code of the module runs as a job: ulong Load().</summary>
        [SevmExport("js_import", Direct = true)]
        public static ulong Import(MemPtr load)
        {
            Fn f = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong>)&LoadModule, 0);
            f.Extra = Of((ulong)load >> 32);
            f.Fields = Of((uint)(ulong)load);
            Promise start = NewPromise();
            Resolve(start, Of(f));
            Reaction r = new Reaction();
            r.OnFulfilled = Of(f);
            r.Derived = NewPromise();
            Then(start, r);
            return Of(r.Derived);
        }

        private static ulong LoadModule(ulong f, ulong self, uint argc) =>
            ((delegate*<ulong>)((ulong)MathOps.DoubleOf(AsFn(f << 32).Extra) << 32 | (ulong)MathOps.DoubleOf(AsFn(f << 32).Fields)))();

        /* ---- Asynchronous generators --------------------------------------- */

        private static ulong Enqueue(ulong self, int mode, ulong value)
        {
            Promise p = NewPromise();
            if (!IsObject(self) || AsObj(self << 32).Kind != Kind.AsyncGenerator)
            {
                Reject(p, NewError(TypeError, Of("method called on incompatible receiver " + Display(self))));
                return Of(p);
            }
            Gen g = AsGen(self << 32);
            Request r = new Request();
            r.Mode = mode;
            r.Value = value;
            r.Promise = Of(p);
            if (g.First == null)
                g.First = r;
            else
                g.Last.Next = r;
            g.Last = r;
            if (g.Status != Gen.Running)
                RunQueue(g);
            return Of(p);
        }

        /* Handles calls until the generator runs or waits. */
        private static void RunQueue(Gen g)
        {
            while (g.First != null)
            {
                Request r = g.First;
                if (g.Status == Gen.Start && r.Mode != ModeNext)
                    g.Status = Gen.Done;
                if (g.Status != Gen.Done)
                {
                    g.Status = Gen.Running;
                    Coroutine c = new Coroutine();
                    c.Generator = g;
                    c.Resume = g.Resume;
                    c.State = g.State;
                    RunCoroutine(c, r.Mode, r.Value);
                    return;
                }
                if (r.Mode == ModeReturn)
                {
                    /* Waits for the value */
                    g.Status = Gen.Running;
                    Promise p = PromiseFor(r.Value);
                    if (p == null)
                    {
                        g.Status = Gen.Done;
                        g.First = r.Next;
                        Reject(AsPromise(r.Promise << 32), Catch());
                        continue;
                    }
                    Reaction reaction = new Reaction();
                    reaction.OnFulfilled = Of(QueueFunction(g, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ReturnReady));
                    reaction.OnRejected = Of(QueueFunction(g, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ReturnFailed));
                    Then(p, reaction);
                    return;
                }
                g.First = r.Next;
                if (r.Mode == ModeThrow)
                    Reject(AsPromise(r.Promise << 32), r.Value);
                else
                    Resolve(AsPromise(r.Promise << 32), Result(Undefined, true));
            }
        }

        private static Fn QueueFunction(Gen g, ulong code)
        {
            Fn f = NewRaw(Empty, code, 1);
            f.Extra = Of(g);
            return f;
        }

        private static ulong ReturnReady(ulong f, ulong self, uint argc, ulong value) => EndReturn(AsGen(AsFn(f << 32).Extra << 32), value, false);
        private static ulong ReturnFailed(ulong f, ulong self, uint argc, ulong value) => EndReturn(AsGen(AsFn(f << 32).Extra << 32), value, true);

        private static ulong EndReturn(Gen g, ulong value, bool failed)
        {
            Request r = g.First;
            g.First = r.Next;
            g.Status = Gen.Done;
            if (failed)
                Reject(AsPromise(r.Promise << 32), value);
            else
                Resolve(AsPromise(r.Promise << 32), Result(value, true));
            RunQueue(g);
            return Undefined;
        }

        private static void AfterStep(Gen g, ulong v)
        {
            Request r = g.First;
            Promise p = AsPromise(r.Promise << 32);
            g.First = r.Next;
            bool done = resumeKind == KindReturn;
            g.Status = done ? Gen.Done : Gen.Waiting;
            if (v == Exception)
                Reject(p, Catch());
            else
                Resolve(p, Result(v, done));
            RunQueue(g);
        }

        private static ulong AsyncGeneratorNext(ulong self, ulong v, ulong b, ulong c) => Enqueue(self, ModeNext, v);
        private static ulong AsyncGeneratorThrow(ulong self, ulong v, ulong b, ulong c) => Enqueue(self, ModeThrow, v);
        private static ulong AsyncGeneratorReturn(ulong self, ulong v, ulong b, ulong c) => Enqueue(self, ModeReturn, v);

        /* ---- for await ----------------------------------------------------- */

        /// <summary>Starts an asynchronous iteration.</summary>
        [SevmExport("js_async_iterate", Direct = true)]
        public static ulong AsyncIterate(ulong v)
        {
            ulong method = IsNullish(v) ? Undefined : Get(v, Names.AsyncIterator);
            if (method == Exception)
                return method;
            if (IsNullish(method))
            {
                Iteration normal = Iterate(v);
                return normal == null ? Exception : OfBlock(IterationOf(Of(NewWrapper(normal))));
            }
            if (!IsCallable(method))
                return Throw(TypeError, DisplayValue(v) + " is not async iterable");
            ulong iterator = Call(method, v);
            if (iterator == Exception)
                return iterator;
            Iteration it = IterationOf(iterator);
            return it == null ? Exception : OfBlock(it);
        }

        /* An asynchronous iterator around a normal one: each result waits for its value. */
        [SevmTagged] private static ulong wrapperProto;
        [SevmReinterpret] private static extern Wrapper AsWrapper(ulong pointer);

        private static Wrapper NewWrapper(Iteration inner)
        {
            if (wrapperProto == 0)
            {
                wrapperProto = NewProto(AsyncIteratorProto);
                Method(wrapperProto, "next", &WrapperNext, 1);
                Method(wrapperProto, "return", &WrapperReturn, 1);
                Method(wrapperProto, "throw", &WrapperThrow, 1);
            }
            Wrapper w = new Wrapper();
            w.Shape = RootOf(wrapperProto);
            w.Inner = inner;
            return w;
        }

        private static ulong Failed()
        {
            Promise p = NewPromise();
            Reject(p, Catch());
            return Of(p);
        }

        private static ulong WrapperNext(ulong self, ulong v, ulong b, ulong c)
        {
            Iteration it = AsWrapper(self << 32).Inner;
            return WaitForValue(it, IsCallable(it.NextMethod) ? Call1(it.NextMethod, it.Iterator, v) : Throw(TypeError, Display(it.NextMethod) + " is not a function"), true);
        }

        private static ulong WrapperReturn(ulong self, ulong v, ulong b, ulong c)
        {
            Iteration it = AsWrapper(self << 32).Inner;
            ulong f = Get(it.Iterator, Names.Return);
            if (f != Exception && IsNullish(f))
            {
                Promise p = NewPromise();
                Resolve(p, Result(v, true));
                return Of(p);
            }
            return WaitForValue(it, f == Exception ? f : Call1(f, it.Iterator, v), false);
        }

        private static ulong WrapperThrow(ulong self, ulong v, ulong b, ulong c)
        {
            Iteration it = AsWrapper(self << 32).Inner;
            ulong f = Get(it.Iterator, Names.Throw);
            if (f != Exception && IsNullish(f))
            {
                if (Close(it) != Exception)
                    Throw(TypeError, "The iterator does not provide a 'throw' method");
                return Failed();
            }
            return WaitForValue(it, f == Exception ? f : Call1(f, it.Iterator, v), true);
        }

        private static ulong WaitForValue(Iteration it, ulong r, bool closes)
        {
            if (r == Exception)
                return Failed();
            if (!IsObject(r))
            {
                Throw(TypeError, "Iterator result " + Display(r) + " is not an object");
                return Failed();
            }
            ulong done = Get(r, Names.Done);
            ulong value = done == Exception ? done : Get(r, Names.Value);
            if (value == Exception)
                return Failed();
            bool ended = Truthy(done);
            Promise p = PromiseFor(value);
            if (p == null)
            {
                if (!ended && closes)
                    CloseQuietly(it);
                return Failed();
            }
            Reaction reaction = new Reaction();
            reaction.Derived = NewPromise();
            Fn ready = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ValueReady, 1);
            ready.Extra = ended ? True : False;
            reaction.OnFulfilled = Of(ready);
            if (!ended && closes)
            {
                Fn failed = NewRaw(Empty, (ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&ValueFailed, 1);
                failed.Extra = OfBlock(it);
                reaction.OnRejected = Of(failed);
            }
            Then(p, reaction);
            return Of(reaction.Derived);
        }

        private static ulong ValueReady(ulong f, ulong self, uint argc, ulong value) => Result(value, AsFn(f << 32).Extra == True);

        private static ulong ValueFailed(ulong f, ulong self, uint argc, ulong error)
        {
            Throw(error);
            CloseQuietly(AsIteration(AsFn(f << 32).Extra << 32));
            return Exception;
        }

        /// <summary>A call of `next`, whose result compiled code waits for.</summary>
        [SevmExport("js_async_next", Direct = true)]
        public static ulong AsyncNext(ulong iteration)
        {
            Iteration it = AsIteration(iteration << 32);
            ulong r = IsCallable(it.NextMethod) ? Call(it.NextMethod, it.Iterator) : Throw(TypeError, Display(it.NextMethod) + " is not a function");
            if (r == Exception)
                it.Done = true;
            return r;
        }

        /// <summary>The value from the result after the wait. Hole at the end.</summary>
        [SevmExport("js_async_value", Direct = true)]
        public static ulong AsyncValue(ulong iteration, ulong r)
        {
            Iteration it = AsIteration(iteration << 32);
            r = ValueOfResult(r);
            if (r == Hole || r == Exception)
                it.Done = true;
            return r;
        }

        /// <summary>Calls `return` when a loop ends early. The code waits for the result, unless it is Hole.</summary>
        [SevmExport("js_async_close", Direct = true)]
        public static ulong AsyncClose(ulong iteration)
        {
            Iteration it = AsIteration(iteration << 32);
            if (it.Done)
                return Hole;
            it.Done = true;
            ulong f = Get(it.Iterator, Names.Return);
            return f == Exception ? f : IsNullish(f) ? Hole : Call(f, it.Iterator);
        }

        /// <summary>What `return` of an asynchronous iterator gave has to be an object.</summary>
        [SevmExport("js_check_object", Direct = true)]
        public static ulong CheckObject(ulong r) => IsObject(r) ? r : Throw(TypeError, Display(r) + " is not an object");
    }
}
