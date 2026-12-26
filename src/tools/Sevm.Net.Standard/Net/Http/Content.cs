using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    /// <summary>The body of a message with its headers</summary>
    public abstract class HttpContent : IDisposable
    {
        private HttpContentHeaders headers;
        private byte[] buffer; /* once it was read */
        private Stream stream; /* of ReadAsStream */
        private bool disposed;

        public HttpContentHeaders Headers => headers ?? (headers = new HttpContentHeaders(this));

        protected abstract Task SerializeToStreamAsync(Stream stream, TransportContext context);
        protected virtual Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken) => SerializeToStreamAsync(stream, context);

        /// <summary>false: the length is not known, and the body is sent in chunks.</summary>
        protected internal abstract bool TryComputeLength(out long length);

        protected virtual async Task<Stream> CreateContentReadStreamAsync()
        {
            await LoadIntoBufferAsync();
            return new MemoryStream(buffer, false);
        }

        internal long? FindLength() => buffer != null ? buffer.Length : TryComputeLength(out long n) ? n : (long?)null;

        private void Check()
        {
            if (disposed)
                throw new ObjectDisposedException("System.Net.Http.HttpContent");
        }

        public Task CopyToAsync(Stream stream) => CopyToAsync(stream, null, CancellationToken.None);
        public Task CopyToAsync(Stream stream, CancellationToken cancellationToken) => CopyToAsync(stream, null, cancellationToken);
        public Task CopyToAsync(Stream stream, TransportContext context) => CopyToAsync(stream, context, CancellationToken.None);

        public Task CopyToAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
        {
            Check();
            if (stream == null)
                UrtRuntime.ArgumentNull("stream");
            return buffer != null ? stream.WriteAsync(buffer, 0, buffer.Length, cancellationToken) : Copy(stream, context, cancellationToken);
        }

        private async Task Copy(Stream to, TransportContext context, CancellationToken token)
        {
            try
            {
                await SerializeToStreamAsync(to, context, token);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                throw new HttpRequestException(e is HttpIOException h ? h.HttpRequestError : HttpRequestError.Unknown, "Error while copying content to a stream.", e);
            }
        }

        public Task LoadIntoBufferAsync() => LoadIntoBufferAsync(Int32.MaxValue, CancellationToken.None);
        public Task LoadIntoBufferAsync(long maxBufferSize) => LoadIntoBufferAsync(maxBufferSize, CancellationToken.None);

        public async Task LoadIntoBufferAsync(long maxBufferSize, CancellationToken cancellationToken)
        {
            Check();
            if (buffer != null)
                return;
            if (Headers.ContentLength > maxBufferSize)
                throw Limited.TooLong(maxBufferSize);
            var to = new Limited(maxBufferSize);
            await Copy(to, null, cancellationToken);
            buffer = to.ToArray();
        }

        private class Limited : MemoryStream
        {
            private readonly long max;

            internal Limited(long max) { this.max = max; }

            internal static Exception TooLong(long max) => new HttpRequestException(HttpRequestError.ConfigurationLimitExceeded, "Cannot write more bytes to the buffer than the configured maximum buffer size: " + max + ".");

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (count > max - Length)
                    throw TooLong(max);
                base.Write(buffer, offset, count);
            }
        }

        public Task<byte[]> ReadAsByteArrayAsync() => ReadAsByteArrayAsync(CancellationToken.None);

        public async Task<byte[]> ReadAsByteArrayAsync(CancellationToken cancellationToken)
        {
            await LoadIntoBufferAsync(Int32.MaxValue, cancellationToken);
            return (byte[])buffer.Clone();
        }

        public Task<string> ReadAsStringAsync() => ReadAsStringAsync(CancellationToken.None);

        public async Task<string> ReadAsStringAsync(CancellationToken cancellationToken)
        {
            await LoadIntoBufferAsync(Int32.MaxValue, cancellationToken);
            return Text(buffer, Headers.ContentType?.CharSet);
        }

        /* With the encoding of the header, or that of the mark at the start, or UTF-8 */
        private static string Text(byte[] b, string name)
        {
            Encoding encoding = null;
            if (name != null)
            {
                try
                {
                    encoding = Encoding.GetEncoding(name.Trim('"'));
                }
                catch (ArgumentException e)
                {
                    throw new InvalidOperationException("The character set provided in ContentType is invalid. Cannot read content as string using an invalid character set.", e);
                }
            }
            foreach (Encoding e in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                byte[] mark = e.GetPreamble();
                if ((encoding != null && encoding.WebName != e.WebName) || !Starts(b, mark))
                    continue;
                return e.GetString(b, mark.Length, b.Length - mark.Length);
            }
            return (encoding ?? Encoding.UTF8).GetString(b);
        }

        private static bool Starts(byte[] b, byte[] mark)
        {
            for (int i = 0; i < mark.Length; i++)
                if (i == b.Length || b[i] != mark[i])
                    return false;
            return true;
        }

        public Task<Stream> ReadAsStreamAsync() => ReadAsStreamAsync(CancellationToken.None);

        /// <summary>The same stream each time</summary>
        public async Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken)
        {
            Check();
            if (stream == null)
                stream = buffer != null ? new MemoryStream(buffer, false) : await CreateContentReadStreamAsync();
            return stream;
        }

        public Stream ReadAsStream() => ReadAsStreamAsync().GetAwaiter().GetResult();
        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (disposed)
                return;
            disposed = true;
            stream?.Dispose();
        }
    }

    internal class EmptyContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => Task.CompletedTask;

        protected internal override bool TryComputeLength(out long length)
        {
            length = 0;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult((Stream)new MemoryStream(new byte[0], false));
    }

    public class ByteArrayContent : HttpContent
    {
        private readonly byte[] content;
        private readonly int offset, count;

        public ByteArrayContent(byte[] content) : this(content, 0, content == null ? 0 : content.Length) { }

        public ByteArrayContent(byte[] content, int offset, int count)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            if (offset < 0 || offset > content.Length)
                UrtRuntime.ArgumentOutOfRange("offset");
            if (count < 0 || count > content.Length - offset)
                UrtRuntime.ArgumentOutOfRange("count");
            this.content = content;
            this.offset = offset;
            this.count = count;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => SerializeToStreamAsync(stream, context, CancellationToken.None);
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken) => stream.WriteAsync(content, offset, count, cancellationToken);

        protected internal override bool TryComputeLength(out long length)
        {
            length = count;
            return true;
        }
    }

    public class StringContent : ByteArrayContent
    {
        public StringContent(string content) : this(content, Encoding.UTF8, "text/plain") { }
        public StringContent(string content, MediaTypeHeaderValue mediaType) : this(content, Encoding.UTF8, mediaType) { }
        public StringContent(string content, Encoding encoding) : this(content, encoding, "text/plain") { }
        public StringContent(string content, Encoding encoding, string mediaType) : this(content, encoding, new MediaTypeHeaderValue(mediaType ?? "text/plain") { CharSet = (encoding ?? Encoding.UTF8).WebName }) { }
        public StringContent(string content, Encoding encoding, MediaTypeHeaderValue mediaType) : base(Bytes(content, encoding)) { Headers.ContentType = mediaType; }

        private static byte[] Bytes(string content, Encoding encoding)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            return (encoding ?? Encoding.UTF8).GetBytes(content);
        }
    }

    public class FormUrlEncodedContent : ByteArrayContent
    {
        public FormUrlEncodedContent(IEnumerable<KeyValuePair<string, string>> nameValueCollection) : base(Bytes(nameValueCollection)) { Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded"); }

        private static string Escape(string s) => String.IsNullOrEmpty(s) ? "" : Uri.EscapeDataString(s).Replace("%20", "+");

        private static byte[] Bytes(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            if (pairs == null)
                UrtRuntime.ArgumentNull("nameValueCollection");
            var b = new StringBuilder();
            foreach (KeyValuePair<string, string> p in pairs)
                b.Append(b.Length == 0 ? "" : "&").Append(Escape(p.Key)).Append('=').Append(Escape(p.Value));
            return Encoding.UTF8.GetBytes(b.ToString());
        }
    }

    /// <summary>The rest of a stream. Disposing the content disposes the stream.</summary>
    public class StreamContent : HttpContent
    {
        private readonly Stream content;
        private readonly int size;
        private readonly long start;
        private bool used;

        public StreamContent(Stream content) : this(content, 4096) { }

        public StreamContent(Stream content, int bufferSize)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            if (bufferSize <= 0)
                UrtRuntime.ArgumentOutOfRange("bufferSize");
            this.content = content;
            size = bufferSize;
            start = content.CanSeek ? content.Position : 0;
        }

        /* A stream that can seek may be sent again. */
        private void Prepare()
        {
            if (used && !content.CanSeek)
                throw new InvalidOperationException("The stream was already consumed. It cannot be read again.");
            if (used)
                content.Position = start;
            used = true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
        {
            Prepare();
            return content.CopyToAsync(stream, size, cancellationToken);
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            Prepare();
            return Task.FromResult(content);
        }

        protected internal override bool TryComputeLength(out long length)
        {
            length = content.CanSeek ? content.Length - start : 0;
            return content.CanSeek;
        }

        protected override void Dispose(bool disposing)
        {
            content.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Several contents, with a line between them</summary>
    public class MultipartContent : HttpContent, IEnumerable<HttpContent>
    {
        private readonly List<HttpContent> parts = new List<HttpContent>();
        private readonly string boundary;

        public MultipartContent() : this("mixed") { }
        public MultipartContent(string subtype) : this(subtype, NewBoundary()) { }

        public MultipartContent(string subtype, string boundary)
        {
            if (String.IsNullOrWhiteSpace(subtype))
                throw new ArgumentException("The value cannot be null or empty.", "subtype");
            if (String.IsNullOrWhiteSpace(boundary))
                throw new ArgumentException("The value cannot be null or empty.", "boundary");
            if (boundary.Length > 70)
                UrtRuntime.ArgumentOutOfRange("boundary");
            foreach (char c in boundary)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || "'()+_,-./:=? ".IndexOf(c) >= 0) || boundary.EndsWith(" "))
                    throw new ArgumentException("The format of value '" + boundary + "' is invalid.", "boundary");
            this.boundary = boundary;
            var type = new MediaTypeHeaderValue("multipart/" + subtype);
            type.Parameters.Add(new NameValueHeaderValue("boundary", "\"" + boundary + "\""));
            Headers.ContentType = type;
        }

        private static string NewBoundary()
        {
            var b = new byte[16];
            new Random((int)Stopwatch.GetTimestamp()).NextBytes(b);
            return "----------------" + Convert.ToHexString(b).ToLowerInvariant();
        }

        public virtual void Add(HttpContent content)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            parts.Add(content);
        }

        /* What stands before this part. The last one stands at the end. */
        private byte[] Between(int i)
        {
            var b = new StringBuilder();
            b.Append(i == 0 ? "--" : "\r\n--").Append(boundary);
            if (i == parts.Count)
                return Encoding.UTF8.GetBytes(b.Append(i == 0 ? "\r\n\r\n--" + boundary + "--\r\n" : "--\r\n").ToString());
            b.Append("\r\n");
            parts[i].Headers.Write(b, "", "\r\n");
            return Encoding.UTF8.GetBytes(b.Append("\r\n").ToString());
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
        {
            for (int i = 0; i <= parts.Count; i++)
            {
                byte[] b = Between(i);
                await stream.WriteAsync(b, 0, b.Length, cancellationToken);
                if (i < parts.Count)
                    await parts[i].CopyToAsync(stream, context, cancellationToken);
            }
        }

        protected internal override bool TryComputeLength(out long length)
        {
            length = 0;
            for (int i = 0; i <= parts.Count; i++)
            {
                length += Between(i).Length;
                if (i == parts.Count)
                    break;
                if (!parts[i].TryComputeLength(out long n))
                    return false;
                length += n;
            }
            return true;
        }

        public IEnumerator<HttpContent> GetEnumerator() => parts.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        protected override void Dispose(bool disposing)
        {
            foreach (HttpContent c in parts)
                c.Dispose();
            parts.Clear();
            base.Dispose(disposing);
        }
    }

    public class MultipartFormDataContent : MultipartContent
    {
        public MultipartFormDataContent() : base("form-data") { }
        public MultipartFormDataContent(string boundary) : base("form-data", boundary) { }

        public override void Add(HttpContent content)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            if (content.Headers.ContentDisposition == null)
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data");
            base.Add(content);
        }

        public void Add(HttpContent content, string name) => Add(content, name, null, false);
        public void Add(HttpContent content, string name, string fileName) => Add(content, name, fileName, true);

        private void Add(HttpContent content, string name, string fileName, bool file)
        {
            if (content == null)
                UrtRuntime.ArgumentNull("content");
            if (String.IsNullOrWhiteSpace(name))
                throw new ArgumentException("The value cannot be null or empty.", "name");
            if (file && String.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("The value cannot be null or empty.", "fileName");
            if (content.Headers.ContentDisposition == null)
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = name, FileName = fileName, FileNameStar = fileName };
            base.Add(content);
        }
    }
}
