using System.Collections;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Threading;

namespace System.Net
{
    public class CookieException : FormatException
    {
        public CookieException() { }
        public CookieException(string message) : base(message) { }
        public CookieException(string message, Exception innerException) : base(message, innerException) { }
    }

    public sealed class Cookie
    {
        private string name = "", value = "", path = "", domain = "";
        internal bool AnyHost; /* The domain was given: hosts below it get the cookie too. */

        public Cookie() { }

        public Cookie(string name, string value)
        {
            Name = name;
            Value = value;
        }

        public Cookie(string name, string value, string path) : this(name, value) { Path = path; }
        public Cookie(string name, string value, string path, string domain) : this(name, value, path) { Domain = domain; }

        public string Name
        {
            get => name;
            set
            {
                if (String.IsNullOrEmpty(value) || value[0] == '$' || value[0] == ' ' || value[value.Length - 1] == ' ' || value.IndexOfAny(new[] { '=', ';', ',', '\t', '\r', '\n' }) >= 0)
                    throw new CookieException("The 'Name'='" + value + "' part of the cookie is invalid.");
                name = value;
            }
        }

        public string Value
        {
            get => value;
            set => this.value = value ?? "";
        }

        public string Path
        {
            get => path;
            set => path = value ?? "";
        }

        public string Domain
        {
            get => domain;
            set
            {
                domain = value ?? "";
                AnyHost = domain.Length != 0;
            }
        }

        public string Comment { get; set; } = "";
        public bool Discard { get; set; }
        public bool Secure { get; set; }
        public bool HttpOnly { get; set; }
        public int Version { get; set; }
        public DateTime TimeStamp { get; } = DateTime.Now;

        /// <summary>MinValue: until the program ends</summary>
        public DateTime Expires { get; set; }

        public bool Expired
        {
            get => Expires != DateTime.MinValue && Expires.ToUniversalTime() <= DateTime.UtcNow;
            set
            {
                if (value)
                    Expires = DateTime.Now;
            }
        }

        internal bool IsSame(Cookie c) => name.Equals(c.name, StringComparison.OrdinalIgnoreCase) && domain.TrimStart('.').Equals(c.domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase) && path == c.path;
        public override bool Equals(object comparand) => comparand is Cookie c && IsSame(c) && value == c.value;
        public override int GetHashCode() => (name.ToLowerInvariant() + "=" + value + path).GetHashCode();
        public override string ToString() => name.Length == 0 ? "" : name + "=" + value;
    }

    public class CookieCollection : ICollection<Cookie>, IReadOnlyCollection<Cookie>
    {
        private readonly List<Cookie> list = new List<Cookie>();

        public Cookie this[int index] => list[index];

        public Cookie this[string name]
        {
            get
            {
                foreach (Cookie c in list)
                    if (c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        return c;
                return null;
            }
        }

        public int Count => list.Count;
        public bool IsReadOnly => false;

        /// <summary>Takes the place of one with the same name, domain and path.</summary>
        public void Add(Cookie cookie)
        {
            if (cookie == null)
                UrtRuntime.ArgumentNull("cookie");
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].IsSame(cookie))
                    continue;
                list[i] = cookie;
                return;
            }
            list.Add(cookie);
        }

        public void Add(CookieCollection cookies)
        {
            foreach (Cookie c in cookies.list.ToArray())
                Add(c);
        }

        public void Clear() => list.Clear();
        public bool Contains(Cookie cookie) => list.Contains(cookie);
        public bool Remove(Cookie cookie) => list.Remove(cookie);
        public void CopyTo(Cookie[] array, int index) => list.CopyTo(array, index);
        public IEnumerator<Cookie> GetEnumerator() => list.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The cookies of a client. Several threads may use it.</summary>
    public class CookieContainer
    {
        public const int DefaultCookieLimit = 300, DefaultPerDomainCookieLimit = 20, DefaultCookieLengthLimit = 4096;

        private readonly List<Cookie> all = new List<Cookie>();

        public CookieContainer() { }

        public CookieContainer(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentException("The value must be greater than zero.", "Capacity");
            Capacity = capacity;
        }

        public int Capacity { get; set; } = DefaultCookieLimit;
        public int PerDomainCapacity { get; set; } = DefaultPerDomainCookieLimit;
        public int MaxCookieSize { get; set; } = DefaultCookieLengthLimit;

        public int Count
        {
            get
            {
                using (new Gate(all))
                    return all.Count;
            }
        }

        private static bool Fits(string host, Cookie c)
        {
            string domain = c.Domain.TrimStart('.');
            return host.Equals(domain, StringComparison.OrdinalIgnoreCase) || (c.AnyHost && host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
        }

        private static bool Fits(string path, string cookie) => path.StartsWith(cookie) && (path.Length == cookie.Length || cookie.EndsWith("/") || path[cookie.Length] == '/');

        public void Add(Cookie cookie)
        {
            if (cookie == null)
                UrtRuntime.ArgumentNull("cookie");
            if (cookie.Domain.Length == 0)
                throw new ArgumentException("The parameter 'cookie.Domain' cannot be an empty string.", "cookie.Domain");
            if (cookie.Path.Length == 0)
                cookie.Path = "/";
            Store(cookie);
        }

        public void Add(CookieCollection cookies)
        {
            foreach (Cookie c in cookies)
                Add(c);
        }

        /// <summary>What the cookie does not say comes from the address.</summary>
        public void Add(Uri uri, Cookie cookie)
        {
            if (uri == null)
                UrtRuntime.ArgumentNull("uri");
            if (cookie == null)
                UrtRuntime.ArgumentNull("cookie");
            Complete(uri, cookie);
            Store(cookie);
        }

        public void Add(Uri uri, CookieCollection cookies)
        {
            foreach (Cookie c in cookies)
                Add(uri, c);
        }

        private static void Complete(Uri uri, Cookie c)
        {
            string path = uri.AbsolutePath;
            int slash = path.LastIndexOf('/');
            if (c.Path.Length == 0)
                c.Path = slash <= 0 ? "/" : path.Substring(0, slash);
            if (c.Domain.Length == 0)
            {
                c.Domain = uri.Host;
                c.AnyHost = false;
                return;
            }
            string domain = c.Domain.TrimStart('.');
            bool same = uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase);
            if (!same && (domain.IndexOf('.') < 0 || uri.HostNameType >= UriHostNameType.IPv4 || !Fits(uri.Host, c)))
                throw new CookieException("The 'Domain'='" + c.Domain + "' part of the cookie is invalid.");
        }

        private void Store(Cookie c)
        {
            if (c.Value.Length > MaxCookieSize)
                throw new CookieException("The value size of the cookie is '" + c.Value.Length + "'. This exceeds the configured maximum size, which is '" + MaxCookieSize + "'.");
            using (new Gate(all))
            {
                int at = all.FindIndex(x => x.IsSame(c));
                if (c.Expired)
                {
                    if (at >= 0)
                        all.RemoveAt(at);
                    return;
                }
                if (at >= 0)
                {
                    all[at] = c;
                    return;
                }
                all.RemoveAll(x => x.Expired);
                int same = 0;
                foreach (Cookie x in all)
                    if (x.Domain == c.Domain)
                        same++;
                /* The oldest one makes room. */
                if (same >= PerDomainCapacity)
                    all.RemoveAt(all.FindIndex(x => x.Domain == c.Domain));
                else if (all.Count >= Capacity)
                    all.RemoveAt(0);
                all.Add(c);
            }
        }

        /// <summary>The cookies in a `Set-Cookie` header, also several with a comma between them</summary>
        public void SetCookies(Uri uri, string cookieHeader)
        {
            if (uri == null)
                UrtRuntime.ArgumentNull("uri");
            if (cookieHeader == null)
                UrtRuntime.ArgumentNull("cookieHeader");
            for (int start = 0; start < cookieHeader.Length;)
            {
                int end = start;
                while (end < cookieHeader.Length && !(cookieHeader[end] == ',' && StartsCookie(cookieHeader, end + 1)))
                    end++;
                try
                {
                    Cookie c = Read(cookieHeader.Substring(start, end - start));
                    Complete(uri, c);
                    Store(c);
                }
                catch (CookieException e)
                {
                    throw new CookieException("An error occurred when parsing the Cookie header for Uri '" + uri + "'.", e);
                }
                start = end + 1;
            }
        }

        /* `name=`, which a date has not */
        private static bool StartsCookie(string s, int at)
        {
            while (at < s.Length && s[at] == ' ')
                at++;
            int start = at;
            while (at < s.Length && HeaderText.IsTokenChar(s[at]))
                at++;
            return at > start && at < s.Length && s[at] == '=';
        }

        private static Cookie Read(string s)
        {
            Cookie c = null;
            foreach (string part in s.Split(';'))
            {
                int equal = part.IndexOf('=');
                string name = (equal < 0 ? part : part.Substring(0, equal)).Trim(), value = equal < 0 ? "" : part.Substring(equal + 1).Trim();
                if (c == null)
                {
                    c = new Cookie(name, value);
                    continue;
                }
                switch (name.ToLowerInvariant())
                {
                    case "path": c.Path = value.StartsWith("/") ? value : ""; break;
                    case "domain": c.Domain = value; break;
                    case "secure": c.Secure = true; break;
                    case "httponly": c.HttpOnly = true; break;
                    case "comment": c.Comment = value; break;
                    case "max-age":
                        if (Int64.TryParse(value.Trim('"'), out long seconds))
                            c.Expires = seconds <= 0 ? DateTime.UnixEpoch : seconds > 3000000000 ? DateTime.MaxValue : DateTime.UtcNow.AddSeconds(seconds);
                        break;
                    case "expires":
                        if (c.Expires == DateTime.MinValue && HeaderText.TryDate(value.Trim('"'), out DateTimeOffset date))
                            c.Expires = date.UtcDateTime;
                        break;
                }
            }
            return c;
        }

        /// <summary>For a request to this address. The most exact domain and path come first.</summary>
        public CookieCollection GetCookies(Uri uri)
        {
            if (uri == null)
                UrtRuntime.ArgumentNull("uri");
            var found = new List<Cookie>();
            using (new Gate(all))
            {
                all.RemoveAll(x => x.Expired);
                foreach (Cookie c in all)
                {
                    if (!Fits(uri.Host, c) || !Fits(uri.AbsolutePath, c.Path) || (c.Secure && uri.Scheme != "https" && uri.Scheme != "wss"))
                        continue;
                    int at = found.Count;
                    while (at > 0 && IsBefore(c, found[at - 1]))
                        at--;
                    found.Insert(at, c);
                }
            }
            var result = new CookieCollection();
            foreach (Cookie c in found)
                result.Add(c);
            return result;
        }

        private static bool IsBefore(Cookie a, Cookie b)
        {
            int x = a.Domain.TrimStart('.').Length, y = b.Domain.TrimStart('.').Length;
            return x != y ? x > y : a.Path.Length > b.Path.Length;
        }

        public CookieCollection GetAllCookies()
        {
            var result = new CookieCollection();
            using (new Gate(all))
                foreach (Cookie c in all)
                    result.Add(c);
            return result;
        }

        public string GetCookieHeader(Uri uri) => String.Join("; ", GetCookies(uri));
    }
}
