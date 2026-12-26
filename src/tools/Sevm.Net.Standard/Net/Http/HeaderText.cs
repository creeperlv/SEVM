using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System.Net.Http.Headers
{
    /// <summary>What a header contains: how its text is split, checked and written</summary>
    internal enum HeaderKind
    {
        Text, Tokens, Number, Date, Uri, Host, Mail, Media, Accepted, Quality, Products, Product, Pairs, Tags, Tag, Cache, Login, Logins,
        Range, ContentRange, Disposition, Codings, Retry
    }

    internal static class HeaderText
    {
        internal const string Months = "JanFebMarAprMayJunJulAugSepOctNovDec";

        internal static bool IsTokenChar(char c) => c > ' ' && c < 0x7F && "()<>@,;:\\\"/[]?={}".IndexOf(c) < 0;

        internal static bool IsToken(string s)
        {
            if (String.IsNullOrEmpty(s))
                return false;
            foreach (char c in s)
                if (!IsTokenChar(c))
                    return false;
            return true;
        }

        internal static void CheckToken(string s, string name)
        {
            if (String.IsNullOrEmpty(s))
                throw new ArgumentException("The value cannot be an empty string.", name);
            if (!IsToken(s))
                throw Bad(s);
        }

        internal static Exception Bad(string s) => new FormatException("The format of value '" + (s ?? "<null>") + "' is invalid.");
        internal static bool IsQuoted(string s) => s.Length >= 2 && s[0] == '"' && EndOfQuotes(s, 0) == s.Length;

        /* After the closing quote or bracket, or -1 */
        private static int EndOfQuotes(string s, int at)
        {
            char close = s[at] == '(' ? ')' : '"';
            for (int i = at + 1; i < s.Length; i++)
            {
                if (s[i] == close)
                    return i + 1;
                if (s[i] == '\\')
                    i++;
                else if (close == ')' && s[i] == '(')
                {
                    i = EndOfQuotes(s, i) - 1;
                    if (i < 0)
                        return -1;
                }
            }
            return -1;
        }

        /* Splits outside of quotes and brackets, without the space around the parts. null: a quote has no end. */
        internal static List<string> Split(string s, char separator)
        {
            var result = new List<string>();
            int start = 0;
            for (int i = 0; i <= s.Length; i++)
            {
                if (i == s.Length || s[i] == separator)
                {
                    result.Add(s.Substring(start, i - start).Trim());
                    start = i + 1;
                }
                else if (s[i] == '"' || (s[i] == '(' && separator == ' '))
                {
                    i = EndOfQuotes(s, i) - 1;
                    if (i < 0)
                        return null;
                }
            }
            return result;
        }

        /* `name=value; name`, from this part on */
        internal static bool Pairs(List<string> parts, int from, List<NameValueHeaderValue> to)
        {
            for (int i = from; i < parts.Count; i++)
            {
                if (!NameValueHeaderValue.TryParse(parts[i], out NameValueHeaderValue v))
                    return false;
                to.Add(v);
            }
            return true;
        }

        internal static string With(string start, List<NameValueHeaderValue> parameters)
        {
            foreach (NameValueHeaderValue p in parameters)
                start += "; " + p;
            return start;
        }

        internal static bool Quality(string s, out double value) =>
            Double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value <= 1;

        internal static string Quality(double value)
        {
            if (!(value >= 0 && value <= 1))
                throw new ArgumentOutOfRangeException("value");
            return value.ToString("0.0##", CultureInfo.InvariantCulture);
        }

        /* ---- dates ---- */

        internal static string Date(DateTimeOffset d) => d.ToString("r");

        /* `Sun, 06 Nov 1994 08:49:37 GMT`, `Sunday, 06-Nov-94 08:49:37 GMT` and `Sun Nov  6 08:49:37 1994` */
        internal static bool TryDate(string s, out DateTimeOffset result)
        {
            result = default(DateTimeOffset);
            var parts = new List<string>();
            foreach (string p in s.Replace(',', ' ').Replace('-', ' ').Split(' '))
                if (p.Length != 0)
                    parts.Add(p);
            if (parts.Count < 5 || parts.Count > 6)
                return false;
            bool old = parts[1].Length == 3 && parts[1][0] > '9'; /* the last form */
            string month = parts[old ? 1 : 2];
            int m = month.Length == 3 ? Months.IndexOf(month, StringComparison.OrdinalIgnoreCase) : -1;
            string[] clock = parts[old ? 3 : 4].Split(':');
            if (m < 0 || m % 3 != 0 || clock.Length != 3 || (!old && parts.Count == 6 && parts[5] != "GMT" && parts[5] != "UTC")
                || !Number(parts[old ? 2 : 1], out int day) || !Number(parts[old ? 4 : 3], out int year)
                || !Number(clock[0], out int hour) || !Number(clock[1], out int minute) || !Number(clock[2], out int second))
                return false;
            if (year < 100)
                year += year < 50 ? 2000 : 1900;
            m = m / 3 + 1;
            if (year < 1 || year > 9999 || day < 1 || day > DateTime.DaysInMonth(year, m) || hour > 23 || minute > 59 || second > 59)
                return false;
            result = new DateTimeOffset(new DateTime(year, m, day, hour, minute, second), TimeSpan.Zero);
            return true;
        }

        internal static bool Number(string s, out int value) => Int32.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        internal static bool Number(string s, out long value) => Int64.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        /* ---- names ---- */

        internal const int Request = 1, Response = 2, Content = 4;

        /// <summary>false: any text, in any message</summary>
        internal static bool Known(string name, out int where, out HeaderKind kind)
        {
            kind = HeaderKind.Text;
            where = Request;
            switch (name.ToLowerInvariant())
            {
                case "accept": kind = HeaderKind.Accepted; return true;
                case "accept-charset":
                case "accept-encoding":
                case "accept-language": kind = HeaderKind.Quality; return true;
                case "authorization":
                case "proxy-authorization": kind = HeaderKind.Login; return true;
                case "cookie": return true;
                case "expect": kind = HeaderKind.Pairs; return true;
                case "from": kind = HeaderKind.Mail; return true;
                case "host": kind = HeaderKind.Host; return true;
                case "if-match":
                case "if-none-match": kind = HeaderKind.Tags; return true;
                case "if-modified-since":
                case "if-unmodified-since": kind = HeaderKind.Date; return true;
                case "if-range": return true;
                case "max-forwards": kind = HeaderKind.Number; return true;
                case "range": kind = HeaderKind.Range; return true;
                case "referer": kind = HeaderKind.Uri; return true;
                case "te": return true;
                case "user-agent": kind = HeaderKind.Products; return true;
            }
            where = Request | Response;
            switch (name.ToLowerInvariant())
            {
                case "cache-control": kind = HeaderKind.Cache; return true;
                case "connection":
                case "trailer": kind = HeaderKind.Tokens; return true;
                case "date": kind = HeaderKind.Date; return true;
                case "pragma": kind = HeaderKind.Pairs; return true;
                case "transfer-encoding": kind = HeaderKind.Codings; return true;
                case "upgrade": kind = HeaderKind.Product; return true;
                case "via":
                case "warning": return true;
            }
            where = Response;
            switch (name.ToLowerInvariant())
            {
                case "accept-ranges":
                case "vary": kind = HeaderKind.Tokens; return true;
                case "age": kind = HeaderKind.Number; return true;
                case "etag": kind = HeaderKind.Tag; return true;
                case "location": kind = HeaderKind.Uri; return true;
                case "proxy-authenticate":
                case "www-authenticate": kind = HeaderKind.Logins; return true;
                case "retry-after": kind = HeaderKind.Retry; return true;
                case "server": kind = HeaderKind.Products; return true;
            }
            where = Content;
            switch (name.ToLowerInvariant())
            {
                case "allow":
                case "content-encoding":
                case "content-language": kind = HeaderKind.Tokens; return true;
                case "content-disposition": kind = HeaderKind.Disposition; return true;
                case "content-length": kind = HeaderKind.Number; return true;
                case "content-location": kind = HeaderKind.Uri; return true;
                case "content-md5": return true;
                case "content-range": kind = HeaderKind.ContentRange; return true;
                case "content-type": kind = HeaderKind.Media; return true;
                case "expires":
                case "last-modified": kind = HeaderKind.Date; return true;
            }
            where = Request | Response | Content;
            return false;
        }

        internal static string Separator(string name, HeaderKind kind) =>
            kind == HeaderKind.Products ? " " : name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? "; " : ", ";

        /// <summary>The values in this text, as they are written. null: it is wrong.</summary>
        internal static List<string> Values(HeaderKind kind, string s)
        {
            s = s.Trim();
            var result = new List<string>();
            switch (kind)
            {
                case HeaderKind.Text: result.Add(s); return result;
                case HeaderKind.Cache: return One(result, CacheControlHeaderValue.TryParse(s, out CacheControlHeaderValue c) ? c : null);
                case HeaderKind.Logins: return Logins(s);
                case HeaderKind.Products:
                    foreach (string part in Split(s, ' ') ?? result)
                    {
                        if (part.Length == 0)
                            continue;
                        if (!ProductInfoHeaderValue.TryParse(part, out ProductInfoHeaderValue p))
                            return null;
                        result.Add(p.ToString());
                    }
                    return result.Count == 0 ? null : result;
                case HeaderKind.Tokens:
                case HeaderKind.Accepted:
                case HeaderKind.Quality:
                case HeaderKind.Product:
                case HeaderKind.Pairs:
                case HeaderKind.Tags:
                case HeaderKind.Codings:
                    foreach (string part in Split(s, ',') ?? result)
                    {
                        if (part.Length == 0)
                            continue;
                        string one = Written(kind, part);
                        if (one == null)
                            return null;
                        result.Add(one);
                    }
                    return result.Count == 0 && s.Length != 0 ? null : result;
                default:
                    string all = Written(kind, s);
                    if (all == null)
                        return null;
                    result.Add(all);
                    return result;
            }
        }

        private static List<string> One(List<string> list, object value)
        {
            if (value == null)
                return null;
            list.Add(value.ToString());
            return list;
        }

        private static string Written(HeaderKind kind, string s)
        {
            switch (kind)
            {
                case HeaderKind.Tokens: return IsToken(s) ? s : null;
                case HeaderKind.Number: return Number(s, out long n) ? n.ToString() : null;
                case HeaderKind.Date: return TryDate(s, out DateTimeOffset d) ? Date(d) : null;
                case HeaderKind.Uri: return System.Uri.TryCreate(s, UriKind.RelativeOrAbsolute, out System.Uri u) ? Written(u) : null;
                case HeaderKind.Host: return s.Length != 0 && System.Uri.TryCreate("http://" + s + "/", UriKind.Absolute, out System.Uri h) && h.AbsolutePath == "/" && h.UserInfo.Length == 0 ? s : null;
                case HeaderKind.Mail: return s.IndexOf('@') > 0 ? s : null;
                case HeaderKind.Media: return MediaTypeHeaderValue.TryParse(s, out MediaTypeHeaderValue m) ? m.ToString() : null;
                case HeaderKind.Accepted: return MediaTypeWithQualityHeaderValue.TryParse(s, out MediaTypeWithQualityHeaderValue a) ? a.ToString() : null;
                case HeaderKind.Quality: return StringWithQualityHeaderValue.TryParse(s, out StringWithQualityHeaderValue q) ? q.ToString() : null;
                case HeaderKind.Product: return ProductHeaderValue.TryParse(s, out ProductHeaderValue p) ? p.ToString() : null;
                case HeaderKind.Pairs: return NameValueHeaderValue.TryParse(s, out NameValueHeaderValue v) ? v.ToString() : null;
                case HeaderKind.Tag:
                case HeaderKind.Tags: return EntityTagHeaderValue.TryParse(s, kind == HeaderKind.Tags, out EntityTagHeaderValue t) ? t.ToString() : null;
                case HeaderKind.Login: return AuthenticationHeaderValue.TryParse(s, out AuthenticationHeaderValue l) ? l.ToString() : null;
                case HeaderKind.Range: return RangeHeaderValue.TryParse(s, out RangeHeaderValue r) ? r.ToString() : null;
                case HeaderKind.ContentRange: return ContentRangeHeaderValue.TryParse(s, out ContentRangeHeaderValue c) ? c.ToString() : null;
                case HeaderKind.Disposition: return ContentDispositionHeaderValue.TryParse(s, out ContentDispositionHeaderValue o) ? o.ToString() : null;
                case HeaderKind.Codings: return TransferCodingHeaderValue.TryParse(s, out TransferCodingHeaderValue e) ? e.ToString() : null;
                case HeaderKind.Retry: return RetryConditionHeaderValue.TryParse(s, out RetryConditionHeaderValue w) ? w.ToString() : null;
                default: return s;
            }
        }

        internal static string Written(Uri u) => u.IsAbsoluteUri ? u.AbsoluteUri : u.OriginalString;

        /* `Basic realm="a", Digest realm="b", nonce="c"`: a comma separates logins and parameters. */
        private static List<string> Logins(string s)
        {
            var result = new List<string>();
            foreach (string part in Split(s, ',') ?? result)
            {
                if (part.Length == 0)
                    continue;
                int end = 0;
                while (end < part.Length && IsTokenChar(part[end]))
                    end++;
                bool starts = end != 0 && (end == part.Length || (part[end] == ' ' && !part.Substring(end).TrimStart().StartsWith("=")));
                if (starts)
                    result.Add(part);
                else if (result.Count == 0)
                    return null;
                else
                    result[result.Count - 1] += ", " + part;
            }
            return result.Count == 0 ? null : result;
        }
    }
}
