using sevmciltcore;

namespace System
{
    public struct TimeSpan : IFormattable, IComparable, IComparable<TimeSpan>, IEquatable<TimeSpan>
    {
        public const long TicksPerMillisecond = 10000;
        public const long TicksPerSecond = 10000000;
        public const long TicksPerMinute = 600000000;
        public const long TicksPerHour = 36000000000;
        public const long TicksPerDay = 864000000000;

        public static readonly TimeSpan Zero = new TimeSpan(0);
        public static readonly TimeSpan MaxValue = new TimeSpan(Int64.MaxValue);
        public static readonly TimeSpan MinValue = new TimeSpan(Int64.MinValue);

        private readonly long ticks;

        public TimeSpan(long ticks) { this.ticks = ticks; }
        public TimeSpan(int hours, int minutes, int seconds) { ticks = (hours * 3600L + minutes * 60L + seconds) * TicksPerSecond; }
        public TimeSpan(int days, int hours, int minutes, int seconds) : this(days, hours, minutes, seconds, 0) { }

        public TimeSpan(int days, int hours, int minutes, int seconds, int milliseconds)
        {
            long total = (days * 86400L + hours * 3600L + minutes * 60L + seconds) * 1000 + milliseconds;
            if (total > Int64.MaxValue / TicksPerMillisecond || total < Int64.MinValue / TicksPerMillisecond)
                Overflow();
            ticks = total * TicksPerMillisecond;
        }

        private static void Overflow() => throw new OverflowException("TimeSpan overflowed because the duration is too long.");

        private static TimeSpan FromTicks(double value)
        {
            if (Double.IsNaN(value))
                throw new ArgumentException("TimeSpan does not accept floating point Not-a-Number values.");
            if (value > Int64.MaxValue || value < Int64.MinValue)
                Overflow();
            return new TimeSpan(value == Int64.MaxValue ? Int64.MaxValue : (long)value);
        }

        public static TimeSpan FromTicks(long value) => new TimeSpan(value);
        public static TimeSpan FromMilliseconds(double value) => FromTicks(value * TicksPerMillisecond);
        public static TimeSpan FromSeconds(double value) => FromTicks(value * TicksPerSecond);
        public static TimeSpan FromMinutes(double value) => FromTicks(value * TicksPerMinute);
        public static TimeSpan FromHours(double value) => FromTicks(value * TicksPerHour);
        public static TimeSpan FromDays(double value) => FromTicks(value * TicksPerDay);

        public long Ticks => ticks;
        public int Days => (int)(ticks / TicksPerDay);
        public int Hours => (int)(ticks / TicksPerHour % 24);
        public int Minutes => (int)(ticks / TicksPerMinute % 60);
        public int Seconds => (int)(ticks / TicksPerSecond % 60);
        public int Milliseconds => (int)(ticks / TicksPerMillisecond % 1000);
        public double TotalDays => (double)ticks / TicksPerDay;
        public double TotalHours => (double)ticks / TicksPerHour;
        public double TotalMinutes => (double)ticks / TicksPerMinute;
        public double TotalSeconds => (double)ticks / TicksPerSecond;
        public double TotalMilliseconds => (double)ticks / TicksPerMillisecond;

        public TimeSpan Add(TimeSpan ts)
        {
            long sum = ticks + ts.ticks;
            if (((ticks ^ sum) & (ts.ticks ^ sum)) < 0)
                Overflow();
            return new TimeSpan(sum);
        }

        public TimeSpan Subtract(TimeSpan ts)
        {
            long difference = ticks - ts.ticks;
            if (((ticks ^ ts.ticks) & (ticks ^ difference)) < 0)
                Overflow();
            return new TimeSpan(difference);
        }

        public TimeSpan Negate()
        {
            if (ticks == Int64.MinValue)
                Overflow();
            return new TimeSpan(-ticks);
        }

        public TimeSpan Duration() => ticks < 0 ? Negate() : this;

        public static TimeSpan operator +(TimeSpan a, TimeSpan b) => a.Add(b);
        public static TimeSpan operator -(TimeSpan a, TimeSpan b) => a.Subtract(b);
        public static TimeSpan operator -(TimeSpan t) => t.Negate();
        public static bool operator ==(TimeSpan a, TimeSpan b) => a.ticks == b.ticks;
        public static bool operator !=(TimeSpan a, TimeSpan b) => a.ticks != b.ticks;
        public static bool operator <(TimeSpan a, TimeSpan b) => a.ticks < b.ticks;
        public static bool operator >(TimeSpan a, TimeSpan b) => a.ticks > b.ticks;
        public static bool operator <=(TimeSpan a, TimeSpan b) => a.ticks <= b.ticks;
        public static bool operator >=(TimeSpan a, TimeSpan b) => a.ticks >= b.ticks;

        public bool Equals(TimeSpan obj) => ticks == obj.ticks;
        public override bool Equals(object obj) => obj is TimeSpan other && ticks == other.ticks;
        public override int GetHashCode() => (int)ticks ^ (int)(ticks >> 32);
        public int CompareTo(TimeSpan value) => ticks < value.ticks ? -1 : ticks > value.ticks ? 1 : 0;

        public int CompareTo(object value)
        {
            if (value == null)
                return 1;
            if (!(value is TimeSpan))
                throw new ArgumentException("Object must be of type TimeSpan.");
            return CompareTo((TimeSpan)value);
        }

        /// <summary>[-][d.]hh:mm:ss[.fffffff]</summary>
        public override string ToString()
        {
            Text.StringBuilder b = new Text.StringBuilder(32);
            ulong rest = ticks < 0 ? 0 - (ulong)ticks : (ulong)ticks;
            if (ticks < 0)
                b.Append('-');
            if (rest >= (ulong)TicksPerDay)
                b.Append(rest / (ulong)TicksPerDay).Append('.');
            Digits(b, rest / (ulong)TicksPerHour % 24, 10);
            b.Append(':');
            Digits(b, rest / (ulong)TicksPerMinute % 60, 10);
            b.Append(':');
            Digits(b, rest / (ulong)TicksPerSecond % 60, 10);
            rest %= (ulong)TicksPerSecond;
            if (rest != 0)
            {
                b.Append('.');
                Digits(b, rest, 1000000);
            }
            return b.ToString();
        }

        public string ToString(string format, IFormatProvider provider) => ToString(format);

        /// <summary>The formats c, t, T, g and G, or a text with d, h, m, s, f, F, quotes and backslashes.</summary>
        public string ToString(string format)
        {
            if (String.IsNullOrEmpty(format) || format == "c" || format == "t" || format == "T")
                return ToString();
            Text.StringBuilder b = new Text.StringBuilder(32);
            ulong rest = ticks < 0 ? 0 - (ulong)ticks : (ulong)ticks, days = rest / (ulong)TicksPerDay;
            if (format.Length == 1)
            {
                if (format[0] != 'g' && format[0] != 'G')
                    BadFormat();
                if (ticks < 0)
                    b.Append('-');
                if (days != 0 || format[0] == 'G')
                    b.Append(days).Append(':');
                format = format[0] == 'g' ? "%h':'mm':'ss'.'FFFFFFF" : "hh':'mm':'ss'.'fffffff";
            }
            for (int i = 0, n; i < format.Length; i += n)
            {
                char c = format[i];
                n = 1;
                while (i + n < format.Length && format[i + n] == c)
                    n++;
                switch (c)
                {
                    case 'd': Padded(b, days, n, 8); break;
                    case 'h': Padded(b, rest / (ulong)TicksPerHour % 24, n, 2); break;
                    case 'm': Padded(b, rest / (ulong)TicksPerMinute % 60, n, 2); break;
                    case 's': Padded(b, rest / (ulong)TicksPerSecond % 60, n, 2); break;
                    case 'f':
                    case 'F':
                        if (n > 7)
                            BadFormat();
                        ulong fraction = rest % (ulong)TicksPerSecond;
                        for (int k = n; k < 7; k++)
                            fraction /= 10;
                        int count = n;
                        for (; c == 'F' && count > 0 && fraction % 10 == 0; count--)
                            fraction /= 10;
                        if (count > 0)
                            Padded(b, fraction, count, 7);
                        else if (b.Length > 0 && b[b.Length - 1] == '.')
                            b.Length--;
                        break;
                    case '\'':
                    case '"':
                        n = 1;
                        while (i + n < format.Length && format[i + n] != c)
                            n++;
                        if (i + n == format.Length)
                            BadFormat();
                        b.Append(format, i + 1, n - 1);
                        n++;
                        break;
                    case '%':
                        n = 1;
                        if (i + 1 == format.Length || format[i + 1] == '%')
                            BadFormat();
                        break;
                    case '\\':
                        if (i + 1 == format.Length)
                            BadFormat();
                        b.Append(format, i + 1, 1);
                        n = 2;
                        break;
                    default:
                        BadFormat();
                        break;
                }
            }
            return b.ToString();
        }

        private static void BadFormat() => throw new FormatException("Input string was not in a correct format.");

        private static void Padded(Text.StringBuilder b, ulong value, int count, int most)
        {
            if (count > most)
                BadFormat();
            string s = value.ToString();
            b.Append('0', Math.Max(count - s.Length, 0)).Append(s);
        }

        private static void Digits(Text.StringBuilder b, ulong value, ulong first)
        {
            for (; first != 0; first /= 10)
                b.Append((char)('0' + (int)(value / first % 10)));
        }
    }
}
