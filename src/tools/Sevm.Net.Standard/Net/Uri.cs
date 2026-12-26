using System.Collections.Generic;
using System.Net;
using System.Text;

namespace System
{
    public enum UriKind { RelativeOrAbsolute, Absolute, Relative }
    public enum UriPartial { Scheme, Authority, Path, Query }
    public enum UriHostNameType { Unknown, Basic, Dns, IPv4, IPv6 }

    public class UriFormatException : FormatException
    {
        public UriFormatException() : base("Invalid URI: The format of the URI could not be determined.") { }
        public UriFormatException(string textString) : base(textString) { }
        public UriFormatException(string textString, Exception e) : base(textString, e) { }
    }

    /// <summary>
    /// An address such as `http://host:80/path?query#fragment`. It is normalized like in .NET: scheme and host in lower
    /// case, no default port, no `.` and `..`, and `%41` becomes `A`. In .NET on Linux `/a` is a file, here it is relative
    /// everywhere, and `mailto:` has only a path.
    /// </summary>
    public class Uri
    {
        public static readonly string UriSchemeHttp = "http", UriSchemeHttps = "https", UriSchemeFile = "file", UriSchemeFtp = "ftp", UriSchemeMailto = "mailto";
        public static readonly string SchemeDelimiter = "://";

        private const string Unreserved = "-._~";
        private const string InPath = "-._~!$&'()*+,;=:@/[]";

        private readonly string original;
        private string scheme, user = "", host = "", path = "", query = "", fragment = ""; /* no scheme: relative */
        private bool hasUser, hasAuthority;
        private int port = -1;
        private UriHostNameType type;

        public Uri(string uriString) : this(uriString, UriKind.Absolute) { }

        public Uri(string uriString, UriKind uriKind)
        {
            if (uriString == null)
                UrtRuntime.ArgumentNull("uriString");
            original = uriString;
            string error = Parse(uriString.Trim(), uriKind);
            if (error != null)
                throw new UriFormatException("Invalid URI: " + error);
        }

        public Uri(Uri baseUri, string relativeUri) : this(baseUri, new Uri(relativeUri, UriKind.RelativeOrAbsolute)) { }

        public Uri(Uri baseUri, Uri relativeUri)
        {
            if (baseUri == null)
                UrtRuntime.ArgumentNull("baseUri");
            if (relativeUri == null)
                UrtRuntime.ArgumentNull("relativeUri");
            if (!baseUri.IsAbsoluteUri)
                throw new ArgumentOutOfRangeException("baseUri", "This operation is not supported for a relative URI.");
            if (relativeUri.IsAbsoluteUri)
            {
                original = relativeUri.original;
                Take(relativeUri);
                return;
            }
            Take(baseUri);
            string error = Combine(relativeUri.original.Trim());
            if (error != null)
                throw new UriFormatException("Invalid URI: " + error);
            original = AbsoluteUri;
        }

        public static bool TryCreate(string uriString, UriKind uriKind, out Uri result)
        {
            result = null;
            if (uriString == null)
                return false;
            var u = new Uri(uriString, false);
            if (u.Parse(uriString.Trim(), uriKind) != null)
                return false;
            result = u;
            return true;
        }

        /* Not parsed yet */
        private Uri(string original, bool parsed) { this.original = original; }

        public static bool TryCreate(Uri baseUri, string relativeUri, out Uri result)
        {
            result = null;
            return baseUri != null && baseUri.IsAbsoluteUri && TryCreate(relativeUri, UriKind.RelativeOrAbsolute, out Uri u) && TryCreate(baseUri, u, out result);
        }

        public static bool TryCreate(Uri baseUri, Uri relativeUri, out Uri result)
        {
            result = null;
            if (baseUri == null || relativeUri == null || !baseUri.IsAbsoluteUri)
                return false;
            try
            {
                result = new Uri(baseUri, relativeUri);
                return true;
            }
            catch (UriFormatException)
            {
                return false;
            }
        }

        private void Take(Uri u)
        {
            scheme = u.scheme;
            user = u.user;
            host = u.host;
            path = u.path;
            query = u.query;
            fragment = u.fragment;
            hasUser = u.hasUser;
            hasAuthority = u.hasAuthority;
            port = u.port;
            type = u.type;
        }

        /* ---- reading ---- */

        private static bool IsLetter(int c) => (uint)((c | 32) - 'a') < 26;

        private static int DefaultPort(string scheme)
        {
            switch (scheme)
            {
                case "http":
                case "ws": return 80;
                case "https":
                case "wss": return 443;
                case "ftp": return 21;
                default: return -1;
            }
        }

        /* The schemes in which `\` is `/`, and which need a host */
        private static bool IsWeb(string scheme) => DefaultPort(scheme) >= 0;

        /* null, or what is wrong */
        private string Parse(string s, UriKind kind)
        {
            const string Unknown = "The format of the URI could not be determined.";
            int colon = s.IndexOf(':');
            if (kind != UriKind.Relative && s.Length > 2 && colon == 1 && IsLetter(s[0]) && (s[2] == '\\' || s[2] == '/'))
            {
                scheme = "file"; /* C:\directory */
                hasAuthority = true;
                type = UriHostNameType.Basic;
                path = Escape(s.Replace('\\', '/'), InPath);
                return null;
            }
            bool absolute = colon > 1 && CheckSchemeName(s.Substring(0, colon));
            string name = absolute ? s.Substring(0, colon).ToLowerInvariant() : null;
            if (absolute && IsWeb(name) && !IsSlashes(s, colon + 1, true))
                absolute = false; /* `http:a` */
            if (kind == UriKind.Relative || !absolute)
                return kind == UriKind.Absolute ? s.Length == 0 ? "The URI is empty." : Unknown : absolute ? Unknown : null;
            scheme = name;
            port = DefaultPort(name);
            s = s.Substring(colon + 1);
            if (!IsSlashes(s, 0, IsWeb(name)))
            {
                SetRest(s, false);
                return null;
            }
            string error = SetAuthority(s.Substring(2), out s);
            if (error == null)
                SetRest(s, true);
            return error;
        }

        private static bool IsSlashes(string s, int at, bool web) =>
            at + 1 < s.Length && (s[at] == '/' || (web && s[at] == '\\')) && (s[at + 1] == '/' || (web && s[at + 1] == '\\'));

        private string SetAuthority(string s, out string rest)
        {
            int end = s.IndexOfAny(IsWeb(scheme) ? new[] { '/', '?', '#', '\\' } : new[] { '/', '?', '#' });
            string a = end < 0 ? s : s.Substring(0, end);
            rest = end < 0 ? "" : s.Substring(end);
            hasAuthority = true;
            hasUser = false;
            user = "";
            port = DefaultPort(scheme);
            int at = a.LastIndexOf('@');
            if (at >= 0)
            {
                hasUser = true;
                user = Escape(a.Substring(0, at), "-._~!$&'()*+,;=:");
                a = a.Substring(at + 1);
            }
            int colon = a.LastIndexOf(':');
            if (colon >= 0 && a.IndexOf(']', colon) < 0)
            {
                string number = a.Substring(colon + 1);
                if (number.Length != 0 && (!Int32.TryParse(number, Globalization.NumberStyles.None, null, out port) || port > 65535))
                    return "Invalid port specified.";
                a = a.Substring(0, colon);
            }
            if (a.Length == 0)
            {
                host = "";
                type = UriHostNameType.Basic;
                return IsWeb(scheme) ? "The hostname could not be parsed." : null;
            }
            if (a[0] == '[')
            {
                if (a[a.Length - 1] != ']' || !IPAddress.TryParse(a, out IPAddress six))
                    return "The hostname could not be parsed.";
                host = "[" + six + "]";
                type = UriHostNameType.IPv6;
                return null;
            }
            if (a.IndexOf('%') >= 0)
                a = UnescapeDataString(a);
            type = CheckHostName(a);
            if (type == UriHostNameType.Unknown)
            {
                if (a.IndexOf("..") >= 0)
                    return "The hostname could not be parsed.";
                foreach (char c in a)
                    if (c <= ' ' || c == 0x7F || "<>\"{}|\\^`%:".IndexOf(c) >= 0)
                        return "The hostname could not be parsed.";
                type = UriHostNameType.Basic;
            }
            host = type == UriHostNameType.IPv4 ? IPAddress.Parse(a).ToString() : a.ToLowerInvariant();
            return null;
        }

        /* Path, query and fragment */
        private void SetRest(string s, bool rooted)
        {
            int hash = s.IndexOf('#');
            fragment = hash < 0 ? "" : "#" + Escape(s.Substring(hash + 1), InPath + "?#");
            if (hash >= 0)
                s = s.Substring(0, hash);
            int mark = s.IndexOf('?');
            query = mark < 0 ? "" : "?" + Escape(s.Substring(mark + 1), InPath + "?");
            if (mark >= 0)
                s = s.Substring(0, mark);
            if (IsWeb(scheme))
                s = s.Replace('\\', '/');
            if (rooted)
            {
                s = RemoveDots(s);
                if (scheme == "file" && s.Length > 2 && s[0] == '/' && IsLetter(s[1]) && s[2] == ':')
                    s = s.Substring(1); /* file:///C:/ */
            }
            path = Escape(s, InPath);
            if (path.Length == 0 && rooted)
                path = "/";
        }

        private static string RemoveDots(string s)
        {
            if (s.IndexOf("/.") < 0)
                return s;
            string[] parts = s.Split('/');
            var kept = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                bool last = i == parts.Length - 1;
                if (p == "." || p == "..")
                {
                    if (p == ".." && kept.Count > 1)
                        kept.RemoveAt(kept.Count - 1);
                    if (last)
                        kept.Add("");
                    continue;
                }
                kept.Add(p);
            }
            return String.Join("/", kept);
        }

        private string Combine(string s)
        {
            if (s.StartsWith(scheme + ":", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(scheme.Length + 1); /* `http:g` */
            if (s.Length == 0)
            {
                fragment = "";
                return null;
            }
            if (IsSlashes(s, 0, IsWeb(scheme)))
            {
                string error = SetAuthority(s.Substring(2), out s);
                if (error == null)
                    SetRest(s, true);
                return error;
            }
            string before = path, oldQuery = query;
            if (s[0] == '/' || (IsWeb(scheme) && s[0] == '\\'))
            {
                SetRest(s, true);
            }
            else if (s[0] == '?' || s[0] == '#')
            {
                SetRest(s, false);
                path = before;
                if (s[0] == '#')
                    query = oldQuery;
            }
            else
            {
                SetRest(before.Substring(0, before.LastIndexOf('/') + 1) + s, true);
            }
            return null;
        }

        /* ---- escaping ---- */

        private const string Digits = "0123456789ABCDEF";

        private static int Hex(char c) => c >= '0' && c <= '9' ? c - '0' : (uint)((c | 32) - 'a') < 6 ? (c | 32) - 'a' + 10 : -1;
        private static int HexAt(string s, int i) => i + 2 < s.Length && s[i] == '%' && Hex(s[i + 1]) >= 0 && Hex(s[i + 2]) >= 0 ? Hex(s[i + 1]) * 16 + Hex(s[i + 2]) : -1;
        private static bool IsPlain(int c) => c < 0x80 && (IsLetter(c) || (uint)(c - '0') < 10 || Unreserved.IndexOf((char)c) >= 0);

        /* Escapes what may not stand in this part, and keeps the escapes that are there. */
        private static string Escape(string s, string allowed)
        {
            StringBuilder b = null;
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x80 && (IsLetter(c) || (uint)(c - '0') < 10 || allowed.IndexOf(c) >= 0))
                    continue;
                int hex = HexAt(s, i);
                if (hex >= 0 && !IsPlain(hex))
                {
                    i += 2;
                    continue;
                }
                b = b ?? new StringBuilder(s.Length + 16);
                b.Append(s, start, i - start);
                if (hex >= 0)
                {
                    b.Append((char)hex);
                    i += 2;
                }
                else
                {
                    b.Append('%').Append(Digits[c >> 4]).Append(Digits[c & 15]);
                }
                start = i + 1;
            }
            return b == null ? s : b.Append(s, start, s.Length - start).ToString();
        }

        public static string EscapeDataString(string stringToEscape)
        {
            if (stringToEscape == null)
                UrtRuntime.ArgumentNull("stringToEscape");
            return EscapeAll(stringToEscape, Unreserved);
        }

        public static string EscapeUriString(string stringToEscape)
        {
            if (stringToEscape == null)
                UrtRuntime.ArgumentNull("stringToEscape");
            return EscapeAll(stringToEscape, InPath + "?#");
        }

        private static string EscapeAll(string s, string allowed)
        {
            var b = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                if (c < 0x80 && (IsLetter(c) || (uint)(c - '0') < 10 || allowed.IndexOf(c) >= 0))
                    b.Append(c);
                else
                    b.Append('%').Append(Digits[c >> 4]).Append(Digits[c & 15]);
            }
            return b.ToString();
        }

        public static string UnescapeDataString(string stringToUnescape)
        {
            if (stringToUnescape == null)
                UrtRuntime.ArgumentNull("stringToUnescape");
            return Unescape(stringToUnescape, "");
        }

        /* Characters in `kept` stay escaped, and so do bytes that are no UTF-8. */
        private static string Unescape(string s, string kept)
        {
            if (s.IndexOf('%') < 0)
                return s;
            var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length;)
            {
                int first = HexAt(s, i);
                if (first < 0)
                {
                    int next = s.IndexOf('%', i + 1);
                    if (next < 0)
                        next = s.Length;
                    b.Append(s, i, next - i);
                    i = next;
                    continue;
                }
                int size = first < 0x80 ? 1 : first >= 0xF0 ? 4 : first >= 0xE0 ? 3 : 2, n = 0;
                var bytes = new byte[size];
                for (; n < size && HexAt(s, i + n * 3) >= 0; n++)
                    bytes[n] = (byte)HexAt(s, i + n * 3);
                string c = n < size ? null : Encoding.UTF8.GetString(bytes);
                if (c == null || c.Length != size || (c == "\uFFFD" && first != 0xEF) || (size == 1 && kept.Length != 0 && (first < 0x20 || first == 0x7F || kept.IndexOf((char)first) >= 0)))
                {
                    b.Append(s, i, 3);
                    i += 3;
                    continue;
                }
                b.Append(c);
                i += size * 3;
            }
            return b.ToString();
        }

        public static string HexEscape(char character)
        {
            if (character > 0xFF)
                UrtRuntime.ArgumentOutOfRange("character");
            return "%" + Digits[character >> 4] + Digits[character & 15];
        }

        /* ---- the parts ---- */

        private T Absolute<T>(T value)
        {
            if (scheme == null)
                throw new InvalidOperationException("This operation is not supported for a relative URI.");
            return value;
        }

        public string OriginalString => original;
        public bool IsAbsoluteUri => scheme != null;
        public bool UserEscaped => false;
        public string Scheme => Absolute(scheme);
        public string UserInfo => Absolute(user);
        public string Host => Absolute(host);
        public string DnsSafeHost => type == UriHostNameType.IPv6 ? host.Substring(1, host.Length - 2) : Absolute(host);
        public UriHostNameType HostNameType => Absolute(type);
        public int Port => Absolute(port);
        public bool IsDefaultPort => Absolute(port) == DefaultPort(scheme);
        public string Authority => Absolute(IsDefaultPort ? host : host + ":" + port);
        public string AbsolutePath => Absolute(path);
        public string Query => Absolute(query);
        public string Fragment => Absolute(fragment);
        public string PathAndQuery => Absolute(path + query);
        public bool IsFile => Absolute(scheme) == "file";
        public bool IsUnc => IsFile && host.Length != 0;
        public bool IsLoopback => Absolute(host) == "localhost" || (IsFile && host.Length == 0) || (type >= UriHostNameType.IPv4 && IPAddress.IsLoopback(IPAddress.Parse(DnsSafeHost)));

        private bool IsDrive => IsFile && path.Length > 1 && path[1] == ':';

        public string LocalPath
        {
            get
            {
                string p = Unescape(Absolute(path), "");
                return IsUnc ? "\\\\" + host + p.Replace('/', '\\') : IsDrive ? p.Replace('/', '\\') : p;
            }
        }

        /// <summary>The host in ASCII, `xn--bcher-kva.de` for `bücher.de`</summary>
        public string IdnHost
        {
            get
            {
                string h = DnsSafeHost;
                if (Encoding.ASCII.GetByteCount(h) == h.Length && !HasUnicode(h))
                    return h;
                string[] labels = h.Split('.');
                for (int i = 0; i < labels.Length; i++)
                    if (HasUnicode(labels[i]))
                        labels[i] = "xn--" + Punycode(labels[i]);
                return String.Join(".", labels);
            }
        }

        private static bool HasUnicode(string s)
        {
            foreach (char c in s)
                if (c >= 0x80)
                    return true;
            return false;
        }

        /* RFC 3492 */
        private static string Punycode(string label)
        {
            var b = new StringBuilder();
            var all = new List<int>();
            foreach (Rune r in label.EnumerateRunes())
            {
                all.Add(r.Value);
                if (r.IsAscii)
                    b.Append((char)r.Value);
            }
            int basic = b.Length, done = basic, n = 128, delta = 0, bias = 72;
            if (basic != 0)
                b.Append('-');
            while (done < all.Count)
            {
                int next = Int32.MaxValue;
                foreach (int c in all)
                    if (c >= n && c < next)
                        next = c;
                delta += (next - n) * (done + 1);
                n = next;
                foreach (int c in all)
                {
                    if (c < n)
                        delta++;
                    if (c != n)
                        continue;
                    int q = delta;
                    for (int k = 36; ; k += 36)
                    {
                        int t = k <= bias ? 1 : k >= bias + 26 ? 26 : k - bias;
                        int digit = q < t ? q : t + (q - t) % (36 - t);
                        b.Append((char)(digit < 26 ? 'a' + digit : '0' + digit - 26));
                        if (q < t)
                            break;
                        q = (q - t) / (36 - t);
                    }
                    delta = done == basic ? delta / 700 : delta / 2;
                    delta += delta / (done + 1);
                    int steps = 0;
                    for (; delta > 455; steps += 36)
                        delta /= 35;
                    bias = steps + 36 * delta / (delta + 38);
                    delta = 0;
                    done++;
                }
                delta++;
                n++;
            }
            return b.ToString();
        }

        public string[] Segments
        {
            get
            {
                string p = Absolute(path);
                var result = new List<string>();
                if (IsDrive)
                    p = "/" + p;
                for (int start = 0; start < p.Length;)
                {
                    int slash = p.IndexOf('/', start);
                    if (slash < 0)
                        slash = p.Length - 1;
                    result.Add(p.Substring(start, slash + 1 - start));
                    start = slash + 1;
                }
                return result.ToArray();
            }
        }

        private string Start(bool shown)
        {
            if (!hasAuthority)
                return scheme + ":";
            string u = shown ? Unescape(user, Kept) : user;
            return scheme + "://" + u + (hasUser ? "@" : "") + Authority + (IsDrive ? "/" : "");
        }

        private const string Kept = ";/?:@&=+$,#[]!'()*%\\";

        public string AbsoluteUri => Absolute(scheme) == null ? null : Start(false) + path + query + fragment;

        /// <summary>For people: without the escapes that are not needed to understand it</summary>
        public override string ToString() => scheme == null ? original : Start(true) + Unescape(path, Kept) + Unescape(query, Kept) + Unescape(fragment, Kept);

        public string GetLeftPart(UriPartial part)
        {
            Absolute(0);
            switch (part)
            {
                case UriPartial.Scheme: return scheme + (hasAuthority ? "://" : ":");
                case UriPartial.Authority: return hasAuthority ? Start(false) : "";
                case UriPartial.Path: return Start(false) + path;
                default: return Start(false) + path + query;
            }
        }

        /* ---- comparing ---- */

        /// <summary>Without the user and the fragment</summary>
        public override bool Equals(object comparand)
        {
            if (!(comparand is Uri u) && !(comparand is string text && TryCreate(text, UriKind.RelativeOrAbsolute, out u)))
                return false;
            if (scheme == null || u.scheme == null)
                return scheme == u.scheme && original == u.original;
            return scheme == u.scheme && host == u.host && port == u.port && path == u.path && query == u.query;
        }

        public override int GetHashCode() => (scheme == null ? original : scheme + host + port + path + query).GetHashCode();
        public static bool operator ==(Uri uri1, Uri uri2) => (object)uri1 == uri2 || ((object)uri1 != null && uri1.Equals(uri2));
        public static bool operator !=(Uri uri1, Uri uri2) => !(uri1 == uri2);

        private bool SameServer(Uri u) => scheme == u.scheme && host == u.host && port == u.port;

        public bool IsBaseOf(Uri uri)
        {
            if (!uri.IsAbsoluteUri)
                uri = new Uri(this, uri);
            string directory = path.Substring(0, path.LastIndexOf('/') + 1);
            return SameServer(uri) && uri.path.StartsWith(directory);
        }

        public Uri MakeRelativeUri(Uri uri)
        {
            if (uri == null)
                UrtRuntime.ArgumentNull("uri");
            Absolute(0);
            if (!SameServer(uri))
                return uri;
            string to = uri.path;
            int common = 0;
            for (int i = 0; i < path.Length && i < to.Length && path[i] == to[i]; i++)
                if (path[i] == '/')
                    common = i + 1;
            var b = new StringBuilder();
            if (path != to)
            {
                for (int i = common; i < path.Length; i++)
                    if (path[i] == '/')
                        b.Append("../");
                b.Append(to, common, to.Length - common);
                if (b.Length == 0)
                    b.Append("./");
            }
            return new Uri(b.Append(uri.query).Append(uri.fragment).ToString(), UriKind.Relative);
        }

        /* ---- checks ---- */

        public static bool CheckSchemeName(string schemeName)
        {
            if (String.IsNullOrEmpty(schemeName) || !IsLetter(schemeName[0]))
                return false;
            foreach (char c in schemeName)
                if (!IsLetter(c) && (uint)(c - '0') >= 10 && c != '+' && c != '-' && c != '.')
                    return false;
            return true;
        }

        public static UriHostNameType CheckHostName(string name)
        {
            if (String.IsNullOrEmpty(name) || name.Length > 255)
                return UriHostNameType.Unknown;
            if (IPAddress.TryParse(name, out IPAddress a))
                return a.AddressFamily == Net.Sockets.AddressFamily.InterNetwork ? UriHostNameType.IPv4 : UriHostNameType.IPv6;
            int start = 0;
            for (int i = 0; i <= name.Length; i++)
            {
                if (i == name.Length || name[i] == '.')
                {
                    if ((i == start && (i != name.Length || i == 0)) || i - start > 63)
                        return UriHostNameType.Unknown;
                    start = i + 1;
                    continue;
                }
                char c = name[i];
                if (c < 0x80 && !IsLetter(c) && (uint)(c - '0') >= 10 && c != '_' && (c != '-' || i == start))
                    return UriHostNameType.Unknown;
            }
            return UriHostNameType.Dns;
        }

        public static bool IsWellFormedUriString(string uriString, UriKind uriKind)
        {
            if (!TryCreate(uriString, uriKind, out Uri u))
                return false;
            for (int i = 0; i < uriString.Length; i++)
                if (uriString[i] == '%' && HexAt(uriString, i) < 0)
                    return false;
            return Escape(uriString, InPath + "?#%") == uriString;
        }
    }

    public class UriBuilder
    {
        private string scheme = "http", host = "localhost", path = "/", query = "", fragment = "";
        private int port = -1;

        public UriBuilder() { }
        public UriBuilder(string uri) : this(Find(uri)) { }

        public UriBuilder(Uri uri)
        {
            if (uri == null)
                UrtRuntime.ArgumentNull("uri");
            scheme = uri.Scheme;
            host = uri.Host;
            port = uri.Port;
            path = uri.AbsolutePath;
            query = uri.Query;
            fragment = uri.Fragment;
            string[] user = uri.UserInfo.Split(new[] { ':' }, 2);
            UserName = user[0];
            if (user.Length == 2)
                Password = user[1];
        }

        public UriBuilder(string schemeName, string hostName) : this(schemeName, hostName, -1) { }

        public UriBuilder(string scheme, string host, int portNumber)
        {
            Scheme = scheme;
            Host = host;
            Port = portNumber;
        }

        public UriBuilder(string scheme, string host, int port, string pathValue) : this(scheme, host, port) { Path = pathValue; }

        private static Uri Find(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out Uri u) ? u : new Uri("http://" + uri);

        public string UserName { get; set; } = "";
        public string Password { get; set; } = "";

        public string Scheme
        {
            get => scheme;
            set
            {
                int colon = (value ?? "").IndexOf(':');
                scheme = (colon < 0 ? value ?? "" : value.Substring(0, colon)).ToLowerInvariant();
                if (scheme.Length != 0 && !Uri.CheckSchemeName(scheme))
                    throw new ArgumentException("Invalid URI: The URI scheme is not valid.", "value");
            }
        }

        public string Host
        {
            get => host;
            set => host = value == null ? "" : value.IndexOf(':') >= 0 && value[0] != '[' ? "[" + value + "]" : value;
        }

        /// <summary>-1: the one of the scheme</summary>
        public int Port
        {
            get => port;
            set
            {
                if (value < -1 || value > 65535)
                    UrtRuntime.ArgumentOutOfRange("value");
                port = value;
            }
        }

        public string Path
        {
            get => path;
            set => path = String.IsNullOrEmpty(value) ? "/" : Uri.EscapeUriString(Uri.UnescapeDataString(value.Replace('\\', '/'))).Replace("?", "%3F").Replace("#", "%23");
        }

        public string Query
        {
            get => query;
            set => query = String.IsNullOrEmpty(value) || value[0] == '?' ? value ?? "" : "?" + value;
        }

        public string Fragment
        {
            get => fragment;
            set => fragment = String.IsNullOrEmpty(value) || value[0] == '#' ? value ?? "" : "#" + value;
        }

        public Uri Uri => new Uri(ToString());

        public override string ToString()
        {
            string user = UserName + (Password.Length != 0 ? ":" + Password : "");
            return scheme + "://" + user + (user.Length != 0 ? "@" : "") + host + (port >= 0 ? ":" + port : "") + (path.Length != 0 && path[0] != '/' ? "/" : "") + path + query + fragment;
        }
    }
}
