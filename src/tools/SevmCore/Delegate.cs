using sevmciltcore;

namespace System
{
    public delegate void Action();
    public delegate TResult Func<out TResult>();
    public delegate void Action<in T>(T obj);
    public delegate TResult Func<in T, out TResult>(T arg);
    public delegate void Action<in T1, in T2>(T1 arg1, T2 arg2);
    public delegate TResult Func<in T1, in T2, out TResult>(T1 arg1, T2 arg2);
    public delegate void Action<in T1, in T2, in T3>(T1 arg1, T2 arg2, T3 arg3);
    public delegate TResult Func<in T1, in T2, in T3, out TResult>(T1 arg1, T2 arg2, T3 arg3);
    public delegate void Action<in T1, in T2, in T3, in T4>(T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public delegate TResult Func<in T1, in T2, in T3, in T4, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, in T16>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, in T16, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16);

    public delegate bool Predicate<in T>(T obj);
    public delegate int Comparison<in T>(T x, T y);
    public delegate TOutput Converter<in TInput, out TOutput>(TInput input);

    public class EventArgs
    {
        public static readonly EventArgs Empty = new EventArgs();
    }

    public delegate void EventHandler(object sender, EventArgs e);
    public delegate void EventHandler<TEventArgs>(object sender, TEventArgs e);

    /// <summary>
    /// A call of a delegate is `method(target, arguments)`. The transpiler makes such a method for everything that has
    /// another form, such as a static one. A delegate for several methods has itself as target, and a method of its type
    /// that calls all of them.
    /// </summary>
    public abstract class Delegate
    {
        internal object target;
        internal IntPtr method;
        internal Delegate[] list;

        /* The transpiler sets the fields without it. */
        internal Delegate(object target, IntPtr method, Delegate[] list)
        {
            this.target = target;
            this.method = method;
            this.list = list;
        }

        /// <summary>A delegate of the same type for several methods. The transpiler writes it for every type.</summary>
        internal virtual Delegate MakeList(Delegate[] methods) => null;

        [SevmReinterpret] private static extern ulong Number(IntPtr p);

        /// <summary>The object of the last method, or null for a static one.</summary>
        public object Target => list != null ? list[list.Length - 1].Target : target;

        public virtual Delegate[] GetInvocationList()
        {
            if (list == null)
                return new Delegate[] { this };
            var result = new Delegate[list.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = list[i];
            return result;
        }

        private bool SameType(Delegate other) => (ulong)Memory.LoadMemPtr(Memory.AddressOf(this)) == (ulong)Memory.LoadMemPtr(Memory.AddressOf(other));

        public static Delegate Combine(Delegate a, Delegate b)
        {
            if ((object)a == null)
                return b;
            if ((object)b == null)
                return a;
            if (!a.SameType(b))
                throw new ArgumentException("Delegates must be of the same type.");
            int first = a.list == null ? 1 : a.list.Length;
            var all = new Delegate[first + (b.list == null ? 1 : b.list.Length)];
            for (int i = 0; i < all.Length; i++)
                all[i] = i < first ? a.Part(i) : b.Part(i - first);
            return a.MakeList(all);
        }

        private Delegate Part(int i) => list == null ? this : list[i];

        public static Delegate Combine(params Delegate[] delegates)
        {
            Delegate result = null;
            if (delegates != null)
                foreach (Delegate d in delegates)
                    result = Combine(result, d);
            return result;
        }

        /// <summary>Without the last occurrence of the methods of `value`, one after the other.</summary>
        public static Delegate Remove(Delegate source, Delegate value)
        {
            if ((object)source == null || (object)value == null)
                return source;
            if (!source.SameType(value))
                throw new ArgumentException("Delegates must be of the same type.");
            int all = source.list == null ? 1 : source.list.Length, count = value.list == null ? 1 : value.list.Length;
            for (int at = all - count; at >= 0; at--)
            {
                int same = 0;
                while (same < count && source.Part(at + same).Equals(value.Part(same)))
                    same++;
                if (same < count)
                    continue;
                if (all == count)
                    return null;
                if (all == count + 1)
                    return source.Part(at == 0 ? all - 1 : 0);
                var rest = new Delegate[all - count];
                for (int i = 0; i < rest.Length; i++)
                    rest[i] = source.Part(i < at ? i : i + count);
                return source.MakeList(rest);
            }
            return source;
        }

        public static Delegate RemoveAll(Delegate source, Delegate value)
        {
            Delegate before;
            do
            {
                before = source;
                source = Remove(source, value);
            } while ((object)before != (object)source);
            return source;
        }

        public override bool Equals(object obj)
        {
            if (obj == null || !(obj is Delegate other) || !SameType(other) || (list == null) != (other.list == null))
                return false;
            if (list == null)
                return target == other.target && Number(method) == Number(other.method);
            if (list.Length != other.list.Length)
                return false;
            for (int i = 0; i < list.Length; i++)
                if (!list[i].Equals(other.list[i]))
                    return false;
            return true;
        }

        public override int GetHashCode()
        {
            if (list == null)
                return Number(method).GetHashCode();
            int hash = 0;
            for (int i = 0; i < list.Length; i++)
                hash = hash * 33 + list[i].GetHashCode();
            return hash;
        }

        public static bool operator ==(Delegate d1, Delegate d2) => (object)d1 == null ? (object)d2 == null : d1.Equals(d2);
        public static bool operator !=(Delegate d1, Delegate d2) => !(d1 == d2);
    }

    public abstract class MulticastDelegate : Delegate
    {
        internal MulticastDelegate(object target, IntPtr method, Delegate[] list) : base(target, method, list) { }

        public static bool operator ==(MulticastDelegate d1, MulticastDelegate d2) => (Delegate)d1 == (Delegate)d2;
        public static bool operator !=(MulticastDelegate d1, MulticastDelegate d2) => !((Delegate)d1 == (Delegate)d2);
        public override bool Equals(object obj) => base.Equals(obj);
        public override int GetHashCode() => base.GetHashCode();
    }
}
