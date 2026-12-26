using System.Collections.Generic;
using System.Text;

namespace System.Net.Http.Headers
{
    /// <summary>Two values are equal if their text is, without regard to case.</summary>
    public abstract class HeaderValue
    {
        internal HeaderValue() { }

        public override bool Equals(object obj) => obj is HeaderValue other && ToString().Equals(other.ToString(), StringComparison.OrdinalIgnoreCase);
        public override int GetHashCode() => ToString().ToLowerInvariant().GetHashCode();

        internal static T Parsed<T>(bool good, T value, string input)
        {
            if (!good)
                throw HeaderText.Bad(input);
            return value;
        }
    }

    public class NameValueHeaderValue : HeaderValue
    {
        private string value;

        public NameValueHeaderValue(string name) : this(name, null) { }

        public NameValueHeaderValue(string name, string value)
        {
            HeaderText.CheckToken(name, "name");
            Name = name;
            Value = value;
        }

        public string Name { get; }

        /// <summary>A token, or a text in quotes</summary>
        public string Value
        {
            get => value;
            set
            {
                if (!String.IsNullOrEmpty(value) && !HeaderText.IsToken(value) && !HeaderText.IsQuoted(value))
                    throw HeaderText.Bad(value);
                this.value = value;
            }
        }

        public static NameValueHeaderValue Parse(string input) => Parsed(TryParse(input, out NameValueHeaderValue v), v, input);

        public static bool TryParse(string input, out NameValueHeaderValue parsedValue)
        {
            parsedValue = null;
            if (input == null)
                return false;
            int equal = input.IndexOf('=');
            string name = (equal < 0 ? input : input.Substring(0, equal)).Trim(), value = equal < 0 ? null : input.Substring(equal + 1).Trim();
            if (!HeaderText.IsToken(name) || (!String.IsNullOrEmpty(value) && !HeaderText.IsToken(value) && !HeaderText.IsQuoted(value)))
                return false;
            parsedValue = new NameValueHeaderValue(name, value);
            return true;
        }

        public override string ToString() => String.IsNullOrEmpty(value) ? Name : Name + "=" + value;
    }

    /* A value with `; name=value` after it */
    public abstract class ParameterHeaderValue : HeaderValue
    {
        internal readonly List<NameValueHeaderValue> List = new List<NameValueHeaderValue>();

        internal ParameterHeaderValue() { }

        public ICollection<NameValueHeaderValue> Parameters => List;

        internal string Get(string name)
        {
            foreach (NameValueHeaderValue p in List)
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return p.Value;
            return null;
        }

        internal void Set(string name, string value)
        {
            for (int i = 0; i < List.Count; i++)
            {
                if (!List[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (String.IsNullOrEmpty(value))
                    List.RemoveAt(i);
                else
                    List[i].Value = value;
                return;
            }
            if (!String.IsNullOrEmpty(value))
                List.Add(new NameValueHeaderValue(name, value));
        }

        internal double? Quality
        {
            get => HeaderText.Quality(Get("q") ?? "", out double q) ? q : (double?)null;
            set => Set("q", value == null ? null : HeaderText.Quality(value.Value));
        }
    }

    public class MediaTypeHeaderValue : ParameterHeaderValue
    {
        private string type;

        public MediaTypeHeaderValue(string mediaType) { MediaType = mediaType; }
        public MediaTypeHeaderValue(string mediaType, string charSet) : this(mediaType) { CharSet = charSet; }

        public string MediaType
        {
            get => type;
            set
            {
                if (String.IsNullOrEmpty(value))
                    throw new ArgumentException("The value cannot be an empty string.", "mediaType");
                if (!IsType(value))
                    throw HeaderText.Bad(value);
                type = value;
            }
        }

        public string CharSet
        {
            get => Get("charset");
            set => Set("charset", value);
        }

        private static bool IsType(string s)
        {
            int slash = s.IndexOf('/');
            return slash > 0 && HeaderText.IsToken(s.Substring(0, slash)) && HeaderText.IsToken(s.Substring(slash + 1));
        }

        internal bool Read(string input)
        {
            List<string> parts = input == null ? null : HeaderText.Split(input, ';');
            if (parts == null || !IsType(parts[0]) || !HeaderText.Pairs(parts, 1, List))
                return false;
            type = parts[0];
            return true;
        }

        public static MediaTypeHeaderValue Parse(string input) => Parsed(TryParse(input, out MediaTypeHeaderValue v), v, input);

        public static bool TryParse(string input, out MediaTypeHeaderValue parsedValue)
        {
            var v = new MediaTypeHeaderValue("a/b");
            parsedValue = v.Read(input) ? v : null;
            return parsedValue != null;
        }

        public override string ToString() => HeaderText.With(type, List);
    }

    public sealed class MediaTypeWithQualityHeaderValue : MediaTypeHeaderValue
    {
        public MediaTypeWithQualityHeaderValue(string mediaType) : base(mediaType) { }
        public MediaTypeWithQualityHeaderValue(string mediaType, double quality) : base(mediaType) { base.Quality = quality; }

        public new double? Quality
        {
            get => base.Quality;
            set => base.Quality = value;
        }

        public static new MediaTypeWithQualityHeaderValue Parse(string input) => Parsed(TryParse(input, out MediaTypeWithQualityHeaderValue v), v, input);

        public static bool TryParse(string input, out MediaTypeWithQualityHeaderValue parsedValue)
        {
            var v = new MediaTypeWithQualityHeaderValue("a/b");
            parsedValue = v.Read(input) ? v : null;
            return parsedValue != null;
        }
    }

    public class StringWithQualityHeaderValue : HeaderValue
    {
        public StringWithQualityHeaderValue(string value)
        {
            HeaderText.CheckToken(value, "value");
            Value = value;
        }

        public StringWithQualityHeaderValue(string value, double quality) : this(value)
        {
            if (!(quality >= 0 && quality <= 1))
                UrtRuntime.ArgumentOutOfRange("quality");
            Quality = quality;
        }

        public string Value { get; }
        public double? Quality { get; }

        public static StringWithQualityHeaderValue Parse(string input) => Parsed(TryParse(input, out StringWithQualityHeaderValue v), v, input);

        public static bool TryParse(string input, out StringWithQualityHeaderValue parsedValue)
        {
            parsedValue = null;
            string[] parts = (input ?? "").Split(';');
            string value = parts[0].Trim();
            if (parts.Length > 2 || !HeaderText.IsToken(value))
                return false;
            if (parts.Length == 1)
            {
                parsedValue = new StringWithQualityHeaderValue(value);
                return true;
            }
            string q = parts[1].Replace(" ", "");
            if (!q.StartsWith("q=", StringComparison.OrdinalIgnoreCase) || !HeaderText.Quality(q.Substring(2), out double quality))
                return false;
            parsedValue = new StringWithQualityHeaderValue(value, quality);
            return true;
        }

        public override string ToString() => Quality == null ? Value : Value + "; q=" + HeaderText.Quality(Quality.Value);
    }

    public class ProductHeaderValue : HeaderValue
    {
        public ProductHeaderValue(string name) : this(name, null) { }

        public ProductHeaderValue(string name, string version)
        {
            HeaderText.CheckToken(name, "name");
            if (!String.IsNullOrEmpty(version))
                HeaderText.CheckToken(version, "version");
            Name = name;
            Version = version;
        }

        public string Name { get; }
        public string Version { get; }

        public static ProductHeaderValue Parse(string input) => Parsed(TryParse(input, out ProductHeaderValue v), v, input);

        public static bool TryParse(string input, out ProductHeaderValue parsedValue)
        {
            parsedValue = null;
            string[] parts = (input ?? "").Trim().Split('/');
            if (parts.Length > 2 || !HeaderText.IsToken(parts[0]) || (parts.Length == 2 && !HeaderText.IsToken(parts[1])))
                return false;
            parsedValue = new ProductHeaderValue(parts[0], parts.Length == 2 ? parts[1] : null);
            return true;
        }

        public override string ToString() => String.IsNullOrEmpty(Version) ? Name : Name + "/" + Version;
    }

    /// <summary>A product, or a comment in brackets</summary>
    public class ProductInfoHeaderValue : HeaderValue
    {
        public ProductInfoHeaderValue(string productName, string productVersion) : this(new ProductHeaderValue(productName, productVersion)) { }

        public ProductInfoHeaderValue(ProductHeaderValue product)
        {
            if (product == null)
                UrtRuntime.ArgumentNull("product");
            Product = product;
        }

        public ProductInfoHeaderValue(string comment)
        {
            if (String.IsNullOrEmpty(comment))
                throw new ArgumentException("The value cannot be an empty string.", "comment");
            if (!IsComment(comment))
                throw HeaderText.Bad(comment);
            Comment = comment;
        }

        public ProductHeaderValue Product { get; }
        public string Comment { get; }

        private static bool IsComment(string s)
        {
            if (s[0] != '(')
                return false;
            List<string> parts = HeaderText.Split(s, ' ');
            return parts != null && parts.Count == 1 && s[s.Length - 1] == ')';
        }

        public static ProductInfoHeaderValue Parse(string input) => Parsed(TryParse(input, out ProductInfoHeaderValue v), v, input);

        public static bool TryParse(string input, out ProductInfoHeaderValue parsedValue)
        {
            input = (input ?? "").Trim();
            parsedValue = null;
            if (input.Length != 0 && IsComment(input))
                parsedValue = new ProductInfoHeaderValue(input);
            else if (ProductHeaderValue.TryParse(input, out ProductHeaderValue product))
                parsedValue = new ProductInfoHeaderValue(product);
            return parsedValue != null;
        }

        public override string ToString() => Product == null ? Comment : Product.ToString();
    }

    public class AuthenticationHeaderValue : HeaderValue
    {
        public AuthenticationHeaderValue(string scheme) : this(scheme, null) { }

        public AuthenticationHeaderValue(string scheme, string parameter)
        {
            HeaderText.CheckToken(scheme, "scheme");
            if (parameter != null && (parameter.IndexOf('\r') >= 0 || parameter.IndexOf('\n') >= 0 || parameter.IndexOf('\0') >= 0))
                throw new FormatException("New-line or NUL characters are not allowed in header values.");
            Scheme = scheme;
            Parameter = parameter;
        }

        public string Scheme { get; }
        public string Parameter { get; }

        public static AuthenticationHeaderValue Parse(string input) => Parsed(TryParse(input, out AuthenticationHeaderValue v), v, input);

        public static bool TryParse(string input, out AuthenticationHeaderValue parsedValue)
        {
            input = (input ?? "").Trim();
            int space = input.IndexOf(' ');
            string scheme = space < 0 ? input : input.Substring(0, space);
            parsedValue = HeaderText.IsToken(scheme) ? new AuthenticationHeaderValue(scheme, space < 0 ? null : input.Substring(space + 1).Trim()) : null;
            return parsedValue != null;
        }

        /* The scheme may differ in case, the rest not. */
        public override bool Equals(object obj) => obj is AuthenticationHeaderValue other && Scheme.Equals(other.Scheme, StringComparison.OrdinalIgnoreCase) && (Parameter ?? "") == (other.Parameter ?? "");
        public override int GetHashCode() => base.GetHashCode();
        public override string ToString() => String.IsNullOrEmpty(Parameter) ? Scheme : Scheme + " " + Parameter;
    }

    public class EntityTagHeaderValue : HeaderValue
    {
        public static EntityTagHeaderValue Any { get; } = new EntityTagHeaderValue();

        private EntityTagHeaderValue() { Tag = "*"; }

        public EntityTagHeaderValue(string tag) : this(tag, false) { }

        /// <summary>The quotes are a part of the tag.</summary>
        public EntityTagHeaderValue(string tag, bool isWeak)
        {
            if (String.IsNullOrEmpty(tag))
                throw new ArgumentException("The value cannot be an empty string.", "tag");
            if (!HeaderText.IsQuoted(tag))
                throw new FormatException("The specified value is not a valid quoted string.");
            Tag = tag;
            IsWeak = isWeak;
        }

        public string Tag { get; }
        public bool IsWeak { get; }

        public static EntityTagHeaderValue Parse(string input) => Parsed(TryParse(input, out EntityTagHeaderValue v), v, input);

        public static bool TryParse(string input, out EntityTagHeaderValue parsedValue) => TryParse(input, false, out parsedValue);

        /* `any`: `*` is allowed */
        internal static bool TryParse(string input, bool any, out EntityTagHeaderValue parsedValue)
        {
            input = (input ?? "").Trim();
            bool weak = input.StartsWith("W/");
            string tag = weak ? input.Substring(2) : input;
            parsedValue = any && input == "*" ? Any : HeaderText.IsQuoted(tag) ? new EntityTagHeaderValue(tag, weak) : null;
            return parsedValue != null;
        }

        public override bool Equals(object obj) => obj is EntityTagHeaderValue other && ToString() == other.ToString();
        public override int GetHashCode() => ToString().GetHashCode();
        public override string ToString() => IsWeak ? "W/" + Tag : Tag;
    }

    public class CacheControlHeaderValue : HeaderValue
    {
        public bool NoCache { get; set; }
        public ICollection<string> NoCacheHeaders { get; } = new List<string>();
        public bool NoStore { get; set; }
        public TimeSpan? MaxAge { get; set; }
        public TimeSpan? SharedMaxAge { get; set; }
        public bool MaxStale { get; set; }
        public TimeSpan? MaxStaleLimit { get; set; }
        public TimeSpan? MinFresh { get; set; }
        public bool NoTransform { get; set; }
        public bool OnlyIfCached { get; set; }
        public bool Public { get; set; }
        public bool Private { get; set; }
        public ICollection<string> PrivateHeaders { get; } = new List<string>();
        public bool MustRevalidate { get; set; }
        public bool ProxyRevalidate { get; set; }
        public ICollection<NameValueHeaderValue> Extensions { get; } = new List<NameValueHeaderValue>();

        public static CacheControlHeaderValue Parse(string input) => Parsed(TryParse(input, out CacheControlHeaderValue v), v, input);

        private static bool Seconds(string s, out TimeSpan? value)
        {
            bool good = HeaderText.Number(s ?? "", out int n);
            value = good ? TimeSpan.FromSeconds(n) : (TimeSpan?)null;
            return good;
        }

        private static void Names(string quoted, ICollection<string> to)
        {
            foreach (string name in (quoted ?? "").Trim('"').Split(','))
                if (name.Trim().Length != 0)
                    to.Add(name.Trim());
        }

        public static bool TryParse(string input, out CacheControlHeaderValue parsedValue)
        {
            parsedValue = null;
            var v = new CacheControlHeaderValue();
            List<string> parts = HeaderText.Split(input ?? "", ',');
            if (parts == null)
                return false;
            foreach (string part in parts)
            {
                if (part.Length == 0)
                    continue;
                if (!NameValueHeaderValue.TryParse(part, out NameValueHeaderValue p))
                    return false;
                bool good = true;
                TimeSpan? time = null;
                switch (p.Name.ToLowerInvariant())
                {
                    case "no-cache": v.NoCache = true; Names(p.Value, v.NoCacheHeaders); break;
                    case "no-store": v.NoStore = true; break;
                    case "max-age": good = Seconds(p.Value, out time); v.MaxAge = time; break;
                    case "s-maxage": good = Seconds(p.Value, out time); v.SharedMaxAge = time; break;
                    case "max-stale":
                        v.MaxStale = true;
                        good = p.Value == null || Seconds(p.Value, out time);
                        v.MaxStaleLimit = time;
                        break;
                    case "min-fresh": good = Seconds(p.Value, out time); v.MinFresh = time; break;
                    case "no-transform": v.NoTransform = true; break;
                    case "only-if-cached": v.OnlyIfCached = true; break;
                    case "public": v.Public = true; break;
                    case "private": v.Private = true; Names(p.Value, v.PrivateHeaders); break;
                    case "must-revalidate": v.MustRevalidate = true; break;
                    case "proxy-revalidate": v.ProxyRevalidate = true; break;
                    default: v.Extensions.Add(p); break;
                }
                if (!good)
                    return false;
            }
            parsedValue = v;
            return true;
        }

        private static void Add(List<string> to, bool on, string name)
        {
            if (on)
                to.Add(name);
        }

        private static void Add(List<string> to, TimeSpan? time, string name)
        {
            if (time != null)
                to.Add(name + "=" + (long)time.Value.TotalSeconds);
        }

        private static string With(string name, ICollection<string> headers) => headers.Count == 0 ? name : name + "=\"" + String.Join(", ", headers) + "\"";

        public override string ToString()
        {
            var b = new List<string>();
            Add(b, NoStore, "no-store");
            Add(b, NoTransform, "no-transform");
            Add(b, OnlyIfCached, "only-if-cached");
            Add(b, Public, "public");
            Add(b, MustRevalidate, "must-revalidate");
            Add(b, ProxyRevalidate, "proxy-revalidate");
            Add(b, NoCache, With("no-cache", NoCacheHeaders));
            Add(b, MaxAge, "max-age");
            Add(b, SharedMaxAge, "s-maxage");
            Add(b, MaxStale, MaxStaleLimit == null ? "max-stale" : "max-stale=" + (long)MaxStaleLimit.Value.TotalSeconds);
            Add(b, MinFresh, "min-fresh");
            Add(b, Private, With("private", PrivateHeaders));
            foreach (NameValueHeaderValue e in Extensions)
                b.Add(e.ToString());
            return String.Join(", ", b);
        }
    }

    public class RangeItemHeaderValue : HeaderValue
    {
        public RangeItemHeaderValue(long? from, long? to)
        {
            if (from == null && to == null)
                throw new ArgumentException("Invalid range. At least one of the two parameters must not be null.");
            if (from < 0)
                UrtRuntime.ArgumentOutOfRange("from");
            if (to < 0 || (from != null && to != null && from > to))
                UrtRuntime.ArgumentOutOfRange(to < 0 ? "to" : "from");
            From = from;
            To = to;
        }

        public long? From { get; }
        public long? To { get; }
        public override string ToString() => From + "-" + To;
    }

    public class RangeHeaderValue : HeaderValue
    {
        public RangeHeaderValue() { }
        public RangeHeaderValue(long? from, long? to) { Ranges.Add(new RangeItemHeaderValue(from, to)); }

        public string Unit { get; set; } = "bytes";
        public ICollection<RangeItemHeaderValue> Ranges { get; } = new List<RangeItemHeaderValue>();
        public static RangeHeaderValue Parse(string input) => Parsed(TryParse(input, out RangeHeaderValue v), v, input);

        public static bool TryParse(string input, out RangeHeaderValue parsedValue)
        {
            parsedValue = null;
            string[] parts = (input ?? "").Split('=');
            if (parts.Length != 2 || !HeaderText.IsToken(parts[0].Trim()))
                return false;
            var v = new RangeHeaderValue { Unit = parts[0].Trim() };
            foreach (string part in parts[1].Split(','))
            {
                string[] ends = part.Split('-');
                if (ends.Length != 2)
                    return false;
                string a = ends[0].Trim(), b = ends[1].Trim();
                long from = 0, to = 0;
                if ((a.Length == 0 && b.Length == 0) || (a.Length != 0 && !HeaderText.Number(a, out from)) || (b.Length != 0 && !HeaderText.Number(b, out to))
                    || (a.Length != 0 && b.Length != 0 && from > to))
                    return false;
                v.Ranges.Add(new RangeItemHeaderValue(a.Length == 0 ? (long?)null : from, b.Length == 0 ? (long?)null : to));
            }
            parsedValue = v;
            return true;
        }

        public override string ToString()
        {
            var all = new List<string>();
            foreach (RangeItemHeaderValue r in Ranges)
                all.Add(r.ToString());
            return Unit + "=" + String.Join(", ", all);
        }
    }

    public class ContentRangeHeaderValue : HeaderValue
    {
        private ContentRangeHeaderValue() { }

        public ContentRangeHeaderValue(long length)
        {
            if (length < 0)
                UrtRuntime.ArgumentOutOfRange("length");
            Length = length;
        }

        public ContentRangeHeaderValue(long from, long to)
        {
            if (to < 0)
                UrtRuntime.ArgumentOutOfRange("to");
            if (from < 0 || from > to)
                UrtRuntime.ArgumentOutOfRange("from");
            From = from;
            To = to;
        }

        public ContentRangeHeaderValue(long from, long to, long length) : this(from, to)
        {
            if (length <= to)
                UrtRuntime.ArgumentOutOfRange("to");
            Length = length;
        }

        public string Unit { get; set; } = "bytes";
        public long? From { get; private set; }
        public long? To { get; private set; }
        public long? Length { get; private set; }
        public bool HasLength => Length != null;
        public bool HasRange => From != null;
        public static ContentRangeHeaderValue Parse(string input) => Parsed(TryParse(input, out ContentRangeHeaderValue v), v, input);

        public static bool TryParse(string input, out ContentRangeHeaderValue parsedValue)
        {
            parsedValue = null;
            input = (input ?? "").Trim();
            int space = input.IndexOf(' '), slash = input.IndexOf('/');
            if (space <= 0 || slash < space || !HeaderText.IsToken(input.Substring(0, space)))
                return false;
            string range = input.Substring(space, slash - space).Trim(), length = input.Substring(slash + 1).Trim();
            var v = new ContentRangeHeaderValue { Unit = input.Substring(0, space) };
            if (range != "*")
            {
                string[] ends = range.Split('-');
                if (ends.Length != 2 || !HeaderText.Number(ends[0].Trim(), out long from) || !HeaderText.Number(ends[1].Trim(), out long to) || from > to)
                    return false;
                v.From = from;
                v.To = to;
            }
            if (length != "*")
            {
                if (!HeaderText.Number(length, out long n) || n <= v.To)
                    return false;
                v.Length = n;
            }
            parsedValue = v;
            return true;
        }

        public override string ToString() => Unit + " " + (HasRange ? From + "-" + To : "*") + "/" + (HasLength ? Length.ToString() : "*");
    }

    public class TransferCodingHeaderValue : ParameterHeaderValue
    {
        public TransferCodingHeaderValue(string value)
        {
            HeaderText.CheckToken(value, "value");
            Value = value;
        }

        public string Value { get; }
        public static TransferCodingHeaderValue Parse(string input) => Parsed(TryParse(input, out TransferCodingHeaderValue v), v, input);

        public static bool TryParse(string input, out TransferCodingHeaderValue parsedValue)
        {
            parsedValue = null;
            List<string> parts = HeaderText.Split(input ?? "", ';');
            if (parts == null || !HeaderText.IsToken(parts[0]))
                return false;
            var v = new TransferCodingHeaderValue(parts[0]);
            if (!HeaderText.Pairs(parts, 1, v.List))
                return false;
            parsedValue = v;
            return true;
        }

        public override string ToString() => HeaderText.With(Value, List);
    }

    /// <summary>A date, or a time from now</summary>
    public class RetryConditionHeaderValue : HeaderValue
    {
        public RetryConditionHeaderValue(DateTimeOffset date) { Date = date; }

        public RetryConditionHeaderValue(TimeSpan delta)
        {
            if (delta.TotalSeconds > Int32.MaxValue)
                UrtRuntime.ArgumentOutOfRange("delta");
            Delta = delta;
        }

        public DateTimeOffset? Date { get; }
        public TimeSpan? Delta { get; }
        public static RetryConditionHeaderValue Parse(string input) => Parsed(TryParse(input, out RetryConditionHeaderValue v), v, input);

        public static bool TryParse(string input, out RetryConditionHeaderValue parsedValue)
        {
            parsedValue = null;
            input = (input ?? "").Trim();
            if (HeaderText.Number(input, out int seconds))
                parsedValue = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            else if (HeaderText.TryDate(input, out DateTimeOffset date))
                parsedValue = new RetryConditionHeaderValue(date);
            return parsedValue != null;
        }

        public override string ToString() => Delta != null ? ((long)Delta.Value.TotalSeconds).ToString() : HeaderText.Date(Date.Value);
    }

    public class ContentDispositionHeaderValue : ParameterHeaderValue
    {
        private string type;

        public ContentDispositionHeaderValue(string dispositionType) { DispositionType = dispositionType; }

        public string DispositionType
        {
            get => type;
            set
            {
                HeaderText.CheckToken(value, "dispositionType");
                type = value;
            }
        }

        public string Name
        {
            get => Unhidden(Get("name"));
            set => Set("name", Quoted(value));
        }

        public string FileName
        {
            get => Unhidden(Get("filename"));
            set => Set("filename", Quoted(value));
        }

        /// <summary>Always UTF-8</summary>
        public string FileNameStar
        {
            get
            {
                string s = Get("filename*");
                int quote = s == null ? -1 : s.LastIndexOf('\'');
                return quote < 0 ? null : Uri.UnescapeDataString(s.Substring(quote + 1));
            }
            set => Set("filename*", value == null ? null : "utf-8''" + Escape(value));
        }

        public long? Size
        {
            get => HeaderText.Number(Get("size") ?? "", out long n) ? n : (long?)null;
            set
            {
                if (value < 0)
                    UrtRuntime.ArgumentOutOfRange("value");
                Set("size", value == null ? null : value.ToString());
            }
        }

        private static string Escape(string s)
        {
            var b = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                if (HeaderText.IsTokenChar(c) && c != '*' && c != '\'' && c != '%')
                    b.Append(c);
                else
                    b.Append('%').Append("0123456789ABCDEF"[c >> 4]).Append("0123456789ABCDEF"[c & 15]);
            }
            return b.ToString();
        }

        /* A token stays, other text gets quotes, and what is not ASCII is hidden in Base64 (RFC 2047). */
        private static string Quoted(string s)
        {
            if (String.IsNullOrEmpty(s) || HeaderText.IsToken(s))
                return s;
            string inner = HeaderText.IsQuoted(s) ? s.Substring(1, s.Length - 2) : s;
            if (inner.IndexOf('"') >= 0)
                throw new ArgumentException("The format of value '" + s + "' is invalid.");
            foreach (char c in inner)
                if (c >= 0x80 || c < ' ')
                    return "\"=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(inner)) + "?=\"";
            return "\"" + inner + "\"";
        }

        private static string Unhidden(string s)
        {
            const string Start = "\"=?utf-8?B?";
            if (s == null || !HeaderText.IsQuoted(s))
                return s;
            string inner = s.Substring(1, s.Length - 2);
            if (!s.StartsWith(Start, StringComparison.OrdinalIgnoreCase) || !s.EndsWith("?=\""))
                return inner;
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(s.Substring(Start.Length, s.Length - Start.Length - 3)));
            }
            catch (FormatException)
            {
                return inner;
            }
        }

        public static ContentDispositionHeaderValue Parse(string input) => Parsed(TryParse(input, out ContentDispositionHeaderValue v), v, input);

        public static bool TryParse(string input, out ContentDispositionHeaderValue parsedValue)
        {
            parsedValue = null;
            List<string> parts = HeaderText.Split(input ?? "", ';');
            if (parts == null || !HeaderText.IsToken(parts[0]))
                return false;
            var v = new ContentDispositionHeaderValue(parts[0]);
            if (!HeaderText.Pairs(parts, 1, v.List))
                return false;
            parsedValue = v;
            return true;
        }

        public override string ToString() => HeaderText.With(type, List);
    }
}
