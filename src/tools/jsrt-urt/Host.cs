// console and timers in sevm-urt. All that knows JavaScript values is in jsrt.
using System;
using sevmciltcore;

namespace Js.Urt
{
    public class Timer
    {
        public int Id;
        public long Due;
        public long Repeat;     /* 0: only once */
        [SevmTagged] public ulong Function;
        [SevmTagged] public ulong Arguments;
        public Timer Next;
    }

    public static unsafe class Host
    {
        private const ulong Undefined = 0xFFF9000000000000, Null = Undefined | 1, True = Undefined | 3, Exception = 0xFFFA000000000000;

        /* ---- Imports ------------------------------------------------------- */

        [SevmImport("jsrt", "js_start")] private static extern void Start();
        [SevmImport("jsrt", "js_from_text")] private static extern ulong FromText(MemPtr utf8, uint bytes);
        [SevmImport("jsrt", "js_to_text")] private static extern MemPtr ToText(ulong v);
        [SevmImport("jsrt", "js_format")] private static extern ulong Format(ulong arguments);
        [SevmImport("jsrt", "js_inspect")] private static extern ulong Inspect(ulong v, int depth);
        [SevmImport("jsrt", "js_host_function")] private static extern ulong NewFunction(ulong name, MemPtr code, int parameters);
        [SevmImport("jsrt", "js_object")] private static extern ulong NewObject();
        [SevmImport("jsrt", "js_array")] private static extern ulong NewArray(uint space);
        [SevmImport("jsrt", "js_push")] private static extern void Push(ulong array, ulong value);
        [SevmImport("jsrt", "js_get")] private static extern ulong Get(ulong target, ulong key);
        [SevmImport("jsrt", "js_set")] private static extern ulong Set(ulong target, ulong key, ulong value);
        [SevmImport("jsrt", "js_to_number")] private static extern ulong ToNumber(ulong v);
        [SevmImport("jsrt", "js_truthy")] private static extern bool Truthy(ulong v);
        [SevmImport("jsrt", "js_call_array")] private static extern ulong Call(ulong f, ulong self, ulong array);
        [SevmImport("jsrt", "js_throw_type")] private static extern ulong ThrowType(ulong message);
        [SevmImport("jsrt", "js_catch")] private static extern ulong Catch();
        [SevmImport("jsrt", "js_run_jobs")] private static extern ulong RunJobs();
        [SevmImport("jsrt", "js_seed")] private static extern void Seed(ulong seed);
        [SevmImport("jsrt", "js_global")] [SevmTagged] public static ulong Global;

        [SevmSyscall(0x0002, 0x02)] private static extern long Write(int fd, MemPtr buf, long len);
        [SevmSyscall(0x0005, 0x01)] private static extern long ClockGettime(int clock, MemPtr outNs);
        [SevmSyscall(0x0005, 0x03)] private static extern long Nanosleep(long ns);

        /* ---- Start --------------------------------------------------------- */

        private static bool started;

        private static ulong Text(string s) => FromText(Memory.DataOf(s), (uint)s.Length);

        private static void Function(ulong target, string name, delegate*<ulong, ulong> code, int parameters)
        {
            ulong key = Text(name);
            Set(target, key, NewFunction(key, (MemPtr)(ulong)code, parameters));
        }

        [SevmExport("js_urt_start")]
        public static void Initialise()
        {
            if (started)
                return;
            started = true;
            Start();
            Seed((ulong)Now(0));
            ulong console = NewObject();
            Function(console, "log", &Log, 0);
            Function(console, "info", &Log, 0);
            Function(console, "debug", &Log, 0);
            Function(console, "warn", &Warn, 0);
            Function(console, "error", &Warn, 0);
            Function(console, "trace", &Warn, 0);
            Function(console, "dir", &Dir, 0);
            Function(console, "assert", &Assert, 0);
            Function(console, "group", &Group, 0);
            Function(console, "groupEnd", &GroupEnd, 0);
            Function(Global, "setTimeout", &SetTimeout, 2);
            Function(Global, "setInterval", &SetInterval, 2);
            Function(Global, "setImmediate", &SetImmediate, 1);
            Function(Global, "clearTimeout", &ClearTimer, 1);
            Function(Global, "clearInterval", &ClearTimer, 1);
            Function(Global, "clearImmediate", &ClearTimer, 1);
            Set(Global, Text("console"), console);
            ulong performance = NewObject();
            origin = turn = Now(1);
            Function(performance, "now", &PerformanceNow, 0);
            Set(Global, Text("performance"), performance);
        }

        private static long origin;

        /* Milliseconds since the start, with the resolution of the clock. */
        private static ulong PerformanceNow(ulong arguments) => MathOps.BitsOf((Now(1) - origin) / 1e6);

        /* ---- console -------------------------------------------------------- */

        private static int indentation;

        private static void WriteAll(int fd, MemPtr p, long length)
        {
            while (length > 0)
            {
                long n = Write(fd, p, length);
                if (n == -4 || n == -11)
                    continue; /* EINTR, EAGAIN */
                if (n < 0)
                    return; /* a closed output is no error, as in Node.js */
                p = p + n;
                length -= n;
            }
        }

        /* One call for the text and the line break. The text is that of js_to_text: uint length, UTF-8. */
        private static void Line(int fd, MemPtr text)
        {
            uint length = Memory.LoadUInt32(text), lines = 1;
            text += 4;
            for (uint i = 0; i < length; i++)
                if (Memory.LoadByte(text + i) == (byte)'\n')
                    lines++;
            byte[] all = new byte[length + lines * (uint)indentation + 1];
            uint at = 0, start = 0;
            for (uint i = 0; i <= length; i++)
            {
                if (i < length && Memory.LoadByte(text + i) != (byte)'\n')
                    continue;
                for (int k = 0; k < indentation; k++)
                    all[at++] = (byte)' ';
                Memory.Copy(text + start, Memory.DataOf(all) + at, i - start);
                at += i - start;
                all[at++] = (byte)'\n';
                start = i + 1;
            }
            WriteAll(fd, Memory.DataOf(all), at);
        }

        private static ulong Print(int fd, ulong arguments)
        {
            ulong text = Format(arguments);
            if (text == Exception)
                return text;
            Line(fd, ToText(text));
            return Undefined;
        }

        private static ulong Log(ulong arguments) => Print(1, arguments);
        private static ulong Warn(ulong arguments) => Print(2, arguments);

        private static ulong Argument(ulong arguments, double i) => Get(arguments, MathOps.BitsOf(i));

        private static ulong Dir(ulong arguments)
        {
            ulong text = Inspect(Argument(arguments, 0), 2);
            if (text == Exception)
                return text;
            Line(1, ToText(text));
            return Undefined;
        }

        private static uint LengthOf(ulong arguments) => (uint)MathOps.DoubleOf(Get(arguments, Text("length")));

        private static ulong Assert(ulong arguments)
        {
            if (Truthy(Argument(arguments, 0)))
                return Undefined;
            ulong rest = NewArray(0);
            uint n = LengthOf(arguments);
            Push(rest, Text(n > 1 ? "Assertion failed:" : "Assertion failed"));
            for (uint i = 1; i < n; i++)
                Push(rest, Argument(arguments, i));
            return Print(2, rest);
        }

        private static ulong Group(ulong arguments)
        {
            ulong r = LengthOf(arguments) > 0 ? Print(1, arguments) : Undefined;
            indentation += 2;
            return r;
        }

        private static ulong GroupEnd(ulong arguments)
        {
            indentation = indentation < 2 ? 0 : indentation - 2;
            return Undefined;
        }

        /* ---- Timers --------------------------------------------------------- */

        /* In the order in which they are due. */
        private static Timer first;
        private static Timer firstImmediate, lastImmediate;
        /* The time for new timers: when the current turn of the loop began. So the order of timers that start together
         * depends only on their delay, however slow the machine is. Node.js does the same. */
        private static long turn;
        private static int lastId;
        private static readonly long[] time = new long[1];

        private static long Now(int clock)
        {
            ClockGettime(clock, Memory.DataOf(time));
            return time[0];
        }

        private static ulong Add(ulong arguments, bool repeats)
        {
            ulong f = Argument(arguments, 0);
            if (f >> 48 != 0xFFFD)
                return ThrowType(Text("The \"callback\" argument must be of type function."));
            ulong wait = ToNumber(Argument(arguments, 1));
            if (wait == Exception)
                return wait;
            double ms = MathOps.DoubleOf(wait);
            if (!(ms >= 1 && ms <= 2147483647))
                ms = 1;
            Timer t = NewTimer(arguments, f, 2);
            long ns = (long)ms * 1000000;
            t.Repeat = repeats ? ns : 0;
            Schedule(t, ns);
            return MathOps.BitsOf((double)t.Id);
        }

        private static Timer NewTimer(ulong arguments, ulong f, uint skip)
        {
            Timer t = new Timer();
            t.Id = ++lastId;
            t.Function = f;
            t.Arguments = NewArray(0);
            uint n = LengthOf(arguments);
            for (uint i = skip; i < n; i++)
                Push(t.Arguments, Argument(arguments, i));
            return t;
        }

        private static void Schedule(Timer t, long ns)
        {
            t.Due = turn + ns;
            if (first == null || t.Due < first.Due)
            {
                t.Next = first;
                first = t;
                return;
            }
            Timer before = first;
            while (before.Next != null && before.Next.Due <= t.Due)
                before = before.Next;
            t.Next = before.Next;
            before.Next = t;
        }

        private static ulong SetTimeout(ulong arguments) => Add(arguments, false);
        private static ulong SetInterval(ulong arguments) => Add(arguments, true);

        private static ulong SetImmediate(ulong arguments)
        {
            ulong f = Argument(arguments, 0);
            if (f >> 48 != 0xFFFD)
                return ThrowType(Text("The \"callback\" argument must be of type function."));
            Timer t = NewTimer(arguments, f, 1);
            if (firstImmediate == null)
                firstImmediate = t;
            else
                lastImmediate.Next = t;
            lastImmediate = t;
            return MathOps.BitsOf((double)t.Id);
        }

        private static ulong ClearTimer(ulong arguments)
        {
            ulong v = Argument(arguments, 0);
            if (v >= Undefined)
                return Undefined;
            double id = MathOps.DoubleOf(v);
            for (Timer t = first; t != null; t = t.Next)
                if (t.Id == id)
                    t.Id = 0;
            for (Timer t = firstImmediate; t != null; t = t.Next)
                if (t.Id == id)
                    t.Id = 0;
            if (running != null && running.Id == id)
                running.Id = 0;
            return Undefined;
        }

        private static Timer running;

        /* False after an exception. */
        private static bool Run(Timer t)
        {
            if (t.Id == 0)
                return true;
            running = t;
            bool ok = Call(t.Function, Undefined, t.Arguments) != Exception && RunJobs() != Exception;
            running = null;
            if (ok && t.Repeat != 0 && t.Id != 0)
                Schedule(t, t.Repeat);
            return ok;
        }

        /// <summary>Runs until nothing is left to wait for. Gives the exception mark if one was not caught.</summary>
        [SevmExport("js_urt_loop")]
        public static ulong Loop()
        {
            if (RunJobs() == Exception)
                return Exception;
            while (first != null || firstImmediate != null)
            {
                /* All that is due now; what these start waits for the next turn. */
                turn = Now(1);
                while (first != null && first.Due <= turn)
                {
                    Timer t = first;
                    first = t.Next;
                    t.Next = null;
                    if (!Run(t))
                        return Exception;
                }
                Timer i = firstImmediate;
                firstImmediate = lastImmediate = null;
                for (; i != null; i = i.Next)
                    if (!Run(i))
                        return Exception;
                /* Timers that were cleared need no wait. */
                while (first != null && first.Id == 0)
                    first = first.Next;
                if (first != null && firstImmediate == null)
                {
                    long wait = first.Due - Now(1);
                    if (wait > 0)
                        Nanosleep(wait);
                }
            }
            return 0;
        }

        [SevmExport("js_urt_uncaught")]
        public static void Uncaught()
        {
            ulong v = Catch();
            ulong text = Inspect(v, 2);
            if (text == Exception)
            {
                Catch();
                text = Text("an object without a text");
            }
            indentation = 0;
            byte[] intro = new byte[9];
            Memory.Copy(Memory.DataOf("Uncaught "), Memory.DataOf(intro), 9);
            WriteAll(2, Memory.DataOf(intro), 9);
            Line(2, ToText(text));
        }
    }
}
