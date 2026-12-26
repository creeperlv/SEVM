using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace System.Net.Http.Headers
{
    /// <summary>Names without regard to case, in the order in which they came, each with its values as text</summary>
    public abstract class HttpHeaders : IEnumerable<KeyValuePair<string, IEnumerable<string>>>
    {
        private class Header
        {
            internal string Name;
            internal HeaderKind Kind;
            internal readonly List<string> Values = new List<string>();
            internal HeaderValue Live; /* in place of the values: the program may change it */
        }

        private readonly List<Header> all = new List<Header>();
        private readonly int where;

        internal HttpHeaders(int where) { this.where = where; }

        /* A header of requests in a response, or the reverse, is only text. One of the content is an error. */
        private bool IsAllowed(string name, out HeaderKind kind)
        {
            HeaderText.Known(name, out int allowed, out kind);
            if ((allowed & where) != 0)
                return true;
            kind = HeaderKind.Text;
            return allowed != HeaderText.Content && where != HeaderText.Content;
        }

        /* null: not a name, or not for this kind of message */
        private Header Find(string name, bool create, out string error)
        {
            error = null;
            foreach (Header h in all)
                if (h.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return h;
            if (!HeaderText.IsToken(name))
            {
                error = "The header name '" + name + "' has an invalid format.";
                return null;
            }
            if (!IsAllowed(name, out HeaderKind kind))
            {
                error = "";
                return null;
            }
            if (!create)
                return null;
            var result = new Header { Name = name, Kind = kind };
            all.Add(result);
            return result;
        }

        private Header Get(string name, bool create)
        {
            if (String.IsNullOrEmpty(name))
                throw new ArgumentException("The value cannot be an empty string.", "name");
            Header h = Find(name, create, out string error);
            if (error == "")
                throw new InvalidOperationException("Misused header name, '" + name + "'. Make sure request headers are used with HttpRequestMessage, response headers with HttpResponseMessage, and content headers with HttpContent objects.");
            if (error != null)
                throw new FormatException(error);
            return h;
        }

        private static bool IsOneLine(string s) => s.IndexOf('\r') < 0 && s.IndexOf('\n') < 0 && s.IndexOf('\0') < 0;

        public void Add(string name, string value) => Add(name, new[] { value });

        public void Add(string name, IEnumerable<string> values)
        {
            if (values == null)
                UrtRuntime.ArgumentNull("values");
            Get(name, false);
            IsAllowed(name, out HeaderKind kind);
            var good = new List<string>();
            foreach (string value in values)
            {
                string v = value ?? "";
                if (!IsOneLine(v))
                    throw new FormatException("New-line or NUL characters are not allowed in header values.");
                good.AddRange(HeaderText.Values(kind, v) ?? throw HeaderText.Bad(v));
            }
            if (good.Count == 0)
                return;
            Header h = Get(name, true);
            if (IsSingle(kind) && h.Values.Count + good.Count + (h.Live == null ? 0 : 1) > 1)
                throw new FormatException("Cannot add value because header '" + name + "' does not support multiple values.");
            Settle(h);
            h.Values.AddRange(good);
        }

        private static bool IsSingle(HeaderKind kind)
        {
            switch (kind)
            {
                case HeaderKind.Number:
                case HeaderKind.Date:
                case HeaderKind.Uri:
                case HeaderKind.Host:
                case HeaderKind.Mail:
                case HeaderKind.Media:
                case HeaderKind.Tag:
                case HeaderKind.Login:
                case HeaderKind.Range:
                case HeaderKind.ContentRange:
                case HeaderKind.Disposition:
                case HeaderKind.Retry: return true;
                default: return false;
            }
        }

        public bool TryAddWithoutValidation(string name, string value) => TryAddWithoutValidation(name, new[] { value });

        public bool TryAddWithoutValidation(string name, IEnumerable<string> values)
        {
            if (values == null)
                UrtRuntime.ArgumentNull("values");
            Header h = String.IsNullOrEmpty(name) ? null : Find(name, true, out string error);
            if (h == null)
                return false;
            Settle(h);
            foreach (string v in values)
                h.Values.Add(v ?? "");
            return true;
        }

        private static void Settle(Header h)
        {
            if (h.Live != null)
                h.Values.Add(h.Live.ToString());
            h.Live = null;
        }

        /* Received or added without a check. A value that is wrong stays as it is. */
        private static List<string> Read(Header h)
        {
            var result = new List<string>();
            if (h.Live != null)
            {
                result.Add(h.Live.ToString());
                return result;
            }
            foreach (string v in h.Values)
            {
                List<string> parts = HeaderText.Values(h.Kind, v);
                if (parts == null)
                    result.Add(v);
                else
                    result.AddRange(parts);
            }
            return result;
        }

        public bool TryGetValues(string name, out IEnumerable<string> values)
        {
            Header h = String.IsNullOrEmpty(name) ? null : Find(name, false, out string error);
            values = h == null ? null : Read(h);
            return h != null;
        }

        public IEnumerable<string> GetValues(string name) => Read(Get(name, false) ?? throw new InvalidOperationException("The given header was not found."));
        public bool Contains(string name) => Get(name, false) != null;

        public bool Remove(string name)
        {
            Header h = Get(name, false);
            return h != null && all.Remove(h);
        }

        public void Clear() => all.Clear();

        /// <summary>The values in one line, or null</summary>
        internal string Line(string name)
        {
            Header h = Find(name, false, out string error);
            return h == null ? null : Line(h);
        }

        private static string Line(Header h) => String.Join(HeaderText.Separator(h.Name, h.Kind), Read(h));

        internal void Set(string name, string value)
        {
            Remove(name);
            if (value != null)
                Find(name, true, out string error).Values.Add(value);
        }

        internal void SetLive(string name, HeaderValue value)
        {
            Remove(name);
            if (value != null)
                Find(name, true, out string error).Live = value;
        }

        internal T Live<T>(string name, Func<string, T> parse) where T : HeaderValue
        {
            Header h = Find(name, false, out string error);
            if (h == null)
                return null;
            if (h.Live == null && parse(Line(h)) is T value)
            {
                h.Values.Clear();
                h.Live = value;
            }
            return (T)h.Live;
        }

        internal List<string> List(string name)
        {
            Header h = Find(name, false, out string error);
            return h == null ? new List<string>() : Read(h);
        }

        internal void SetList(string name, List<string> values)
        {
            Header h = Find(name, true, out string error);
            h.Live = null;
            h.Values.Clear();
            h.Values.AddRange(values);
            if (values.Count == 0)
                all.Remove(h);
        }

        internal DateTimeOffset? GetDate(string name) => HeaderText.TryDate(Line(name) ?? "", out DateTimeOffset d) ? d : (DateTimeOffset?)null;
        internal void SetDate(string name, DateTimeOffset? value) => Set(name, value == null ? null : HeaderText.Date(value.Value));
        internal Uri GetUri(string name) => Line(name) is string s && Uri.TryCreate(s, UriKind.RelativeOrAbsolute, out Uri u) ? u : null;
        internal void SetUri(string name, Uri value) => Set(name, value == null ? null : HeaderText.Written(value));
        internal long? GetNumber(string name) => HeaderText.Number(Line(name) ?? "", out long n) ? n : (long?)null;

        internal void SetNumber(string name, long? value)
        {
            if (value < 0)
                UrtRuntime.ArgumentOutOfRange("value");
            Set(name, value == null ? null : value.ToString());
        }

        /* true, false, or null if the header is not there */
        internal bool? Has(string name, string token)
        {
            Header h = Find(name, false, out string error);
            if (h == null)
                return null;
            foreach (string v in Read(h))
                if (v.Equals(token, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /* A flag that is false on purpose keeps a default away. */
        internal void SetToken(string name, string token, bool? value)
        {
            List<string> now = List(name);
            now.RemoveAll(v => v.Equals(token, StringComparison.OrdinalIgnoreCase));
            if (value == true)
                now.Add(token);
            SetList(name, now);
        }

        /// <summary>Those that are missing here</summary>
        internal void AddFrom(HttpHeaders defaults)
        {
            foreach (Header h in defaults.all)
                if (Find(h.Name, false, out string error) == null)
                    Find(h.Name, true, out error).Values.AddRange(h.Live == null ? h.Values : Read(h));
        }

        internal void Write(StringBuilder to, string before, string newLine)
        {
            foreach (Header h in all)
                to.Append(before).Append(h.Name).Append(": ").Append(Line(h)).Append(newLine);
        }

        /// <summary>For the message of an exception or a log</summary>
        internal static void Dump(StringBuilder to, HttpHeaders first, HttpHeaders second)
        {
            to.Append("{").Append(Environment.NewLine);
            first?.Write(to, "  ", Environment.NewLine);
            second?.Write(to, "  ", Environment.NewLine);
            to.Append("}");
        }

        public override string ToString()
        {
            var b = new StringBuilder();
            Write(b, "", Environment.NewLine);
            return b.ToString();
        }

        public IEnumerator<KeyValuePair<string, IEnumerable<string>>> GetEnumerator()
        {
            foreach (Header h in all.ToArray())
                yield return new KeyValuePair<string, IEnumerable<string>>(h.Name, Read(h));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The values of one header. Changes go to the header.</summary>
    public sealed class HttpHeaderValueCollection<T> : ICollection<T> where T : class
    {
        private readonly HttpHeaders headers;
        private readonly string name;
        private readonly Func<string, T> parse; /* null: wrong */

        internal HttpHeaderValueCollection(HttpHeaders headers, string name, Func<string, T> parse)
        {
            this.headers = headers;
            this.name = name;
            this.parse = parse;
        }

        private List<T> All()
        {
            var result = new List<T>();
            foreach (string s in headers.List(name))
            {
                T value = parse(s);
                if (value != null)
                    result.Add(value);
            }
            return result;
        }

        public int Count => All().Count;
        public bool IsReadOnly => false;

        public void Add(T item)
        {
            if (item == null)
                UrtRuntime.ArgumentNull("item");
            List<string> now = headers.List(name);
            now.Add(item.ToString());
            headers.SetList(name, now);
        }

        public void ParseAdd(string input) => headers.Add(name, input);

        public bool TryParseAdd(string input)
        {
            HeaderText.Known(name, out int where, out HeaderKind kind);
            List<string> values = input == null ? null : HeaderText.Values(kind, input);
            if (values == null)
                return false;
            List<string> now = headers.List(name);
            now.AddRange(values);
            headers.SetList(name, now);
            return true;
        }

        public void Clear() => headers.Remove(name);
        public bool Contains(T item) => All().Contains(item);
        public void CopyTo(T[] array, int arrayIndex) => All().CopyTo(array, arrayIndex);

        public bool Remove(T item)
        {
            List<string> now = headers.List(name);
            for (int i = 0; i < now.Count; i++)
            {
                T value = parse(now[i]);
                if (value == null || !value.Equals(item))
                    continue;
                now.RemoveAt(i);
                headers.SetList(name, now);
                return true;
            }
            return false;
        }

        public IEnumerator<T> GetEnumerator() => All().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public override string ToString() => headers.Line(name) ?? "";
    }

    /// <summary>What requests and responses share</summary>
    public abstract class HttpGeneralHeaders : HttpHeaders
    {
        internal HttpGeneralHeaders(int where) : base(where) { }

        internal HttpHeaderValueCollection<string> Tokens(string name) => new HttpHeaderValueCollection<string>(this, name, s => s);
        internal HttpHeaderValueCollection<NameValueHeaderValue> Pairs(string name) => new HttpHeaderValueCollection<NameValueHeaderValue>(this, name, s => NameValueHeaderValue.TryParse(s, out NameValueHeaderValue v) ? v : null);
        internal HttpHeaderValueCollection<ProductInfoHeaderValue> Products(string name) => new HttpHeaderValueCollection<ProductInfoHeaderValue>(this, name, s => ProductInfoHeaderValue.TryParse(s, out ProductInfoHeaderValue v) ? v : null);

        public CacheControlHeaderValue CacheControl
        {
            get => Live("Cache-Control", s => CacheControlHeaderValue.TryParse(s, out CacheControlHeaderValue v) ? v : null);
            set => SetLive("Cache-Control", value);
        }

        public HttpHeaderValueCollection<string> Connection => Tokens("Connection");

        public bool? ConnectionClose
        {
            get => Has("Connection", "close");
            set => SetToken("Connection", "close", value);
        }

        public DateTimeOffset? Date
        {
            get => GetDate("Date");
            set => SetDate("Date", value);
        }

        public HttpHeaderValueCollection<NameValueHeaderValue> Pragma => Pairs("Pragma");
        public HttpHeaderValueCollection<string> Trailer => Tokens("Trailer");
        public HttpHeaderValueCollection<TransferCodingHeaderValue> TransferEncoding => new HttpHeaderValueCollection<TransferCodingHeaderValue>(this, "Transfer-Encoding", s => TransferCodingHeaderValue.TryParse(s, out TransferCodingHeaderValue v) ? v : null);

        public bool? TransferEncodingChunked
        {
            get => Has("Transfer-Encoding", "chunked");
            set => SetToken("Transfer-Encoding", "chunked", value);
        }

        public HttpHeaderValueCollection<ProductHeaderValue> Upgrade => new HttpHeaderValueCollection<ProductHeaderValue>(this, "Upgrade", s => ProductHeaderValue.TryParse(s, out ProductHeaderValue v) ? v : null);
    }

    public sealed class HttpRequestHeaders : HttpGeneralHeaders
    {
        internal HttpRequestHeaders() : base(HeaderText.Request) { }

        private HttpHeaderValueCollection<StringWithQualityHeaderValue> Qualities(string name) => new HttpHeaderValueCollection<StringWithQualityHeaderValue>(this, name, s => StringWithQualityHeaderValue.TryParse(s, out StringWithQualityHeaderValue v) ? v : null);
        private HttpHeaderValueCollection<EntityTagHeaderValue> Tags(string name) => new HttpHeaderValueCollection<EntityTagHeaderValue>(this, name, s => EntityTagHeaderValue.TryParse(s, true, out EntityTagHeaderValue v) ? v : null);
        private AuthenticationHeaderValue Login(string name) => Live(name, s => AuthenticationHeaderValue.TryParse(s, out AuthenticationHeaderValue v) ? v : null);

        public HttpHeaderValueCollection<MediaTypeWithQualityHeaderValue> Accept => new HttpHeaderValueCollection<MediaTypeWithQualityHeaderValue>(this, "Accept", s => MediaTypeWithQualityHeaderValue.TryParse(s, out MediaTypeWithQualityHeaderValue v) ? v : null);
        public HttpHeaderValueCollection<StringWithQualityHeaderValue> AcceptCharset => Qualities("Accept-Charset");
        public HttpHeaderValueCollection<StringWithQualityHeaderValue> AcceptEncoding => Qualities("Accept-Encoding");
        public HttpHeaderValueCollection<StringWithQualityHeaderValue> AcceptLanguage => Qualities("Accept-Language");

        public AuthenticationHeaderValue Authorization
        {
            get => Login("Authorization");
            set => SetLive("Authorization", value);
        }

        public AuthenticationHeaderValue ProxyAuthorization
        {
            get => Login("Proxy-Authorization");
            set => SetLive("Proxy-Authorization", value);
        }

        public HttpHeaderValueCollection<NameValueHeaderValue> Expect => Pairs("Expect");

        public bool? ExpectContinue
        {
            get => Has("Expect", "100-continue");
            set => SetToken("Expect", "100-continue", value);
        }

        public string From
        {
            get => Line("From");
            set => Set("From", value);
        }

        public string Host
        {
            get => Line("Host");
            set
            {
                Remove("Host");
                if (!String.IsNullOrEmpty(value))
                    Add("Host", value);
            }
        }

        public HttpHeaderValueCollection<EntityTagHeaderValue> IfMatch => Tags("If-Match");
        public HttpHeaderValueCollection<EntityTagHeaderValue> IfNoneMatch => Tags("If-None-Match");

        public DateTimeOffset? IfModifiedSince
        {
            get => GetDate("If-Modified-Since");
            set => SetDate("If-Modified-Since", value);
        }

        public DateTimeOffset? IfUnmodifiedSince
        {
            get => GetDate("If-Unmodified-Since");
            set => SetDate("If-Unmodified-Since", value);
        }

        public int? MaxForwards
        {
            get => (int?)GetNumber("Max-Forwards");
            set => SetNumber("Max-Forwards", value);
        }

        public RangeHeaderValue Range
        {
            get => Live("Range", s => RangeHeaderValue.TryParse(s, out RangeHeaderValue v) ? v : null);
            set => SetLive("Range", value);
        }

        public Uri Referrer
        {
            get => GetUri("Referer");
            set => SetUri("Referer", value);
        }

        public HttpHeaderValueCollection<ProductInfoHeaderValue> UserAgent => Products("User-Agent");
    }

    public sealed class HttpResponseHeaders : HttpGeneralHeaders
    {
        internal HttpResponseHeaders() : base(HeaderText.Response) { }

        /* For the fields after a chunked body: any header may be there */
        internal HttpResponseHeaders(bool trailing) : base(HeaderText.Response | HeaderText.Content) { }

        private HttpHeaderValueCollection<AuthenticationHeaderValue> Logins(string name) => new HttpHeaderValueCollection<AuthenticationHeaderValue>(this, name, s => AuthenticationHeaderValue.TryParse(s, out AuthenticationHeaderValue v) ? v : null);

        public HttpHeaderValueCollection<string> AcceptRanges => Tokens("Accept-Ranges");

        public TimeSpan? Age
        {
            get => GetNumber("Age") is long n ? TimeSpan.FromSeconds(n) : (TimeSpan?)null;
            set => SetNumber("Age", value == null ? (long?)null : (long)value.Value.TotalSeconds);
        }

        public EntityTagHeaderValue ETag
        {
            get => Live("ETag", s => EntityTagHeaderValue.TryParse(s, out EntityTagHeaderValue v) ? v : null);
            set => SetLive("ETag", value);
        }

        public Uri Location
        {
            get => GetUri("Location");
            set => SetUri("Location", value);
        }

        public HttpHeaderValueCollection<AuthenticationHeaderValue> ProxyAuthenticate => Logins("Proxy-Authenticate");
        public HttpHeaderValueCollection<AuthenticationHeaderValue> WwwAuthenticate => Logins("WWW-Authenticate");

        public RetryConditionHeaderValue RetryAfter
        {
            get => Live("Retry-After", s => RetryConditionHeaderValue.TryParse(s, out RetryConditionHeaderValue v) ? v : null);
            set => SetLive("Retry-After", value);
        }

        public HttpHeaderValueCollection<ProductInfoHeaderValue> Server => Products("Server");
        public HttpHeaderValueCollection<string> Vary => Tokens("Vary");
    }

    public sealed class HttpContentHeaders : HttpHeaders
    {
        private readonly HttpContent content;

        internal HttpContentHeaders(HttpContent content) : base(HeaderText.Content) { this.content = content; }

        private HttpHeaderValueCollection<string> Tokens(string name) => new HttpHeaderValueCollection<string>(this, name, s => s);
        public ICollection<string> Allow => Tokens("Allow");
        public ICollection<string> ContentEncoding => Tokens("Content-Encoding");
        public ICollection<string> ContentLanguage => Tokens("Content-Language");

        public ContentDispositionHeaderValue ContentDisposition
        {
            get => Live("Content-Disposition", s => ContentDispositionHeaderValue.TryParse(s, out ContentDispositionHeaderValue v) ? v : null);
            set => SetLive("Content-Disposition", value);
        }

        /// <summary>That of the content, unless somebody has set another one</summary>
        public long? ContentLength
        {
            get
            {
                long? set = GetNumber("Content-Length");
                if (set != null)
                    return set;
                long? found = content.FindLength();
                if (found != null)
                    SetNumber("Content-Length", found);
                return found;
            }
            set => SetNumber("Content-Length", value);
        }

        public Uri ContentLocation
        {
            get => GetUri("Content-Location");
            set => SetUri("Content-Location", value);
        }

        public byte[] ContentMD5
        {
            get => Line("Content-MD5") is string s ? Convert.FromBase64String(s) : null;
            set => Set("Content-MD5", value == null ? null : Convert.ToBase64String(value));
        }

        public ContentRangeHeaderValue ContentRange
        {
            get => Live("Content-Range", s => ContentRangeHeaderValue.TryParse(s, out ContentRangeHeaderValue v) ? v : null);
            set => SetLive("Content-Range", value);
        }

        public MediaTypeHeaderValue ContentType
        {
            get => Live("Content-Type", s => MediaTypeHeaderValue.TryParse(s, out MediaTypeHeaderValue v) ? v : null);
            set => SetLive("Content-Type", value);
        }

        public DateTimeOffset? Expires
        {
            get => Line("Expires") == null ? (DateTimeOffset?)null : GetDate("Expires") ?? DateTimeOffset.MinValue; /* `0` is long ago. */
            set => SetDate("Expires", value);
        }

        public DateTimeOffset? LastModified
        {
            get => GetDate("Last-Modified");
            set => SetDate("Last-Modified", value);
        }
    }
}
