using sevmciltcore;

namespace System
{
    public struct TimeSpan : IComparable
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

        private static void Overflow() => SevmRuntime.FailFast("System.OverflowException: TimeSpan overflowed because the duration is too long.");

        private static TimeSpan FromTicks(double value)
        {
            if (Double.IsNaN(value))
                SevmRuntime.FailFast("System.ArgumentException: TimeSpan does not accept floating point Not-a-Number values.");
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
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type TimeSpan.");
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

        private static void Digits(Text.StringBuilder b, ulong value, ulong first)
        {
            for (; first != 0; first /= 10)
                b.Append((char)('0' + (int)(value / first % 10)));
        }
    }
}
