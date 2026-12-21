// The module sevm:host: syscalls of any host.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>Memory that a program gives to its host.</summary>
    public class HostBuffer : Obj
    {
        public byte[] Bytes;
    }

    public static unsafe partial class Rt
    {
        [SevmExport("js_host:syscall", Direct = true)] [SevmTagged] public static ulong HostSyscall;
        [SevmExport("js_host:syscallExists", Direct = true)] [SevmTagged] public static ulong HostSyscallExists;
        [SevmExport("js_host:createBuffer", Direct = true)] [SevmTagged] public static ulong HostCreateBuffer;
        [SevmTagged] private static ulong bufferProto;
        private const int MaxHostArguments = 8;

        [SevmReinterpret] private static extern HostBuffer AsBuffer(ulong pointer);

        [SevmSyscallExists] private static extern bool Exists(ulong ns, ulong fn);
        /* The instruction contains the number of arguments. */
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c, ulong d);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c, ulong d, ulong e);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c, ulong d, ulong e, ulong f);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c, ulong d, ulong e, ulong f, ulong g);
        [SevmSyscall] private static extern long Syscall(ulong ns, ulong fn, ulong a, ulong b, ulong c, ulong d, ulong e, ulong f, ulong g, ulong h);

        private static void CreateHost()
        {
            HostSyscall = Of(NewMany(Atom("syscall"), (ulong)(delegate*<ulong, ulong, uint, Value[], ulong>)&CallHost, 2));
            HostSyscallExists = Of(NewSimple(Atom("syscallExists"), (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&HasHost, 2));
            HostCreateBuffer = Of(NewSimple(Atom("createBuffer"), (ulong)(delegate*<ulong, ulong, ulong, ulong, ulong>)&CreateBuffer, 1));
            bufferProto = NewProto(ObjectProto);
            Getter_(bufferProto, Names.Length, &BufferLength);
            Method(bufferProto, "get", &BufferGet, 1);
            Method(bufferProto, "set", &BufferSet, 2);
            Method(bufferProto, "text", &BufferText, 2);
            Method(bufferProto, "write", &BufferWrite, 2);
            Tag(bufferProto, "Buffer");
        }

        /* A number that a syscall can have, or one that no host knows. */
        private static ulong HostNumber(ulong v)
        {
            double d = IsNumber(v) ? MathOps.DoubleOf(v) : -1;
            return d >= 0 && d <= 0xFFFF && MathOps.Floor(d) == d ? (ulong)d : 0x10000;
        }

        private static ulong HasHost(ulong self, ulong ns, ulong fn, ulong c) => Exists(HostNumber(ns), HostNumber(fn)) ? True : False;

        private static ulong CallHost(ulong f, ulong self, uint argc, Value[] a)
        {
            argc &= ~IsNew;
            ulong ns = HostNumber(a[0].V), fn = HostNumber(a[1].V);
            if (!Exists(ns, fn))
                return Throw(TypeError, "The host has no syscall " + Display(a[0].V) + ":" + Display(a[1].V));
            uint n = argc - 2;
            if (n > MaxHostArguments)
                return Throw(RangeError, "A syscall can have at most 8 arguments");
            ulong[] v = new ulong[MaxHostArguments];
            string[] texts = new string[MaxHostArguments]; /* they stay until the end of the call */
            for (uint i = 0; i < n; i++)
            {
                ulong e = a[i + 2].V;
                if (IsNumber(e))
                {
                    double d = MathOps.DoubleOf(e);
                    v[i] = d >= 9223372036854775808.0 ? (ulong)d : (ulong)(long)d;
                }
                else if (IsString(e))
                {
                    texts[i] = ToText(AsStr(e << 32));
                    v[i] = (ulong)Memory.DataOf(texts[i]);
                }
                else if (IsObject(e) && AsObj(e << 32).Kind == Kind.Buffer)
                    v[i] = (ulong)Memory.DataOf(AsBuffer(e << 32).Bytes);
                else if (e == True)
                    v[i] = 1;
                else if (e != False && !IsNullish(e))
                    return Throw(TypeError, "A syscall cannot get " + Display(e));
            }
            long r;
            switch (n)
            {
                case 0: r = Syscall(ns, fn); break;
                case 1: r = Syscall(ns, fn, v[0]); break;
                case 2: r = Syscall(ns, fn, v[0], v[1]); break;
                case 3: r = Syscall(ns, fn, v[0], v[1], v[2]); break;
                case 4: r = Syscall(ns, fn, v[0], v[1], v[2], v[3]); break;
                case 5: r = Syscall(ns, fn, v[0], v[1], v[2], v[3], v[4]); break;
                case 6: r = Syscall(ns, fn, v[0], v[1], v[2], v[3], v[4], v[5]); break;
                case 7: r = Syscall(ns, fn, v[0], v[1], v[2], v[3], v[4], v[5], v[6]); break;
                default: r = Syscall(ns, fn, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]); break;
            }
            return Of((double)r);
        }

        /* ---- Buffers ------------------------------------------------------- */

        private static ulong CreateBuffer(ulong self, ulong size, ulong b, ulong c)
        {
            double n = IsNumber(size) ? MathOps.DoubleOf(size) : -1;
            if (!(n >= 0 && n <= 0x40000000))
                return Throw(RangeError, "Invalid size of a buffer: " + Display(size));
            HostBuffer x = new HostBuffer();
            x.Shape = RootOf(bufferProto);
            x.Kind = Kind.Buffer;
            x.Bytes = new byte[(int)n];
            return Of(x);
        }

        private static byte[] BytesOf(ulong self)
        {
            if (IsObject(self) && AsObj(self << 32).Kind == Kind.Buffer)
                return AsBuffer(self << 32).Bytes;
            Throw(TypeError, Display(self) + " is not a buffer");
            return null;
        }

        private static ulong BufferLength(ulong self, ulong a, ulong b, ulong c)
        {
            byte[] x = BytesOf(self);
            return x == null ? Exception : Of(x.Length);
        }

        private static ulong BufferGet(ulong self, ulong i, ulong b, ulong c)
        {
            byte[] x = BytesOf(self);
            if (x == null)
                return Exception;
            double at = IsNumber(i) ? MathOps.DoubleOf(i) : -1;
            return at >= 0 && at < x.Length && MathOps.Floor(at) == at ? Of(x[(int)at]) : Undefined;
        }

        private static ulong BufferSet(ulong self, ulong i, ulong v, ulong c)
        {
            byte[] x = BytesOf(self);
            ulong n = x == null ? Exception : ToNumberValue(v);
            if (n == Exception)
                return n;
            double at = IsNumber(i) ? MathOps.DoubleOf(i) : -1;
            if (!(at >= 0 && at < x.Length && MathOps.Floor(at) == at))
                return Throw(RangeError, "Invalid index of a buffer: " + Display(i));
            x[(int)at] = (byte)ToInt32(MathOps.DoubleOf(n));
            return Undefined;
        }

        /* text(start = 0, end = length): from UTF-8 */
        private static ulong BufferText(ulong self, ulong from, ulong to, ulong c)
        {
            byte[] x = BytesOf(self);
            if (x == null)
                return Exception;
            uint n = (uint)x.Length, start = Position(from, n, 0), end = Position(to, n, n);
            return Pending != Undefined ? Exception : Of(FromUtf8(Memory.DataOf(x) + start, end > start ? end - start : 0));
        }

        /* write(text, at = 0): as UTF-8, as much as there is space for. Returns the number of bytes. */
        private static ulong BufferWrite(ulong self, ulong text, ulong at, ulong c)
        {
            byte[] x = BytesOf(self);
            text = x == null ? Exception : ToStringOf(text);
            if (text == Exception)
                return text;
            uint n = (uint)x.Length, start = Position(at, n, 0);
            if (Pending != Undefined)
                return Exception;
            string s = ToText(AsStr(text << 32));
            uint count = Math.Min((uint)s.Length, n - start);
            Memory.Copy(Memory.DataOf(s), Memory.DataOf(x) + start, count);
            return Of(count);
        }
    }
}
