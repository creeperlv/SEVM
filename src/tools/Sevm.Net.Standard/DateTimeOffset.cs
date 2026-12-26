namespace System
{
    /// <summary>A date and time with its distance to UTC. Two are equal if they are the same moment.</summary>
    public struct DateTimeOffset : IFormattable, IComparable, IComparable<DateTimeOffset>, IEquatable<DateTimeOffset>
    {
        public static readonly DateTimeOffset MinValue = new DateTimeOffset(DateTime.MinValue, TimeSpan.Zero);
        public static readonly DateTimeOffset MaxValue = new DateTimeOffset(DateTime.MaxValue, TimeSpan.Zero);
        public static readonly DateTimeOffset UnixEpoch = new DateTimeOffset(DateTime.UnixEpoch);

        private readonly DateTime clock; /* at this offset. The kind is Unspecified. */
        private readonly int minutes;

        public DateTimeOffset(DateTime dateTime)
        {
            clock = DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified);
            minutes = dateTime.Kind == DateTimeKind.Utc ? 0 : (int)((dateTime.Ticks - dateTime.ToUniversalTime().Ticks) / TimeSpan.TicksPerMinute);
        }

        public DateTimeOffset(DateTime dateTime, TimeSpan offset)
        {
            if (offset.Ticks % TimeSpan.TicksPerMinute != 0)
                throw new ArgumentException("Offset must be specified in whole minutes.", "offset");
            if (offset.Ticks < -14 * TimeSpan.TicksPerHour || offset.Ticks > 14 * TimeSpan.TicksPerHour)
                throw new ArgumentOutOfRangeException("offset", "Offset must be within plus or minus 14 hours.");
            if (dateTime.Kind == DateTimeKind.Utc && offset.Ticks != 0)
                throw new ArgumentException("The UTC Offset for Utc DateTime instances must be 0.", "offset");
            if (dateTime.Kind == DateTimeKind.Local && dateTime.Ticks - dateTime.ToUniversalTime().Ticks != offset.Ticks)
                throw new ArgumentException("The UTC Offset of the local dateTime parameter does not match the offset argument.", "offset");
            clock = DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified);
            minutes = (int)(offset.Ticks / TimeSpan.TicksPerMinute);
            long utc = dateTime.Ticks - offset.Ticks;
            if (utc < 0 || utc > DateTime.MaxValue.Ticks)
                throw new ArgumentOutOfRangeException("offset", "The UTC time represented when the offset is applied must be between year 0 and 10,000.");
        }

        public DateTimeOffset(long ticks, TimeSpan offset) : this(new DateTime(ticks), offset) { }
        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, TimeSpan offset) : this(new DateTime(year, month, day, hour, minute, second), offset) { }
        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, int millisecond, TimeSpan offset) : this(new DateTime(year, month, day, hour, minute, second, millisecond), offset) { }

        public static DateTimeOffset UtcNow => new DateTimeOffset(DateTime.UtcNow);
        public static DateTimeOffset Now => new DateTimeOffset(DateTime.Now);
        public static implicit operator DateTimeOffset(DateTime dateTime) => new DateTimeOffset(dateTime);

        public DateTime DateTime => clock;
        public DateTime UtcDateTime => new DateTime(UtcTicks, DateTimeKind.Utc);
        public DateTime LocalDateTime => UtcDateTime.ToLocalTime();
        public TimeSpan Offset => new TimeSpan(minutes * TimeSpan.TicksPerMinute);
        public long Ticks => clock.Ticks;
        public long UtcTicks => clock.Ticks - minutes * TimeSpan.TicksPerMinute;
        public DateTime Date => clock.Date;
        public TimeSpan TimeOfDay => clock.TimeOfDay;
        public int Year => clock.Year;
        public int Month => clock.Month;
        public int Day => clock.Day;
        public int Hour => clock.Hour;
        public int Minute => clock.Minute;
        public int Second => clock.Second;
        public int Millisecond => clock.Millisecond;
        public int DayOfYear => clock.DayOfYear;
        public DayOfWeek DayOfWeek => clock.DayOfWeek;

        public DateTimeOffset ToUniversalTime() => new DateTimeOffset(UtcDateTime);
        public DateTimeOffset ToLocalTime() => new DateTimeOffset(LocalDateTime);
        public DateTimeOffset ToOffset(TimeSpan offset) => new DateTimeOffset(new DateTime(UtcTicks + offset.Ticks), offset);

        private const long UnixSeconds = 62135596800;

        public static DateTimeOffset FromUnixTimeSeconds(long seconds)
        {
            if (seconds < -UnixSeconds || seconds > 253402300799)
                UrtRuntime.ArgumentOutOfRange("seconds");
            return new DateTimeOffset((seconds + UnixSeconds) * TimeSpan.TicksPerSecond, TimeSpan.Zero);
        }

        public static DateTimeOffset FromUnixTimeMilliseconds(long milliseconds)
        {
            if (milliseconds < -UnixSeconds * 1000 || milliseconds > 253402300799999)
                UrtRuntime.ArgumentOutOfRange("milliseconds");
            return new DateTimeOffset((milliseconds + UnixSeconds * 1000) * TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
        }

        public long ToUnixTimeSeconds() => UtcTicks / TimeSpan.TicksPerSecond - UnixSeconds;
        public long ToUnixTimeMilliseconds() => UtcTicks / TimeSpan.TicksPerMillisecond - UnixSeconds * 1000;

        public DateTimeOffset Add(TimeSpan timeSpan) => new DateTimeOffset(clock.Add(timeSpan), Offset);
        public DateTimeOffset Subtract(TimeSpan value) => new DateTimeOffset(clock.Subtract(value), Offset);
        public TimeSpan Subtract(DateTimeOffset value) => new TimeSpan(UtcTicks - value.UtcTicks);
        public DateTimeOffset AddTicks(long ticks) => new DateTimeOffset(clock.AddTicks(ticks), Offset);
        public DateTimeOffset AddMilliseconds(double milliseconds) => new DateTimeOffset(clock.AddMilliseconds(milliseconds), Offset);
        public DateTimeOffset AddSeconds(double seconds) => new DateTimeOffset(clock.AddSeconds(seconds), Offset);
        public DateTimeOffset AddMinutes(double minutes) => new DateTimeOffset(clock.AddMinutes(minutes), Offset);
        public DateTimeOffset AddHours(double hours) => new DateTimeOffset(clock.AddHours(hours), Offset);
        public DateTimeOffset AddDays(double days) => new DateTimeOffset(clock.AddDays(days), Offset);
        public DateTimeOffset AddMonths(int months) => new DateTimeOffset(clock.AddMonths(months), Offset);
        public DateTimeOffset AddYears(int years) => new DateTimeOffset(clock.AddYears(years), Offset);

        public static DateTimeOffset operator +(DateTimeOffset d, TimeSpan t) => d.Add(t);
        public static DateTimeOffset operator -(DateTimeOffset d, TimeSpan t) => d.Subtract(t);
        public static TimeSpan operator -(DateTimeOffset a, DateTimeOffset b) => a.Subtract(b);
        public static bool operator ==(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks == b.UtcTicks;
        public static bool operator !=(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks != b.UtcTicks;
        public static bool operator <(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks < b.UtcTicks;
        public static bool operator >(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks > b.UtcTicks;
        public static bool operator <=(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks <= b.UtcTicks;
        public static bool operator >=(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks >= b.UtcTicks;
        public static int Compare(DateTimeOffset first, DateTimeOffset second) => first.CompareTo(second);
        public int CompareTo(DateTimeOffset other) => UtcTicks < other.UtcTicks ? -1 : UtcTicks > other.UtcTicks ? 1 : 0;

        public int CompareTo(object value)
        {
            if (value == null)
                return 1;
            if (!(value is DateTimeOffset))
                throw new ArgumentException("Object must be of type DateTimeOffset.");
            return CompareTo((DateTimeOffset)value);
        }

        public bool Equals(DateTimeOffset other) => UtcTicks == other.UtcTicks;
        public override bool Equals(object obj) => obj is DateTimeOffset other && UtcTicks == other.UtcTicks;
        public bool EqualsExact(DateTimeOffset other) => clock == other.clock && minutes == other.minutes;
        public override int GetHashCode() => (int)UtcTicks ^ (int)(UtcTicks >> 32);

        public override string ToString() => ToString("MM/dd/yyyy HH:mm:ss zzz");
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);

        /// <summary>The formats of DateTime. r and u use UTC.</summary>
        public string ToString(string format)
        {
            if (String.IsNullOrEmpty(format))
                return ToString();
            if (format == "r" || format == "R" || format == "u")
                return UtcDateTime.ToString(format);
            return clock.Text(format, minutes);
        }
    }
}
