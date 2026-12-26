using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    /// <summary>Turns a request into a response</summary>
    public abstract class HttpMessageHandler : IDisposable
    {
        protected internal abstract Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
        protected internal virtual HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => SendAsync(request, cancellationToken).GetAwaiter().GetResult();
        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>Does something before or after another handler</summary>
    public abstract class DelegatingHandler : HttpMessageHandler
    {
        protected DelegatingHandler() { }
        protected DelegatingHandler(HttpMessageHandler innerHandler) { InnerHandler = innerHandler; }

        public HttpMessageHandler InnerHandler { get; set; }

        private HttpMessageHandler Inner => InnerHandler ?? throw new InvalidOperationException("The inner handler has not been assigned.");
        protected internal override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Inner.SendAsync(request, cancellationToken);
        protected internal override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Inner.Send(request, cancellationToken);
        protected override void Dispose(bool disposing) => InnerHandler?.Dispose();
    }

    public class HttpMessageInvoker : IDisposable
    {
        private readonly HttpMessageHandler handler;
        private readonly bool owns;
        internal bool Disposed;

        public HttpMessageInvoker(HttpMessageHandler handler) : this(handler, true) { }

        public HttpMessageInvoker(HttpMessageHandler handler, bool disposeHandler)
        {
            if (handler == null)
                UrtRuntime.ArgumentNull("handler");
            this.handler = handler;
            owns = disposeHandler;
        }

        internal void Check(HttpRequestMessage request)
        {
            if (request == null)
                UrtRuntime.ArgumentNull("request");
            if (Disposed)
                throw new ObjectDisposedException("System.Net.Http.HttpClient");
        }

        public virtual Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request);
            return handler.SendAsync(request, cancellationToken);
        }

        public virtual HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request);
            return handler.Send(request, cancellationToken);
        }

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (Disposed)
                return;
            Disposed = true;
            if (owns)
                handler.Dispose();
        }
    }

    public class HttpClient : HttpMessageInvoker
    {
        private static readonly TimeSpan Forever = TimeSpan.FromMilliseconds(-1);
        private readonly CancellationTokenSource closing = new CancellationTokenSource();
        private CancellationTokenSource pending = new CancellationTokenSource();
        private TimeSpan timeout = TimeSpan.FromSeconds(100);
        private Uri baseAddress;
        private long maxBuffer = Int32.MaxValue;
        private bool started;

        public HttpClient() : this(new HttpClientHandler()) { }
        public HttpClient(HttpMessageHandler handler) : this(handler, true) { }
        public HttpClient(HttpMessageHandler handler, bool disposeHandler) : base(handler, disposeHandler) { }

        public HttpRequestHeaders DefaultRequestHeaders { get; } = new HttpRequestHeaders();
        public Version DefaultRequestVersion { get; set; } = HttpVersion.Version11;
        public HttpVersionPolicy DefaultVersionPolicy { get; set; }

        private void CheckNotStarted()
        {
            if (started)
                throw new InvalidOperationException("This instance has already started one or more requests. Properties can only be modified before sending the first request.");
        }

        public Uri BaseAddress
        {
            get => baseAddress;
            set
            {
                if (value != null && !value.IsAbsoluteUri)
                    throw new ArgumentException("The base address must be an absolute URI.", "value");
                CheckNotStarted();
                baseAddress = value;
            }
        }

        /// <summary>For the whole request, with the body unless only the headers are read. -1 ms: no limit</summary>
        public TimeSpan Timeout
        {
            get => timeout;
            set
            {
                if (value != Forever && (value <= TimeSpan.Zero || value.TotalMilliseconds > Int32.MaxValue))
                    UrtRuntime.ArgumentOutOfRange("value");
                CheckNotStarted();
                timeout = value;
            }
        }

        public long MaxResponseContentBufferSize
        {
            get => maxBuffer;
            set
            {
                if (value <= 0 || value > Int32.MaxValue)
                    UrtRuntime.ArgumentOutOfRange("value");
                CheckNotStarted();
                maxBuffer = value;
            }
        }

        public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => SendAsync(request, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption) => SendAsync(request, completionOption, CancellationToken.None);

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken)
        {
            Prepare(request);
            return Send(request, completionOption == HttpCompletionOption.ResponseContentRead, false, cancellationToken);
        }

        public HttpResponseMessage Send(HttpRequestMessage request) => Send(request, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        public HttpResponseMessage Send(HttpRequestMessage request, HttpCompletionOption completionOption) => Send(request, completionOption, CancellationToken.None);
        public override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Send(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        public HttpResponseMessage Send(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken) => SendAsync(request, completionOption, cancellationToken).GetAwaiter().GetResult();

        private void Prepare(HttpRequestMessage request)
        {
            Check(request);
            if (request.Sent)
                throw new InvalidOperationException("The request message was already sent. Cannot send the same request message multiple times.");
            if (request.RequestUri == null)
                request.RequestUri = baseAddress;
            else if (!request.RequestUri.IsAbsoluteUri && baseAddress != null)
                request.RequestUri = new Uri(baseAddress, request.RequestUri);
            if (request.RequestUri == null || !request.RequestUri.IsAbsoluteUri)
                throw new InvalidOperationException("An invalid request URI was provided. Either the request URI must be an absolute URI or BaseAddress must be set.");
            started = true;
            request.Sent = true;
            request.Headers.AddFrom(DefaultRequestHeaders);
        }

        private async Task<HttpResponseMessage> Send(HttpRequestMessage request, bool readAll, bool mustSucceed, CancellationToken token)
        {
            CancellationTokenSource now = Volatile.Read(ref pending);
            HttpResponseMessage r = null;
            using (var clock = new CancellationTokenSource())
            using (var any = CancellationTokenSource.CreateLinkedTokenSource(token, now.Token, closing.Token, clock.Token))
            {
                try
                {
                    if (timeout != Forever)
                        clock.CancelAfter(timeout);
                    r = await base.SendAsync(request, any.Token);
                    if (r == null)
                        throw new InvalidOperationException("Handler did not return a response message.");
                    if (mustSucceed)
                        r.EnsureSuccessStatusCode();
                    if (readAll && r.Content != null)
                        await r.Content.LoadIntoBufferAsync(maxBuffer, any.Token);
                    return r;
                }
                catch (Exception e)
                {
                    r?.Dispose();
                    if (!(e is OperationCanceledException))
                        throw;
                    if (token.IsCancellationRequested)
                        throw new TaskCanceledException(e.Message, e, token);
                    if (clock.IsCancellationRequested && !now.IsCancellationRequested && !closing.IsCancellationRequested)
                        throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of " + timeout.TotalSeconds + " seconds elapsing.", new TimeoutException(e.Message, e), any.Token);
                    throw;
                }
            }
        }

        public void CancelPendingRequests()
        {
            CancellationTokenSource old = Interlocked.Exchange(ref pending, new CancellationTokenSource());
            old.Cancel();
        }

        private HttpRequestMessage New(HttpMethod method, Uri uri, HttpContent content) =>
            new HttpRequestMessage(method, uri) { Content = content, Version = DefaultRequestVersion, VersionPolicy = DefaultVersionPolicy };

        private static Uri Address(string s) => String.IsNullOrEmpty(s) ? null : new Uri(s, UriKind.RelativeOrAbsolute);

        public Task<HttpResponseMessage> GetAsync(string requestUri) => GetAsync(Address(requestUri));
        public Task<HttpResponseMessage> GetAsync(Uri requestUri) => GetAsync(requestUri, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        public Task<HttpResponseMessage> GetAsync(string requestUri, CancellationToken cancellationToken) => GetAsync(Address(requestUri), cancellationToken);
        public Task<HttpResponseMessage> GetAsync(Uri requestUri, CancellationToken cancellationToken) => GetAsync(requestUri, HttpCompletionOption.ResponseContentRead, cancellationToken);
        public Task<HttpResponseMessage> GetAsync(string requestUri, HttpCompletionOption completionOption) => GetAsync(Address(requestUri), completionOption);
        public Task<HttpResponseMessage> GetAsync(Uri requestUri, HttpCompletionOption completionOption) => GetAsync(requestUri, completionOption, CancellationToken.None);
        public Task<HttpResponseMessage> GetAsync(string requestUri, HttpCompletionOption completionOption, CancellationToken cancellationToken) => GetAsync(Address(requestUri), completionOption, cancellationToken);
        public Task<HttpResponseMessage> GetAsync(Uri requestUri, HttpCompletionOption completionOption, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Get, requestUri, null), completionOption, cancellationToken);
        public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent content) => PostAsync(Address(requestUri), content);
        public Task<HttpResponseMessage> PostAsync(Uri requestUri, HttpContent content) => PostAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent content, CancellationToken cancellationToken) => PostAsync(Address(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PostAsync(Uri requestUri, HttpContent content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Post, requestUri, content), cancellationToken);
        public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent content) => PutAsync(Address(requestUri), content);
        public Task<HttpResponseMessage> PutAsync(Uri requestUri, HttpContent content) => PutAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent content, CancellationToken cancellationToken) => PutAsync(Address(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PutAsync(Uri requestUri, HttpContent content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Put, requestUri, content), cancellationToken);
        public Task<HttpResponseMessage> PatchAsync(string requestUri, HttpContent content) => PatchAsync(Address(requestUri), content);
        public Task<HttpResponseMessage> PatchAsync(Uri requestUri, HttpContent content) => PatchAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PatchAsync(string requestUri, HttpContent content, CancellationToken cancellationToken) => PatchAsync(Address(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PatchAsync(Uri requestUri, HttpContent content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Patch, requestUri, content), cancellationToken);
        public Task<HttpResponseMessage> DeleteAsync(string requestUri) => DeleteAsync(Address(requestUri));
        public Task<HttpResponseMessage> DeleteAsync(Uri requestUri) => DeleteAsync(requestUri, CancellationToken.None);
        public Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken) => DeleteAsync(Address(requestUri), cancellationToken);
        public Task<HttpResponseMessage> DeleteAsync(Uri requestUri, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Delete, requestUri, null), cancellationToken);

        /* The body of a response that must be a success */
        private Task<HttpResponseMessage> Get(Uri uri, bool readAll, CancellationToken token)
        {
            HttpRequestMessage request = New(HttpMethod.Get, uri, null);
            Prepare(request);
            return Send(request, readAll, true, token);
        }

        public Task<string> GetStringAsync(string requestUri) => GetStringAsync(Address(requestUri));
        public Task<string> GetStringAsync(Uri requestUri) => GetStringAsync(requestUri, CancellationToken.None);
        public Task<string> GetStringAsync(string requestUri, CancellationToken cancellationToken) => GetStringAsync(Address(requestUri), cancellationToken);

        public async Task<string> GetStringAsync(Uri requestUri, CancellationToken cancellationToken)
        {
            using (HttpResponseMessage r = await Get(requestUri, true, cancellationToken))
                return await r.Content.ReadAsStringAsync();
        }

        public Task<byte[]> GetByteArrayAsync(string requestUri) => GetByteArrayAsync(Address(requestUri));
        public Task<byte[]> GetByteArrayAsync(Uri requestUri) => GetByteArrayAsync(requestUri, CancellationToken.None);
        public Task<byte[]> GetByteArrayAsync(string requestUri, CancellationToken cancellationToken) => GetByteArrayAsync(Address(requestUri), cancellationToken);

        public async Task<byte[]> GetByteArrayAsync(Uri requestUri, CancellationToken cancellationToken)
        {
            using (HttpResponseMessage r = await Get(requestUri, true, cancellationToken))
                return await r.Content.ReadAsByteArrayAsync();
        }

        public Task<Stream> GetStreamAsync(string requestUri) => GetStreamAsync(Address(requestUri));
        public Task<Stream> GetStreamAsync(Uri requestUri) => GetStreamAsync(requestUri, CancellationToken.None);
        public Task<Stream> GetStreamAsync(string requestUri, CancellationToken cancellationToken) => GetStreamAsync(Address(requestUri), cancellationToken);

        /// <summary>Disposing the stream ends the request.</summary>
        public async Task<Stream> GetStreamAsync(Uri requestUri, CancellationToken cancellationToken)
        {
            HttpResponseMessage r = await Get(requestUri, false, cancellationToken);
            return await r.Content.ReadAsStreamAsync();
        }

        protected override void Dispose(bool disposing)
        {
            if (Disposed)
                return;
            closing.Cancel();
            base.Dispose(disposing);
        }
    }
}
