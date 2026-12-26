using System.Text;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System
{
    public enum DateTimeKind { Unspecified = 0, Utc = 1, Local = 2 }
    public enum DayOfWeek { Sunday = 0, Monday = 1, Tuesday = 2, Wednesday = 3, Thursday = 4, Friday = 5, Saturday = 6 }

    /// <summary>A date of the Gregorian calendar with a time in units of 100 ns. Text uses the invariant culture.</summary>
    public struct DateTime : IFormattable, IComparable, IComparable<DateTime>, IEquatable<DateTime>
    {
        private const long MaxTicks = 3155378975999999999;
        private const long UnixTicks = 621355968000000000;

        public static readonly DateTime MinValue = new DateTime(0);
        public static readonly DateTime MaxValue = new DateTime(MaxTicks);
        public static readonly DateTime UnixEpoch = new DateTime(UnixTicks, DateTimeKind.Utc);

        private readonly long ticks;
        private readonly DateTimeKind kind;

        public DateTime(long ticks) : this(ticks, DateTimeKind.Unspecified) { }

        public DateTime(long ticks, DateTimeKind kind)
        {
            if (ticks < 0 || ticks > MaxTicks)
                UrtRuntime.ArgumentOutOfRange("ticks");
            this.ticks = ticks;
            this.kind = kind;
        }

        public DateTime(int year, int month, int day) : this(year, month, day, 0, 0, 0, 0, DateTimeKind.Unspecified) { }
        public DateTime(int year, int month, int day, int hour, int minute, int second)
            : this(year, month, day, hour, minute, second, 0, DateTimeKind.Unspecified) { }
        public DateTime(int year, int month, int day, int hour, int minute, int second, DateTimeKind kind)
            : this(year, month, day, hour, minute, second, 0, kind) { }
        public DateTime(int year, int month, int day, int hour, int minute, int second, int millisecond)
            : this(year, month, day, hour, minute, second, millisecond, DateTimeKind.Unspecified) { }

        public DateTime(int year, int month, int day, int hour, int minute, int second, int millisecond, DateTimeKind kind)
        {
            if (year < 1 || year > 9999 || month < 1 || month > 12 || day < 1 || day > DaysInMonth(year, month))
                throw new ArgumentOutOfRangeException(null, "Year, Month, and Day parameters describe an un-representable DateTime.");
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
                throw new ArgumentOutOfRangeException(null, "Hour, Minute, and Second parameters describe an un-representable DateTime.");
            if (millisecond < 0 || millisecond > 999)
                UrtRuntime.ArgumentOutOfRange("millisecond");
            ticks = (DaysBefore(year, month) + day - 1) * TimeSpan.TicksPerDay
                + ((hour * 3600L + minute * 60 + second) * 1000 + millisecond) * TimeSpan.TicksPerMillisecond;
            this.kind = kind;
        }

        public static bool IsLeapYear(int year)
        {
            if (year < 1 || year > 9999)
                UrtRuntime.ArgumentOutOfRange("year");
            return year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
        }

        public static int DaysInMonth(int year, int month)
        {
            if (month < 1 || month > 12)
                UrtRuntime.ArgumentOutOfRange("month");
            return month == 2 ? IsLeapYear(year) ? 29 : 28 : month == 4 || month == 6 || month == 9 || month == 11 ? 30 : 31;
        }

        /* Days from 0001-01-01 to the first day of this month. */
        private static long DaysBefore(int year, int month)
        {
            int y = year - 1, days = y * 365 + y / 4 - y / 100 + y / 400;
            for (int m = 1; m < month; m++)
                days += DaysInMonth(year, m);
            return days;
        }

        private void Split(out int year, out int month, out int day)
        {
            int n = (int)(ticks / TimeSpan.TicksPerDay), y400 = n / 146097;
            n -= y400 * 146097;
            int y100 = n / 36524;
            if (y100 == 4)
                y100 = 3;
            n -= y100 * 36524;
            int y4 = n / 1461;
            n -= y4 * 1461;
            int y1 = n / 365;
            if (y1 == 4)
                y1 = 3;
            n -= y1 * 365;
            year = y400 * 400 + y100 * 100 + y4 * 4 + y1 + 1;
            for (month = 1; n >= DaysInMonth(year, month); month++)
                n -= DaysInMonth(year, month);
            day = n + 1;
        }

        public int Year { get { Split(out int year, out int month, out int day); return year; } }
        public int Month { get { Split(out int year, out int month, out int day); return month; } }
        public int Day { get { Split(out int year, out int month, out int day); return day; } }
        public int DayOfYear
        {
            get
            {
                Split(out int year, out int month, out int day);
                return (int)(DaysBefore(year, month) - DaysBefore(year, 1)) + day;
            }
        }
        public DayOfWeek DayOfWeek => (DayOfWeek)((ticks / TimeSpan.TicksPerDay + 1) % 7);
        public int Hour => (int)(ticks / TimeSpan.TicksPerHour % 24);
        public int Minute => (int)(ticks / TimeSpan.TicksPerMinute % 60);
        public int Second => (int)(ticks / TimeSpan.TicksPerSecond % 60);
        public int Millisecond => (int)(ticks / TimeSpan.TicksPerMillisecond % 1000);
        public long Ticks => ticks;
        public DateTimeKind Kind => kind;
        public DateTime Date => new DateTime(ticks - ticks % TimeSpan.TicksPerDay, kind);
        public TimeSpan TimeOfDay => new TimeSpan(ticks % TimeSpan.TicksPerDay);

        public static DateTime UtcNow
        {
            get
            {
                Time.ClockGettime(Clocks.REALTIME, out long ns);
                return FromUnix(ns);
            }
        }

        public static DateTime Now => UtcNow.ToLocalTime();
        public static DateTime Today => Now.Date;

        internal static DateTime FromUnix(long ns) => new DateTime(UnixTicks + ns / 100, DateTimeKind.Utc);
        internal long ToUnix() => (ToUniversalTime().ticks - UnixTicks) * 100;

        private static long OffsetTicks(long unixSeconds)
        {
            Time.UtcOffset(unixSeconds, out int seconds);
            return seconds * TimeSpan.TicksPerSecond;
        }

        private static DateTime Limited(long ticks, DateTimeKind kind) =>
            new DateTime(ticks < 0 ? 0 : ticks > MaxTicks ? MaxTicks : ticks, kind);

        /// <summary>Unspecified counts as UTC.</summary>
        public DateTime ToLocalTime() =>
            kind == DateTimeKind.Local ? this : Limited(ticks + OffsetTicks((ticks - UnixTicks) / TimeSpan.TicksPerSecond), DateTimeKind.Local);

        /// <summary>Unspecified counts as local time.</summary>
        public DateTime ToUniversalTime()
        {
            if (kind == DateTimeKind.Utc)
                return this;
            long local = (ticks - UnixTicks) / TimeSpan.TicksPerSecond;
            long offset = OffsetTicks(local);
            offset = OffsetTicks(local - offset / TimeSpan.TicksPerSecond);
            return Limited(ticks - offset, DateTimeKind.Utc);
        }

        public static DateTime SpecifyKind(DateTime value, DateTimeKind kind) => new DateTime(value.ticks, kind);

        private DateTime Plus(long value)
        {
            if (value > MaxTicks - ticks || value < -ticks)
                UrtRuntime.ArgumentOutOfRange("value");
            return new DateTime(ticks + value, kind);
        }

        public DateTime AddTicks(long value) => Plus(value);
        public DateTime Add(TimeSpan value) => Plus(value.Ticks);
        public DateTime Subtract(TimeSpan value) => Plus(value.Negate().Ticks);
        public TimeSpan Subtract(DateTime value) => new TimeSpan(ticks - value.ticks);
        public DateTime AddMilliseconds(double value) => Plus(TimeSpan.FromMilliseconds(value).Ticks);
        public DateTime AddSeconds(double value) => Plus(TimeSpan.FromSeconds(value).Ticks);
        public DateTime AddMinutes(double value) => Plus(TimeSpan.FromMinutes(value).Ticks);
        public DateTime AddHours(double value) => Plus(TimeSpan.FromHours(value).Ticks);
        public DateTime AddDays(double value) => Plus(TimeSpan.FromDays(value).Ticks);

        /// <summary>The last day of the month, if the month has no such day.</summary>
        public DateTime AddMonths(int months)
        {
            if (months < -120000 || months > 120000)
                UrtRuntime.ArgumentOutOfRange("months");
            Split(out int year, out int month, out int day);
            int n = year * 12 + month - 1 + months;
            year = n / 12;
            month = n % 12 + 1;
            if (n < 12 || year > 9999)
                UrtRuntime.ArgumentOutOfRange("months");
            int days = DaysInMonth(year, month);
            return new DateTime((DaysBefore(year, month) + (day < days ? day : days) - 1) * TimeSpan.TicksPerDay
                + ticks % TimeSpan.TicksPerDay, kind);
        }

        public DateTime AddYears(int value)
        {
            if (value < -10000 || value > 10000)
                UrtRuntime.ArgumentOutOfRange("years");
            return AddMonths(value * 12);
        }

        public static DateTime operator +(DateTime d, TimeSpan t) => d.Add(t);
        public static DateTime operator -(DateTime d, TimeSpan t) => d.Subtract(t);
        public static TimeSpan operator -(DateTime a, DateTime b) => a.Subtract(b);
        public static bool operator ==(DateTime a, DateTime b) => a.ticks == b.ticks;
        public static bool operator !=(DateTime a, DateTime b) => a.ticks != b.ticks;
        public static bool operator <(DateTime a, DateTime b) => a.ticks < b.ticks;
        public static bool operator >(DateTime a, DateTime b) => a.ticks > b.ticks;
        public static bool operator <=(DateTime a, DateTime b) => a.ticks <= b.ticks;
        public static bool operator >=(DateTime a, DateTime b) => a.ticks >= b.ticks;
        public static int Compare(DateTime a, DateTime b) => a.CompareTo(b);
        public int CompareTo(DateTime value) => ticks < value.ticks ? -1 : ticks > value.ticks ? 1 : 0;

        public int CompareTo(object value)
        {
            if (value == null)
                return 1;
            if (!(value is DateTime))
                throw new ArgumentException("Object must be of type DateTime.");
            return CompareTo((DateTime)value);
        }
        public bool Equals(DateTime value) => ticks == value.ticks;
        public override bool Equals(object value) => value is DateTime other && ticks == other.ticks;
        public override int GetHashCode() => (int)ticks ^ (int)(ticks >> 32);

        public override string ToString() => ToString("MM/dd/yyyy HH:mm:ss");

        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);

        /// <summary>The formats o, s, u, r, d, D, t, T and g, or a text with d, f, F, H, h, K, M, m, s, t, y, z, quotes and backslashes.</summary>
        public string ToString(string format) => Text(format, Int32.MinValue);

        /* The offset in minutes, or MinValue for the one of the kind */
        internal string Text(string format, int offset)
        {
            if (String.IsNullOrEmpty(format))
                format = "MM/dd/yyyy HH:mm:ss";
            else if (format.Length == 1)
                format = Standard(format[0]);
            StringBuilder b = new StringBuilder(40);
            Split(out int year, out int month, out int day);
            for (int i = 0, n; i < format.Length; i += n)
            {
                char c = format[i];
                n = 1;
                while (i + n < format.Length && format[i + n] == c)
                    n++;
                switch (c)
                {
                    case 'y': Digits(b, n <= 2 ? year % 100 : year, n); break;
                    case 'M': Named(b, month, n, month - 1, "January,February,March,April,May,June,July,August,September,October,November,December"); break;
                    case 'd': Named(b, day, n, (int)DayOfWeek, "Sunday,Monday,Tuesday,Wednesday,Thursday,Friday,Saturday"); break;
                    case 'H': Digits(b, Hour, n > 2 ? 2 : n); break;
                    case 'h': Digits(b, (Hour + 11) % 12 + 1, n > 2 ? 2 : n); break;
                    case 'm': Digits(b, Minute, n > 2 ? 2 : n); break;
                    case 's': Digits(b, Second, n > 2 ? 2 : n); break;
                    case 't': b.Append(Hour < 12 ? "AM" : "PM", 0, n > 1 ? 2 : 1); break;
                    case 'f':
                    case 'F': Fraction(b, n, c == 'F'); break;
                    case 'z': Offset(b, n, offset); break;
                    case 'K':
                        for (int k = 0; k < n; k++)
                        {
                            if (offset == Int32.MinValue && kind == DateTimeKind.Utc)
                                b.Append('Z');
                            else if (offset != Int32.MinValue || kind == DateTimeKind.Local)
                                Offset(b, 3, offset);
                        }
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
                    default: b.Append(format, i, n); break;
                }
            }
            return b.ToString();
        }

        private static void BadFormat() => throw new FormatException("Input string was not in a correct format.");

        private static string Standard(char c)
        {
            switch (c)
            {
                case 'o':
                case 'O': return "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffffK";
                case 's': return "yyyy'-'MM'-'dd'T'HH':'mm':'ss";
                case 'u': return "yyyy'-'MM'-'dd HH':'mm':'ss'Z'";
                case 'r':
                case 'R': return "ddd, dd MMM yyyy HH':'mm':'ss 'GMT'";
                case 'd': return "MM/dd/yyyy";
                case 'D': return "dddd, dd MMMM yyyy";
                case 't': return "HH:mm";
                case 'T': return "HH:mm:ss";
                case 'g': return "MM/dd/yyyy HH:mm";
                case 'G': return "MM/dd/yyyy HH:mm:ss";
                default: BadFormat(); return null;
            }
        }

        private static void Digits(StringBuilder b, int value, int count)
        {
            string s = value.ToString();
            for (int i = s.Length; i < count; i++)
                b.Append('0');
            b.Append(s);
            Memory.Free(s);
        }

        private static void Named(StringBuilder b, int value, int count, int index, string names)
        {
            if (count <= 2)
            {
                Digits(b, value, count);
                return;
            }
            int start = 0;
            for (; index > 0; index--)
                start = names.IndexOf(',', start) + 1;
            int end = names.IndexOf(',', start);
            b.Append(names, start, count == 3 ? 3 : (end < 0 ? names.Length : end) - start);
        }

        private void Fraction(StringBuilder b, int count, bool trim)
        {
            if (count > 7)
                BadFormat();
            int value = (int)(ticks % TimeSpan.TicksPerSecond);
            for (int i = count; i < 7; i++)
                value /= 10;
            for (; trim && count > 0 && value % 10 == 0; count--)
                value /= 10;
            if (count > 0)
                Digits(b, value, count);
            else if (b.Length > 0 && b[b.Length - 1] == '.')
                b.Length--;
        }

        private void Offset(StringBuilder b, int count, int offset)
        {
            long minutes = offset != Int32.MinValue ? offset : kind == DateTimeKind.Utc ? 0 : (ticks - ToUniversalTime().ticks) / TimeSpan.TicksPerMinute;
            b.Append(minutes < 0 ? '-' : '+');
            if (minutes < 0)
                minutes = -minutes;
            Digits(b, (int)(minutes / 60), count > 1 ? 2 : 1);
            if (count > 2)
            {
                b.Append(':');
                Digits(b, (int)(minutes % 60), 2);
            }
        }
    }
}

namespace System.Diagnostics
{
    public class Stopwatch
    {
        public static readonly long Frequency = 1000000000;
        public static readonly bool IsHighResolution = true;

        private long elapsed, start;

        public bool IsRunning { get; private set; }

        public static long GetTimestamp()
        {
            Time.ClockGettime(Clocks.MONOTONIC, out long ns);
            return ns;
        }

        public static Stopwatch StartNew()
        {
            Stopwatch result = new Stopwatch();
            result.Start();
            return result;
        }

        public void Start()
        {
            if (!IsRunning)
                start = GetTimestamp();
            IsRunning = true;
        }

        public void Stop()
        {
            elapsed = ElapsedTicks;
            IsRunning = false;
        }

        public void Reset()
        {
            elapsed = 0;
            IsRunning = false;
        }

        public void Restart()
        {
            Reset();
            Start();
        }

        public long ElapsedTicks => IsRunning ? elapsed + GetTimestamp() - start : elapsed;
        public long ElapsedMilliseconds => ElapsedTicks / 1000000;
        public TimeSpan Elapsed => new TimeSpan(ElapsedTicks / 100);
    }
}
