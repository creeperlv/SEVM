using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    [Flags]
    public enum DecompressionMethods { None = 0, GZip = 1, Deflate = 2, Brotli = 4, All = -1 }
}

namespace Sevm.Net.Standard
{
    /// <summary>
    /// HttpClient uses SslStream for `https`, which needs a host with TLS. A program with a TLS of its own sets `Connect`. It
    /// gets the connection and the name of the server, checks the certificate, and returns a stream for the data.
    /// </summary>
    public static class Tls
    {
        public static Func<Stream, string, CancellationToken, Task<Stream>> Connect { get; set; }
    }
}

namespace System.Net.Http
{
    public sealed class SocketsHttpConnectionContext
    {
        internal SocketsHttpConnectionContext(DnsEndPoint endPoint, HttpRequestMessage request)
        {
            DnsEndPoint = endPoint;
            InitialRequestMessage = request;
        }

        public DnsEndPoint DnsEndPoint { get; }
        public HttpRequestMessage InitialRequestMessage { get; }
    }

    /// <summary>HTTP/1.1 over sockets, with connections that serve several requests</summary>
    public sealed class SocketsHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, ConnectionPool> pools = new Dictionary<string, ConnectionPool>();
        private CookieContainer cookies;
        private SslClientAuthenticationOptions sslOptions;
        internal Func<HttpRequestMessage, X509Certificate2, X509Chain, SslPolicyErrors, bool> Validation; /* of HttpClientHandler */
        private int redirections = 50, connections = Int32.MaxValue, headersLength = 64;
        private TimeSpan connectTimeout = Forever, idle = TimeSpan.FromMinutes(1), lifetime = Forever, continueTimeout = TimeSpan.FromSeconds(1);
        private bool started, disposed;

        internal static readonly TimeSpan Forever = TimeSpan.FromMilliseconds(-1);

        public static bool IsSupported => true;
        public bool AllowAutoRedirect { get; set; } = true;
        public bool UseCookies { get; set; } = true;
        public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>();

        /// <summary>Makes the connection in place of the socket of this library</summary>
        public Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> ConnectCallback { get; set; }

        public CookieContainer CookieContainer
        {
            get => cookies ?? (cookies = new CookieContainer());
            set => cookies = value;
        }

        /// <summary>For `https`. `TargetHost` has no effect: the name comes from the header `Host` or from the address.</summary>
        public SslClientAuthenticationOptions SslOptions
        {
            get => sslOptions ?? (sslOptions = new SslClientAuthenticationOptions());
            set => sslOptions = value;
        }

        /// <summary>There is no proxy here.</summary>
        public bool UseProxy
        {
            get => false;
            set
            {
                if (value)
                    throw new NotSupportedException("This library cannot use a proxy.");
            }
        }

        /// <summary>There is no decompression here.</summary>
        public DecompressionMethods AutomaticDecompression
        {
            get => DecompressionMethods.None;
            set
            {
                if (value != DecompressionMethods.None)
                    throw new NotSupportedException("This library cannot decompress.");
            }
        }

        private T Checked<T>(T value, bool good)
        {
            if (started)
                throw new InvalidOperationException("This instance has already started one or more requests. Properties can only be modified before sending the first request.");
            if (!good)
                UrtRuntime.ArgumentOutOfRange("value");
            return value;
        }

        public int MaxAutomaticRedirections
        {
            get => redirections;
            set => redirections = Checked(value, value > 0);
        }

        public int MaxConnectionsPerServer
        {
            get => connections;
            set => connections = Checked(value, value > 0);
        }

        /// <summary>In units of 1024 bytes</summary>
        public int MaxResponseHeadersLength
        {
            get => headersLength;
            set => headersLength = Checked(value, value > 0);
        }

        public TimeSpan ConnectTimeout
        {
            get => connectTimeout;
            set => connectTimeout = Checked(value, value > TimeSpan.Zero || value == Forever);
        }

        public TimeSpan PooledConnectionIdleTimeout
        {
            get => idle;
            set => idle = Checked(value, value >= TimeSpan.Zero || value == Forever);
        }

        public TimeSpan PooledConnectionLifetime
        {
            get => lifetime;
            set => lifetime = Checked(value, value >= TimeSpan.Zero || value == Forever);
        }

        /// <summary>How long a request with `Expect: 100-continue` waits before it sends its body</summary>
        public TimeSpan Expect100ContinueTimeout
        {
            get => continueTimeout;
            set => continueTimeout = Checked(value, value >= TimeSpan.Zero || value == Forever);
        }

        /* The name for the certificate. As in .NET, a header `Host` is more important than the address. */
        private static string SecureName(Uri uri, string header)
        {
            if (header == null)
                return uri.IdnHost;
            int end = header.StartsWith("[") ? header.IndexOf(']') : header.IndexOf(':');
            return header.StartsWith("[") ? header.Substring(1, Math.Max(end, 1) - 1) : end < 0 ? header : header.Substring(0, end);
        }

        private ConnectionPool Pool(Uri uri, string header)
        {
            string name = uri.Scheme == "https" ? SecureName(uri, header).ToLowerInvariant() : "";
            string key = uri.Scheme + "://" + uri.Authority.ToLowerInvariant() + " " + name; /* A connection is good only for the name it was checked for. */
            using (new Gate(pools))
            {
                if (disposed)
                    throw new ObjectDisposedException("System.Net.Http.SocketsHttpHandler");
                started = true;
                if (!pools.TryGetValue(key, out ConnectionPool p))
                    pools[key] = p = new ConnectionPool(this, uri, name);
                return p;
            }
        }

        protected internal override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri == null || !request.RequestUri.IsAbsoluteUri)
                throw new InvalidOperationException("An invalid request URI was provided. Either the request URI must be an absolute URI or BaseAddress must be set.");
            if (request.Version.Major > 1 && request.VersionPolicy != HttpVersionPolicy.RequestVersionOrLower)
                throw new HttpRequestException(HttpRequestError.VersionNegotiationError, "Requesting HTTP version " + request.Version + " with version policy " + request.VersionPolicy + " while unable to establish HTTP/2 connection.");
            Uri uri = Check(request.RequestUri);
            if (request.Content == null && request.Headers.TransferEncodingChunked == true)
                throw new HttpRequestException("An error occurred while sending the request.", new InvalidOperationException("'Transfer-Encoding: chunked' header can not be used when content object is not specified."));
            for (int count = 0; ; count++)
            {
                HttpResponseMessage r = await Pool(uri, request.Headers.Host).Send(request, uri, UseCookies ? CookieContainer.GetCookieHeader(uri) : "", cancellationToken);
                r.RequestMessage = request;
                if (UseCookies && r.Headers.TryGetValues("Set-Cookie", out IEnumerable<string> set))
                    foreach (string c in set)
                        Take(uri, c);
                Uri to = AllowAutoRedirect && count < redirections ? Target(uri, r) : null;
                if (to == null)
                    return r;
                r.Dispose();
                int code = (int)r.StatusCode;
                if ((code <= 302 && request.Method.Is(HttpMethod.Post)) || (code == 303 && !request.Method.Is(HttpMethod.Get) && !request.Method.Is(HttpMethod.Head)))
                {
                    request.Method = HttpMethod.Get;
                    request.Content = null;
                    if (request.Headers.TransferEncodingChunked == true)
                        request.Headers.TransferEncodingChunked = false;
                }
                request.Headers.Authorization = null; /* It was for the first server. */
                request.RequestUri = uri = to;
            }
        }

        private static Uri Check(Uri uri)
        {
            if (uri.Scheme != "http" && uri.Scheme != "https")
                throw new NotSupportedException("The '" + uri.Scheme + "' scheme is not supported.");
            return uri;
        }

        private void Take(Uri uri, string cookie)
        {
            try
            {
                CookieContainer.SetCookies(uri, cookie);
            }
            catch (CookieException)
            {
                /* As in .NET, a cookie that is wrong is not an error of the request. */
            }
        }

        private static Uri Target(Uri from, HttpResponseMessage r)
        {
            int code = (int)r.StatusCode;
            Uri to = r.Headers.Location;
            if (to == null || !(code >= 300 && code <= 303 || code == 307 || code == 308))
                return null;
            if (!to.IsAbsoluteUri && !Uri.TryCreate(from, to, out to))
                return null;
            if (from.Fragment.Length != 0 && to.Fragment.Length == 0)
                to = new Uri(to.AbsoluteUri + from.Fragment);
            return to.Scheme == "https" || (to.Scheme == "http" && from.Scheme == "http") ? to : null;
        }

        protected override void Dispose(bool disposing)
        {
            using (new Gate(pools))
            {
                disposed = true;
                foreach (ConnectionPool p in pools.Values)
                    p.Dispose();
                pools.Clear();
            }
        }
    }

    public class HttpClientHandler : HttpMessageHandler
    {
        private readonly SocketsHttpHandler inner = new SocketsHttpHandler();

        public virtual bool SupportsAutomaticDecompression => false;
        public virtual bool SupportsProxy => false;
        public virtual bool SupportsRedirectConfiguration => true;
        public IDictionary<string, object> Properties => inner.Properties;

        public static Func<HttpRequestMessage, X509Certificate2, X509Chain, SslPolicyErrors, bool> DangerousAcceptAnyServerCertificateValidator { get; } =
            (request, certificate, chain, errors) => true;

        /// <summary>Decides about the certificate of a server. The chain is always null.</summary>
        public Func<HttpRequestMessage, X509Certificate2, X509Chain, SslPolicyErrors, bool> ServerCertificateCustomValidationCallback
        {
            get => inner.Validation;
            set => inner.Validation = value;
        }

        public SslProtocols SslProtocols
        {
            get => inner.SslOptions.EnabledSslProtocols;
            set => inner.SslOptions.EnabledSslProtocols = value;
        }

        public bool AllowAutoRedirect
        {
            get => inner.AllowAutoRedirect;
            set => inner.AllowAutoRedirect = value;
        }

        public int MaxAutomaticRedirections
        {
            get => inner.MaxAutomaticRedirections;
            set => inner.MaxAutomaticRedirections = value;
        }

        public int MaxConnectionsPerServer
        {
            get => inner.MaxConnectionsPerServer;
            set => inner.MaxConnectionsPerServer = value;
        }

        public int MaxResponseHeadersLength
        {
            get => inner.MaxResponseHeadersLength;
            set => inner.MaxResponseHeadersLength = value;
        }

        public bool UseCookies
        {
            get => inner.UseCookies;
            set => inner.UseCookies = value;
        }

        public CookieContainer CookieContainer
        {
            get => inner.CookieContainer;
            set => inner.CookieContainer = value;
        }

        public bool UseProxy
        {
            get => inner.UseProxy;
            set => inner.UseProxy = value;
        }

        public DecompressionMethods AutomaticDecompression
        {
            get => inner.AutomaticDecompression;
            set => inner.AutomaticDecompression = value;
        }

        protected internal override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => inner.SendAsync(request, cancellationToken);
        protected override void Dispose(bool disposing) => inner.Dispose();
    }
}
