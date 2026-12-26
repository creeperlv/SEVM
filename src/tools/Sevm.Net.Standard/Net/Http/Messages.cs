using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Text;

namespace System.Net
{
    public enum HttpStatusCode
    {
        Continue = 100, SwitchingProtocols = 101, Processing = 102, EarlyHints = 103,
        OK = 200, Created = 201, Accepted = 202, NonAuthoritativeInformation = 203, NoContent = 204, ResetContent = 205, PartialContent = 206, MultiStatus = 207,
        AlreadyReported = 208, IMUsed = 226,
        MultipleChoices = 300, Ambiguous = 300, MovedPermanently = 301, Moved = 301, Found = 302, Redirect = 302, SeeOther = 303, RedirectMethod = 303,
        NotModified = 304, UseProxy = 305, Unused = 306, TemporaryRedirect = 307, RedirectKeepVerb = 307, PermanentRedirect = 308,
        BadRequest = 400, Unauthorized = 401, PaymentRequired = 402, Forbidden = 403, NotFound = 404, MethodNotAllowed = 405, NotAcceptable = 406,
        ProxyAuthenticationRequired = 407, RequestTimeout = 408, Conflict = 409, Gone = 410, LengthRequired = 411, PreconditionFailed = 412,
        RequestEntityTooLarge = 413, RequestUriTooLong = 414, UnsupportedMediaType = 415, RequestedRangeNotSatisfiable = 416, ExpectationFailed = 417,
        MisdirectedRequest = 421, UnprocessableEntity = 422, UnprocessableContent = 422, Locked = 423, FailedDependency = 424, UpgradeRequired = 426,
        PreconditionRequired = 428, TooManyRequests = 429, RequestHeaderFieldsTooLarge = 431, UnavailableForLegalReasons = 451,
        InternalServerError = 500, NotImplemented = 501, BadGateway = 502, ServiceUnavailable = 503, GatewayTimeout = 504, HttpVersionNotSupported = 505,
        VariantAlsoNegotiates = 506, InsufficientStorage = 507, LoopDetected = 508, NotExtended = 510, NetworkAuthenticationRequired = 511
    }

    public static class HttpVersion
    {
        public static readonly Version Unknown = new Version(0, 0), Version10 = new Version(1, 0), Version11 = new Version(1, 1), Version20 = new Version(2, 0), Version30 = new Version(3, 0);
    }

    /// <summary>Details of a connection. Nothing uses it here.</summary>
    public abstract class TransportContext { }

    public static class WebUtility
    {
        /// <summary>For a query or a form: a space becomes `+`.</summary>
        public static string UrlEncode(string value)
        {
            if (value == null)
                return null;
            var b = new StringBuilder(value.Length + 16);
            foreach (char c in value)
            {
                if ((c | 32) >= 'a' && (c | 32) <= 'z' || c >= '0' && c <= '9' || "-_.!*()".IndexOf(c) >= 0)
                    b.Append(c);
                else if (c == ' ')
                    b.Append('+');
                else
                    b.Append(Uri.HexEscape(c));
            }
            return b.ToString();
        }

        public static string UrlDecode(string encodedValue) => encodedValue == null ? null : Uri.UnescapeDataString(encodedValue.Replace('+', ' '));
    }
}

namespace System.Net.Http
{
    public enum HttpCompletionOption { ResponseContentRead, ResponseHeadersRead }
    public enum HttpVersionPolicy { RequestVersionOrLower, RequestVersionOrHigher, RequestVersionExact }

    public enum HttpRequestError
    {
        Unknown, NameResolutionError, ConnectionError, SecureConnectionError, HttpProtocolError, ExtendedConnectNotSupported, VersionNegotiationError,
        UserAuthenticationError, ProxyTunnelError, InvalidResponse, ResponseEnded, ConfigurationLimitExceeded
    }

    public class HttpRequestException : Exception
    {
        public HttpRequestException() : this(null, null) { }
        public HttpRequestException(string message) : this(message, null) { }
        public HttpRequestException(string message, Exception inner) : this(HttpRequestError.Unknown, message, inner, null) { }
        public HttpRequestException(string message, Exception inner, HttpStatusCode? statusCode) : this(HttpRequestError.Unknown, message, inner, statusCode) { }

        public HttpRequestException(HttpRequestError httpRequestError, string message = null, Exception inner = null, HttpStatusCode? statusCode = null) : base(message, inner)
        {
            HttpRequestError = httpRequestError;
            StatusCode = statusCode;
        }

        public HttpRequestError HttpRequestError { get; }
        public HttpStatusCode? StatusCode { get; }
    }

    /// <summary>A problem while a body is read</summary>
    public class HttpIOException : IOException
    {
        public HttpIOException(HttpRequestError httpRequestError, string message = null, Exception innerException = null) : base(message, innerException) { HttpRequestError = httpRequestError; }

        public HttpRequestError HttpRequestError { get; }
        public override string Message => base.Message + " (" + HttpRequestError + ")";
    }

    public class HttpMethod : IEquatable<HttpMethod>
    {
        public static HttpMethod Get { get; } = new HttpMethod("GET");
        public static HttpMethod Put { get; } = new HttpMethod("PUT");
        public static HttpMethod Post { get; } = new HttpMethod("POST");
        public static HttpMethod Delete { get; } = new HttpMethod("DELETE");
        public static HttpMethod Head { get; } = new HttpMethod("HEAD");
        public static HttpMethod Options { get; } = new HttpMethod("OPTIONS");
        public static HttpMethod Trace { get; } = new HttpMethod("TRACE");
        public static HttpMethod Patch { get; } = new HttpMethod("PATCH");
        public static HttpMethod Connect { get; } = new HttpMethod("CONNECT");

        public HttpMethod(string method)
        {
            if (String.IsNullOrEmpty(method))
                throw new ArgumentException("The value cannot be an empty string.", "method");
            if (!HeaderText.IsToken(method))
                throw new FormatException("The format of the HTTP method is invalid.");
            Method = method;
        }

        public string Method { get; }

        /* `get` is sent as `GET`. */
        internal string Normal
        {
            get
            {
                string upper = Method.ToUpperInvariant();
                switch (upper)
                {
                    case "GET":
                    case "PUT":
                    case "POST":
                    case "DELETE":
                    case "HEAD":
                    case "OPTIONS":
                    case "TRACE":
                    case "PATCH":
                    case "CONNECT": return upper;
                    default: return Method;
                }
            }
        }

        internal bool Is(HttpMethod other) => Normal == other.Method;
        public bool Equals(HttpMethod other) => (object)other != null && Method.Equals(other.Method, StringComparison.OrdinalIgnoreCase);
        public override bool Equals(object obj) => Equals(obj as HttpMethod);
        public override int GetHashCode() => Method.ToUpperInvariant().GetHashCode();
        public static bool operator ==(HttpMethod left, HttpMethod right) => (object)left == null ? (object)right == null : left.Equals(right);
        public static bool operator !=(HttpMethod left, HttpMethod right) => !(left == right);
        public override string ToString() => Method;
    }

    public class HttpRequestMessage : IDisposable
    {
        private HttpMethod method;
        private Version version = HttpVersion.Version11;
        internal bool Sent, Disposed;

        public HttpRequestMessage() : this(HttpMethod.Get, (Uri)null) { }

        public HttpRequestMessage(HttpMethod method, Uri requestUri)
        {
            Method = method;
            RequestUri = requestUri;
        }

        public HttpRequestMessage(HttpMethod method, string requestUri) : this(method, String.IsNullOrEmpty(requestUri) ? null : new Uri(requestUri, UriKind.RelativeOrAbsolute)) { }

        public HttpMethod Method
        {
            get => method;
            set
            {
                if (value == null)
                    UrtRuntime.ArgumentNull("value");
                method = value;
            }
        }

        public Uri RequestUri { get; set; }
        public HttpContent Content { get; set; }
        public HttpRequestHeaders Headers { get; } = new HttpRequestHeaders();
        public HttpVersionPolicy VersionPolicy { get; set; }

        /// <summary>Data for handlers. It is not sent.</summary>
        public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>();

        public Version Version
        {
            get => version;
            set
            {
                if (value == null)
                    UrtRuntime.ArgumentNull("value");
                version = value;
            }
        }

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (Disposed)
                return;
            Disposed = true;
            Content?.Dispose();
        }

        public override string ToString()
        {
            var b = new StringBuilder();
            b.Append("Method: ").Append(method.ToString()).Append(", RequestUri: '").Append(RequestUri == null ? "<null>" : RequestUri.ToString()).Append("', Version: ").Append(version.ToString())
                .Append(", Content: ").Append(Content == null ? "<null>" : Content.ToString()).Append(", Headers:").Append(Environment.NewLine);
            HttpHeaders.Dump(b, Headers, Content?.Headers);
            return b.ToString();
        }
    }

    public class HttpResponseMessage : IDisposable
    {
        private string reason;
        private HttpStatusCode status;
        private Version version = HttpVersion.Version11;

        public HttpResponseMessage() : this(HttpStatusCode.OK) { }
        public HttpResponseMessage(HttpStatusCode statusCode) { StatusCode = statusCode; }

        public HttpStatusCode StatusCode
        {
            get => status;
            set
            {
                if (value < 0 || (int)value > 999)
                    UrtRuntime.ArgumentOutOfRange("value");
                status = value;
            }
        }

        public string ReasonPhrase
        {
            get => reason ?? Reason((int)status);
            set
            {
                if (value != null && (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0))
                    throw new FormatException("The reason phrase must not contain new-line characters.");
                reason = value;
            }
        }

        public Version Version
        {
            get => version;
            set
            {
                if (value == null)
                    UrtRuntime.ArgumentNull("value");
                version = value;
            }
        }

        public HttpContent Content { get; set; } = new EmptyContent();
        public HttpResponseHeaders Headers { get; } = new HttpResponseHeaders();
        public HttpResponseHeaders TrailingHeaders { get; } = new HttpResponseHeaders(true);
        public HttpRequestMessage RequestMessage { get; set; }
        public bool IsSuccessStatusCode => (int)status >= 200 && (int)status <= 299;

        public HttpResponseMessage EnsureSuccessStatusCode()
        {
            if (IsSuccessStatusCode)
                return this;
            string text = ReasonPhrase;
            throw new HttpRequestException("Response status code does not indicate success: " + (int)status + (String.IsNullOrEmpty(text) ? "" : " (" + text + ")") + ".", null, status);
        }

        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool disposing) => Content?.Dispose();

        public override string ToString()
        {
            var b = new StringBuilder();
            b.Append("StatusCode: ").Append((int)status).Append(", ReasonPhrase: '").Append(ReasonPhrase ?? "<null>").Append("', Version: ").Append(version.ToString())
                .Append(", Content: ").Append(Content == null || Content is EmptyContent ? "<null>" : Content.ToString()).Append(", Headers:").Append(Environment.NewLine);
            HttpHeaders.Dump(b, Headers, Content?.Headers);
            return b.ToString();
        }

        private static string Reason(int code)
        {
            switch (code)
            {
                case 100: return "Continue";
                case 101: return "Switching Protocols";
                case 102: return "Processing";
                case 103: return "Early Hints";
                case 200: return "OK";
                case 201: return "Created";
                case 202: return "Accepted";
                case 203: return "Non-Authoritative Information";
                case 204: return "No Content";
                case 205: return "Reset Content";
                case 206: return "Partial Content";
                case 207: return "Multi-Status";
                case 208: return "Already Reported";
                case 226: return "IM Used";
                case 300: return "Multiple Choices";
                case 301: return "Moved Permanently";
                case 302: return "Found";
                case 303: return "See Other";
                case 304: return "Not Modified";
                case 305: return "Use Proxy";
                case 307: return "Temporary Redirect";
                case 308: return "Permanent Redirect";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 402: return "Payment Required";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 406: return "Not Acceptable";
                case 407: return "Proxy Authentication Required";
                case 408: return "Request Timeout";
                case 409: return "Conflict";
                case 410: return "Gone";
                case 411: return "Length Required";
                case 412: return "Precondition Failed";
                case 413: return "Request Entity Too Large";
                case 414: return "Request-Uri Too Long";
                case 415: return "Unsupported Media Type";
                case 416: return "Requested Range Not Satisfiable";
                case 417: return "Expectation Failed";
                case 421: return "Misdirected Request";
                case 422: return "Unprocessable Entity";
                case 423: return "Locked";
                case 424: return "Failed Dependency";
                case 426: return "Upgrade Required";
                case 428: return "Precondition Required";
                case 429: return "Too Many Requests";
                case 431: return "Request Header Fields Too Large";
                case 451: return "Unavailable For Legal Reasons";
                case 500: return "Internal Server Error";
                case 501: return "Not Implemented";
                case 502: return "Bad Gateway";
                case 503: return "Service Unavailable";
                case 504: return "Gateway Timeout";
                case 505: return "Http Version Not Supported";
                case 506: return "Variant Also Negotiates";
                case 507: return "Insufficient Storage";
                case 508: return "Loop Detected";
                case 510: return "Not Extended";
                case 511: return "Network Authentication Required";
                default: return null;
            }
        }
    }
}
