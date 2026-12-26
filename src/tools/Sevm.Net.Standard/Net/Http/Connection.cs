using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sevm.Net.Standard;

namespace System.Net.Http
{
    /// <summary>The connections to one server. Those that are free wait here for the next request.</summary>
    internal class ConnectionPool
    {
        private readonly SocketsHttpHandler settings;
        private readonly Uri server;
        private readonly string secureName;
        private readonly List<HttpConnection> free = new List<HttpConnection>(); /* the lock */
        private readonly SemaphoreSlim places; /* null: any number */
        private bool closed;

        internal ConnectionPool(SocketsHttpHandler settings, Uri server, string secureName)
        {
            this.secureName = secureName;
            this.settings = settings;
            this.server = server;
            if (settings.MaxConnectionsPerServer != Int32.MaxValue)
                places = new SemaphoreSlim(settings.MaxConnectionsPerServer);
        }

        internal SocketsHttpHandler Settings => settings;

        private HttpConnection Take()
        {
            using (new Gate(free))
            {
                while (free.Count != 0)
                {
                    HttpConnection c = free[free.Count - 1];
                    free.RemoveAt(free.Count - 1);
                    if (c.IsUsable(settings))
                        return c;
                    c.Close();
                }
            }
            return null;
        }

        /// <summary>After a response. `again`: the connection can serve another request.</summary>
        internal void Return(HttpConnection c, bool again)
        {
            using (new Gate(free))
            {
                again = again && !closed;
                if (again)
                {
                    c.Rests();
                    free.Add(c);
                }
            }
            if (!again)
                c.Close();
            places?.Release();
        }

        internal async Task<HttpResponseMessage> Send(HttpRequestMessage request, Uri uri, string cookies, CancellationToken token)
        {
            if (places != null)
                await places.WaitAsync(token);
            while (true)
            {
                HttpConnection c = null;
                try
                {
                    c = Take();
                    bool old = c != null;
                    if (c == null)
                        c = new HttpConnection(this, await Open(request, token));
                    HttpResponseMessage r = await c.Send(request, uri, cookies, old, token);
                    if (r != null)
                        return r;
                    c.Close(); /* The server had closed it in the meantime. Nothing was processed, so another one is tried. */
                }
                catch
                {
                    c?.Close();
                    places?.Release();
                    throw;
                }
            }
        }

        private async Task<Stream> Open(HttpRequestMessage request, CancellationToken token)
        {
            string host = server.IdnHost;
            Stream s;
            using (var clock = CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None))
            {
                if (settings.ConnectTimeout != SocketsHttpHandler.Forever)
                    clock.CancelAfter(settings.ConnectTimeout);
                try
                {
                    s = settings.ConnectCallback != null
                        ? await settings.ConnectCallback(new SocketsHttpConnectionContext(new DnsEndPoint(host, server.Port), request), clock.Token)
                        : new NetworkStream(await Dial(host, server.Port, clock.Token), true);
                }
                catch (OperationCanceledException e) when (clock.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    throw new TaskCanceledException("The operation was canceled.", new TimeoutException("A connection could not be established within the configured ConnectTimeout.", e));
                }
                catch (SocketException e)
                {
                    throw new HttpRequestException(e.SocketErrorCode == SocketError.HostNotFound ? HttpRequestError.NameResolutionError : HttpRequestError.ConnectionError, e.Message + " (" + host + ":" + server.Port + ")", e);
                }
                if (server.Scheme != "https")
                    return s;
                try
                {
                    if (Tls.Connect == null)
                        return await Encrypt(s, request, clock.Token);
                    return await Tls.Connect(s, secureName, clock.Token) ?? throw new IOException("Sevm.Net.Standard.Tls.Connect returned no stream.");
                }
                catch (Exception e)
                {
                    s.Dispose();
                    if (e is OperationCanceledException)
                        throw;
                    throw new HttpRequestException(HttpRequestError.SecureConnectionError, "The SSL connection could not be established, see inner exception.", e);
                }
            }
        }

        private async Task<Stream> Encrypt(Stream s, HttpRequestMessage request, CancellationToken token)
        {
            SslClientAuthenticationOptions given = settings.SslOptions;
            Func<HttpRequestMessage, X509Certificate2, X509Chain, SslPolicyErrors, bool> validation = settings.Validation;
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = secureName,
                EnabledSslProtocols = given.EnabledSslProtocols,
                CertificateChainPolicy = given.CertificateChainPolicy,
                RemoteCertificateValidationCallback = validation == null ? given.RemoteCertificateValidationCallback
                    : (sender, certificate, chain, errors) => validation(request, (X509Certificate2)certificate, chain, errors)
            };
            var stream = new SslStream(s);
            await stream.AuthenticateAsClientAsync(options, token);
            return stream;
        }

        private static async Task<Socket> Dial(string host, int port, CancellationToken token)
        {
            Exception last = new SocketException((int)SocketError.HostNotFound);
            foreach (IPAddress a in await Dns.GetHostAddressesAsync(host))
            {
                var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    s.NoDelay = true;
                    await s.ConnectAsync(new IPEndPoint(a, port), token);
                    return s;
                }
                catch (Exception e)
                {
                    s.Dispose();
                    if (!(e is SocketException))
                        throw;
                    last = e;
                }
            }
            throw last;
        }

        internal void Dispose()
        {
            using (new Gate(free))
            {
                closed = true;
                foreach (HttpConnection c in free)
                    c.Close();
                free.Clear();
            }
        }
    }

    /// <summary>One connection. It serves one request at a time.</summary>
    internal class HttpConnection
    {
        private const int Size = 4096;

        private readonly ConnectionPool pool;
        private readonly Stream stream;
        private readonly long born = Clock.Now();
        private readonly byte[] input = new byte[Size], output = new byte[Size];
        private int position, available, waiting; /* of the input, and bytes in the output */
        private long rested;
        private int headerBytes;

        internal HttpConnection(ConnectionPool pool, Stream stream)
        {
            this.pool = pool;
            this.stream = stream;
        }

        internal void Rests() => rested = Clock.Now();

        /* A server that has closed the connection, or sent something nobody asked for, makes the socket readable. */
        internal bool IsUsable(SocketsHttpHandler settings)
        {
            long now = Clock.Now();
            if (settings.PooledConnectionIdleTimeout != SocketsHttpHandler.Forever && now - rested > settings.PooledConnectionIdleTimeout.Ticks * 100)
                return false;
            if (settings.PooledConnectionLifetime != SocketsHttpHandler.Forever && now - born > settings.PooledConnectionLifetime.Ticks * 100)
                return false;
            if (position != available)
                return false;
            try
            {
                return stream is SslStream s ? s.IsQuiet() : !(stream is NetworkStream n) || !n.Socket.Poll(0, SelectMode.SelectRead);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                return false;
            }
        }

        internal void Close()
        {
            try
            {
                stream.Dispose();
            }
            catch (IOException)
            {
                /* The connection is gone in any case. */
            }
        }

        /* ---- the request ---- */

        private async Task Write(byte[] b, int offset, int count, CancellationToken token)
        {
            while (count > 0)
            {
                if (waiting == 0 && count >= Size)
                {
                    await stream.WriteAsync(b, offset, count, token);
                    return;
                }
                int n = Math.Min(count, Size - waiting);
                Array.Copy(b, offset, output, waiting, n);
                waiting += n;
                offset += n;
                count -= n;
                if (waiting == Size)
                    await Flush(token);
            }
        }

        private Task Write(string s, CancellationToken token)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            return Write(b, 0, b.Length, token);
        }

        private async Task Flush(CancellationToken token)
        {
            int n = waiting;
            waiting = 0;
            if (n != 0)
                await stream.WriteAsync(output, 0, n, token);
        }

        /* The body, with its length or in chunks */
        private class BodyStream : OneWayStream
        {
            private readonly HttpConnection connection;
            private readonly long length; /* -1: chunks */
            private long sent;

            internal BodyStream(HttpConnection connection, long length)
            {
                this.connection = connection;
                this.length = length;
            }

            public override bool CanWrite => true;
            public override Task FlushAsync(CancellationToken cancellationToken) => connection.Flush(cancellationToken);
            public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

            public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                IOError.CheckRange(buffer, offset, count);
                if (count == 0)
                    return;
                sent += count;
                if (length >= 0 && sent > length)
                    throw Wrong();
                if (length < 0)
                    await connection.Write(count.ToString("X") + "\r\n", cancellationToken);
                await connection.Write(buffer, offset, count, cancellationToken);
                if (length < 0)
                    await connection.Write("\r\n", cancellationToken);
            }

            private Exception Wrong() => new HttpRequestException("Sent " + sent + " request content bytes, but Content-Length promised " + length + ".");

            internal async Task End(CancellationToken token)
            {
                if (length < 0)
                    await connection.Write("0\r\n\r\n", token);
                else if (sent != length)
                    throw Wrong();
                await connection.Flush(token);
            }
        }

        private static async Task SendBody(HttpConnection c, HttpContent content, bool chunked, CancellationToken token)
        {
            var to = new BodyStream(c, chunked ? -1 : content.Headers.ContentLength.Value);
            await content.CopyToAsync(to, token);
            await to.End(token);
        }

        private static string Head(HttpRequestMessage request, Uri uri, string cookies)
        {
            var b = new StringBuilder(256);
            b.Append(request.Method.Normal).Append(' ').Append(request.Method.Is(HttpMethod.Connect) ? uri.Authority : uri.PathAndQuery)
                .Append(request.Version == HttpVersion.Version10 ? " HTTP/1.0\r\n" : " HTTP/1.1\r\n");
            HttpContent content = request.Content;
            if (content != null)
            {
                if (request.Headers.TransferEncodingChunked == true)
                    content.Headers.ContentLength = null;
                else if (content.Headers.ContentLength == null)
                    request.Headers.TransferEncodingChunked = true;
            }
            if (request.Headers.Host == null)
            {
                string host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
                b.Append("Host: ").Append(uri.IsDefaultPort ? host : host + ":" + uri.Port).Append("\r\n");
            }
            string own = request.Headers.Line("Cookie");
            if (cookies.Length != 0 && own != null)
            {
                request.Headers.Remove("Cookie");
                cookies = own + "; " + cookies;
            }
            request.Headers.Write(b, "", "\r\n");
            if (cookies.Length != 0)
                b.Append("Cookie: ").Append(cookies).Append("\r\n");
            if (own != null)
                request.Headers.Set("Cookie", own);
            if (content != null)
                content.Headers.Write(b, "", "\r\n");
            else if (!request.Method.Is(HttpMethod.Get) && !request.Method.Is(HttpMethod.Head) && !request.Method.Is(HttpMethod.Delete)
                && !request.Method.Is(HttpMethod.Options) && !request.Method.Is(HttpMethod.Connect))
                b.Append("Content-Length: 0\r\n");
            return b.Append("\r\n").ToString();
        }

        /// <summary>null: this connection served before, and the server closed it without an answer.</summary>
        internal async Task<HttpResponseMessage> Send(HttpRequestMessage request, Uri uri, string cookies, bool old, CancellationToken token)
        {
            try
            {
                HttpContent content = request.Content;
                await Write(Head(request, uri, cookies), token);
                bool chunked = content != null && request.Headers.TransferEncodingChunked == true;
                bool complete = true, sent = false; /* What was sent of the body cannot be sent again. */
                HttpResponseMessage r = null;
                Task<HttpResponseMessage> reading = null;
                if (content != null && request.Headers.ExpectContinue == true)
                {
                    await Flush(token);
                    reading = ReadHead(old, token);
                    TimeSpan limit = pool.Settings.Expect100ContinueTimeout;
                    if (limit == SocketsHttpHandler.Forever)
                        await reading;
                    else
                        await Task.WhenAny(reading, Task.Delay(limit, token));
                    if (reading.IsCompleted)
                    {
                        r = await reading;
                        reading = null;
                        if (r == null)
                            return null;
                        complete = (int)r.StatusCode < 300; /* The server does not want the body of a request that it refuses. */
                    }
                }
                if (content != null && complete)
                {
                    sent = true;
                    await SendBody(this, content, chunked, token);
                }
                await Flush(token);
                while (r == null || ((int)r.StatusCode < 200 && r.StatusCode != HttpStatusCode.SwitchingProtocols))
                {
                    r = await (reading ?? ReadHead(old && !sent, token));
                    reading = null;
                    if (r == null)
                        return sent ? throw Ended() : (HttpResponseMessage)null;
                }
                SetBody(request, r, complete);
                return r;
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                token.ThrowIfCancellationRequested();
                if (old && request.Content == null && !(e is HttpIOException))
                    return null;
                throw new HttpRequestException(e is HttpIOException h ? h.HttpRequestError : HttpRequestError.Unknown, "An error occurred while sending the request.", e);
            }
        }

        /* ---- the response ---- */

        private async Task<bool> Fill(CancellationToken token)
        {
            position = 0;
            available = 0;
            available = await stream.ReadAsync(input, 0, Size, token);
            return available != 0;
        }

        private static Exception Ended() => new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");

        /* Without its end. The bytes are Latin-1, as in .NET. */
        private async Task<byte[]> ReadLine(CancellationToken token)
        {
            byte[] line = new byte[0];
            while (true)
            {
                if (position == available && !await Fill(token))
                    throw Ended();
                int end = position;
                while (end < available && input[end] != '\n')
                    end++;
                int start = line.Length, n = end - position;
                headerBytes += n;
                if (headerBytes > pool.Settings.MaxResponseHeadersLength * 1024L)
                    throw new HttpRequestException(HttpRequestError.ConfigurationLimitExceeded, "The HTTP response headers length exceeded the set limit of " + pool.Settings.MaxResponseHeadersLength * 1024L + " bytes.");
                Array.Resize(ref line, start + n);
                Array.Copy(input, position, line, start, n);
                position = end + 1;
                if (end == available)
                {
                    position = available;
                    continue;
                }
                if (line.Length != 0 && line[line.Length - 1] == '\r')
                    Array.Resize(ref line, line.Length - 1);
                return line;
            }
        }

        private static Exception Invalid(string what, string line) => new HttpRequestException(HttpRequestError.InvalidResponse, "Received an invalid " + what + ": '" + line + "'.");

        private async Task<HttpResponseMessage> ReadHead(bool old, CancellationToken token)
        {
            headerBytes = 0;
            if (position == available)
            {
                bool more;
                try
                {
                    more = await Fill(token);
                }
                catch (IOException) when (old && !token.IsCancellationRequested)
                {
                    more = false;
                }
                if (!more)
                    return old ? (HttpResponseMessage)null : throw Ended();
            }
            string status = Encoding.Latin1.GetString(await ReadLine(token));
            if (!status.StartsWith("HTTP/1.") || status.Length < 12 || status[8] != ' ' || !Char.IsDigit(status[7]) || (status.Length > 12 && status[12] != ' '))
                throw Invalid("status line", status);
            if (!HeaderText.Number(status.Substring(9, 3), out int code) || code < 100)
                throw Invalid("status code", status.Substring(9, 3));
            var r = new HttpResponseMessage((HttpStatusCode)code) { Version = status[7] == '0' ? HttpVersion.Version10 : HttpVersion.Version11 };
            string reason = status.Length > 13 ? status.Substring(13) : "";
            r.ReasonPhrase = reason;
            r.Content = new ResponseContent();
            await ReadFields(r.Headers, r.Content.Headers, token);
            return r;
        }

        private async Task ReadFields(HttpHeaders headers, HttpHeaders content, CancellationToken token)
        {
            string name = null, value = null;
            while (true)
            {
                byte[] line = await ReadLine(token);
                bool more = line.Length != 0 && (line[0] == ' ' || line[0] == '\t');
                if (more && name != null)
                {
                    value += "  " + Encoding.Latin1.GetString(line).TrimEnd(); /* an old way to write long fields */
                    continue;
                }
                if (name != null && !headers.TryAddWithoutValidation(name, value))
                    content?.TryAddWithoutValidation(name, value);
                if (line.Length == 0)
                    return;
                int colon = Array.IndexOf(line, (byte)':');
                string all = Encoding.Latin1.GetString(line);
                if (colon <= 0)
                    throw Invalid("header line", all);
                name = Encoding.Latin1.GetString(line, 0, colon).TrimEnd();
                if (!HeaderText.IsToken(name))
                    throw Invalid("header name", name);
                value = Text(line, colon + 1, name).Trim();
            }
        }

        /* An address may be UTF-8. */
        private static string Text(byte[] line, int from, string name)
        {
            if (name.Equals("Location", StringComparison.OrdinalIgnoreCase))
            {
                string s = Encoding.UTF8.GetString(line, from, line.Length - from);
                if (s.IndexOf("\uFFFD") < 0)
                    return s;
            }
            return Encoding.Latin1.GetString(line, from, line.Length - from);
        }

        private void SetBody(HttpRequestMessage request, HttpResponseMessage r, bool complete)
        {
            var content = (ResponseContent)r.Content;
            int code = (int)r.StatusCode;
            bool again = complete && r.Headers.ConnectionClose != true && request.Headers.ConnectionClose != true
                && (r.Version == HttpVersion.Version11 ? request.Version != HttpVersion.Version10 : r.Headers.Has("Connection", "keep-alive") == true);
            long? length = content.Headers.ContentLength;
            if (request.Method.Is(HttpMethod.Head) || code == 204 || code == 304)
            {
                content.Body = new MemoryStream(new byte[0], false);
                pool.Return(this, again);
            }
            else if (code == 101 || (r.Headers.TransferEncodingChunked != true && length == null))
            {
                content.Body = new ResponseStream(this, -1, false, null, false);
            }
            else if (r.Headers.TransferEncodingChunked != true && length == 0)
            {
                content.Body = new MemoryStream(new byte[0], false);
                pool.Return(this, again);
            }
            else
            {
                content.Body = new ResponseStream(this, r.Headers.TransferEncodingChunked == true ? 0 : length.Value, r.Headers.TransferEncodingChunked == true, r.TrailingHeaders, again);
            }
        }

        /* Reads the body, and gives the connection back at its end. */
        private class ResponseStream : OneWayStream
        {
            private readonly HttpConnection connection;
            private readonly bool chunked, again;
            private readonly HttpResponseHeaders trailers;
            private long left; /* of the body or the chunk. -1: until the connection ends */
            private bool first = true, ended, returned, closed;

            internal ResponseStream(HttpConnection connection, long left, bool chunked, HttpResponseHeaders trailers, bool again)
            {
                this.connection = connection;
                this.left = left;
                this.chunked = chunked;
                this.trailers = trailers;
                this.again = again;
            }

            public override bool CanRead => !closed;
            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

            private void Return(bool good)
            {
                ended = true;
                if (returned)
                    return;
                returned = true;
                connection.pool.Return(connection, good);
            }

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                IOError.CheckRange(buffer, offset, count);
                if (closed)
                    throw new ObjectDisposedException("System.Net.Http.HttpConnection+HttpContentReadStream");
                cancellationToken.ThrowIfCancellationRequested();
                if (ended || count == 0)
                    return 0;
                try
                {
                    if (chunked && left == 0 && !await NextChunk(cancellationToken))
                    {
                        Return(again);
                        return 0;
                    }
                    int n = await Read(buffer, offset, left < 0 || count < left ? count : (int)left, cancellationToken);
                    if (n == 0)
                    {
                        if (left >= 0)
                            throw Ended();
                        Return(false);
                        return 0;
                    }
                    if (left > 0)
                        left -= n;
                    if (left == 0 && !chunked)
                        Return(again);
                    return n;
                }
                catch
                {
                    Return(false);
                    throw;
                }
            }

            private async Task<int> Read(byte[] buffer, int offset, int count, CancellationToken token)
            {
                HttpConnection c = connection;
                if (c.position == c.available)
                {
                    if (count >= Size)
                        return await c.stream.ReadAsync(buffer, offset, count, token);
                    if (!await c.Fill(token))
                        return 0;
                }
                int n = Math.Min(count, c.available - c.position);
                Array.Copy(c.input, c.position, buffer, offset, n);
                c.position += n;
                return n;
            }

            private static Exception Bad(string message) => new HttpIOException(HttpRequestError.InvalidResponse, message);

            private async Task<bool> NextChunk(CancellationToken token)
            {
                connection.headerBytes = 0;
                if (!first && (await connection.ReadLine(token)).Length != 0)
                    throw Bad("Received an invalid chunk terminator.");
                first = false;
                byte[] line = await connection.ReadLine(token);
                int n = 0;
                while (n < line.Length && Hex(line[n]) >= 0 && left <= Int64.MaxValue >> 4)
                    left = left << 4 | (uint)Hex(line[n++]);
                int end = n;
                while (end < line.Length && (line[end] == ' ' || line[end] == '\t'))
                    end++;
                if (n == 0 || (end < line.Length && line[end] != ';'))
                    throw Bad("Received chunk header length could not be parsed: '" + String.Join("-", System.Array.ConvertAll(line, b => b.ToString("X2"))) + "'.");
                if (left != 0)
                    return true;
                await connection.ReadFields(trailers, null, token);
                return false;
            }

            private static int Hex(byte b) => b >= '0' && b <= '9' ? b - '0' : (b | 32) >= 'a' && (b | 32) <= 'f' ? (b | 32) - 'a' + 10 : -1;

            /* If the rest is here already, the connection can still serve. */
            protected override void Dispose(bool disposing)
            {
                if (closed)
                    return;
                closed = true;
                if (returned)
                    return;
                bool rest = !chunked && left >= 0 && left <= connection.available - connection.position;
                if (rest)
                    connection.position += (int)left;
                Return(rest && again);
            }
        }

        private class ResponseContent : HttpContent
        {
            internal Stream Body;
            private bool used;

            private Stream Take()
            {
                if (used)
                    throw new InvalidOperationException("The stream was already consumed. It cannot be read again.");
                used = true;
                return Body;
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
            {
                using (Stream from = Take())
                    await from.CopyToAsync(stream, 16384, cancellationToken);
            }

            protected internal override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }

            protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(Take());

            protected override void Dispose(bool disposing)
            {
                Body?.Dispose();
                base.Dispose(disposing);
            }

            public override string ToString() => "System.Net.Http.HttpConnectionResponseContent";
        }
    }

    /* Only reads or only writes */
    internal abstract class OneWayStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask DisposeAsync()
        {
            Dispose();
            return default(ValueTask);
        }
    }
}
