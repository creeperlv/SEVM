using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.Security.Authentication
{
    [Flags]
    public enum SslProtocols { None = 0, Tls12 = 3072, Tls13 = 12288 }

    public class AuthenticationException : SystemException
    {
        public AuthenticationException() : base("System error.") { }
        public AuthenticationException(string message) : base(message) { }
        public AuthenticationException(string message, Exception innerException) : base(message, innerException) { }
    }
}

namespace System.Net.Security
{
    [Flags]
    public enum SslPolicyErrors { None = 0, RemoteCertificateNotAvailable = 1, RemoteCertificateNameMismatch = 2, RemoteCertificateChainErrors = 4 }

    /// <summary>Decides about the certificate of a server. `chain` is always null.</summary>
    public delegate bool RemoteCertificateValidationCallback(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors);

    public class SslClientAuthenticationOptions
    {
        public string TargetHost { get; set; }
        public SslProtocols EnabledSslProtocols { get; set; }
        public RemoteCertificateValidationCallback RemoteCertificateValidationCallback { get; set; }
        public X509ChainPolicy CertificateChainPolicy { get; set; }
    }

    /// <summary>The client side of TLS over another stream. One thread can read while another one writes.</summary>
    public class SslStream : Stream
    {
        private const int Size = 16384;

        private readonly Stream inner;
        private readonly bool leaveOpen;
        private readonly RemoteCertificateValidationCallback validation;
        private readonly SemaphoreSlim sending = new SemaphoreSlim(1); /* The order of what is sent matters. */
        private readonly byte[] input = new byte[Size], output = new byte[Size];
        private int session; /* 0: none */
        private Flag ready, closed;

        public SslStream(Stream innerStream) : this(innerStream, false, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen) : this(innerStream, leaveInnerStreamOpen, null) { }

        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback)
        {
            if (innerStream == null)
                UrtRuntime.ArgumentNull("innerStream");
            if (!innerStream.CanRead || !innerStream.CanWrite)
                throw new ArgumentException("Stream was not writable.", "innerStream");
            inner = innerStream;
            leaveOpen = leaveInnerStreamOpen;
            validation = userCertificateValidationCallback;
        }

        public bool IsAuthenticated => ready.On;
        public bool IsEncrypted => ready.On;
        public bool IsSigned => ready.On;
        public bool IsServer => false;
        public X509Certificate RemoteCertificate { get; private set; }
        public string TargetHostName { get; private set; } = "";
        public SslProtocols SslProtocol { get; private set; }

        public override bool CanRead => ready.On && !closed.On;
        public override bool CanWrite => ready.On && !closed.On;
        public override bool CanSeek => false;
        public override long Length => inner.Length;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Specified method is not supported.");
        public override void SetLength(long value) => inner.SetLength(value);

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException("Specified method is not supported.");
        }

        /* ---- the handshake ---- */

        public void AuthenticateAsClient(string targetHost) => AuthenticateAsClientAsync(targetHost).GetAwaiter().GetResult();
        public void AuthenticateAsClient(SslClientAuthenticationOptions sslClientAuthenticationOptions) =>
            AuthenticateAsClientAsync(sslClientAuthenticationOptions, CancellationToken.None).GetAwaiter().GetResult();
        public Task AuthenticateAsClientAsync(string targetHost) => AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = targetHost }, CancellationToken.None);

        public async Task AuthenticateAsClientAsync(SslClientAuthenticationOptions sslClientAuthenticationOptions, CancellationToken cancellationToken = default(CancellationToken))
        {
            SslClientAuthenticationOptions o = sslClientAuthenticationOptions;
            if (o == null)
                UrtRuntime.ArgumentNull("sslClientAuthenticationOptions");
            if (o.RemoteCertificateValidationCallback != null && validation != null)
                throw new InvalidOperationException("The 'RemoteCertificateValidationCallback' option was already set in the SslStream constructor.");
            CheckOpen();
            if (session != 0)
                throw new InvalidOperationException("This operation is not allowed on a security context that has already been authenticated.");
            Open(o);
            while (true)
            {
                long r = TlsSession.Handshake(session);
                string reason = r < 0 && r != -Errno.EAGAIN ? Reason() : null;
                await Send(cancellationToken);
                if (r == 1)
                    break;
                if (r == -Errno.ECONNRESET)
                    throw new IOException("Received an unexpected EOF or 0 bytes from the transport stream.");
                if (r != -Errno.EAGAIN)
                    throw new AuthenticationException("Authentication failed, see inner exception.", new IOException(reason));
                await Receive(cancellationToken);
            }
            Verify(o.RemoteCertificateValidationCallback ?? validation);
            SslProtocol = Check(TlsSession.Version(session)) == 2 ? SslProtocols.Tls13 : SslProtocols.Tls12;
            ready.On = true;
        }

        private void Open(SslClientAuthenticationOptions o)
        {
            if (!TlsSession.Exists())
                throw new NotSupportedException("This host has no TLS.");
            if ((o.EnabledSslProtocols & ~(SslProtocols.Tls12 | SslProtocols.Tls13)) != 0)
                throw new NotSupportedException("The requested security protocol is not supported.");
            int versions = (o.EnabledSslProtocols & SslProtocols.Tls12) == SslProtocols.Tls12 ? 1 : 0;
            if ((o.EnabledSslProtocols & SslProtocols.Tls13) == SslProtocols.Tls13)
                versions |= 2;
            if (String.IsNullOrEmpty(o.TargetHost))
                throw new ArgumentException("The name of the server is needed to check its certificate.", "TargetHost");
            TargetHostName = o.TargetHost;
            long s = TlsSession.Open(o.TargetHost, versions);
            if (s == -Errno.ENOSYS)
                throw new NotSupportedException("This host has no TLS. On Linux, it needs OpenSSL.");
            session = (int)Check(s);
            X509ChainPolicy policy = o.CertificateChainPolicy;
            if (policy == null || policy.TrustMode != X509ChainTrustMode.CustomRootTrust)
                return;
            if (policy.CustomTrustStore.Count == 0)
                throw new ArgumentException("The policy trusts only its own roots, but has none.", "CertificateChainPolicy");
            foreach (X509Certificate2 c in policy.CustomTrustStore)
                if (TlsSession.Trust(session, Memory.DataOf(c.Der), c.Der.Length) < 0)
                    throw new AuthenticationException("A certificate in CustomTrustStore is not valid.");
        }

        private void Verify(RemoteCertificateValidationCallback callback)
        {
            var errors = (SslPolicyErrors)Check(TlsSession.Verify(session));
            string reason = Reason();
            if ((errors & SslPolicyErrors.RemoteCertificateNotAvailable) == 0)
            {
                var der = new byte[Check(TlsSession.Certificate(session, Memory.DataOf(input), 0))];
                Check(TlsSession.Certificate(session, Memory.DataOf(der), der.Length));
                RemoteCertificate = new X509Certificate2(der);
            }
            if (callback != null)
            {
                if (!callback(this, RemoteCertificate, null, errors))
                    throw new AuthenticationException("The remote certificate was rejected by the provided RemoteCertificateValidationCallback.");
                return;
            }
            if (errors == SslPolicyErrors.RemoteCertificateChainErrors)
                throw new AuthenticationException("The remote certificate is invalid because of errors in the certificate chain: " + reason);
            if (errors != SslPolicyErrors.None)
                throw new AuthenticationException("The remote certificate is invalid according to the validation procedure: " + errors);
        }

        /* ---- data ---- */

        private void CheckOpen()
        {
            if (closed.On)
                throw new ObjectDisposedException("System.Net.Security.SslStream");
        }

        private void CheckReady()
        {
            CheckOpen();
            if (!ready.On)
                throw new InvalidOperationException("This operation is only allowed using a successfully authenticated context.");
        }

        private string Reason()
        {
            var text = new byte[1024];
            long n = TlsSession.Error(session, Memory.DataOf(text), text.Length);
            return Text.Encoding.UTF8.GetString(text, 0, n < 0 || n > text.Length ? 0 : (int)n);
        }

        private long Check(long result)
        {
            if (result < 0)
            {
                CheckOpen(); /* Another thread can have closed it. */
                throw new IOException("TLS failed: " + (session == 0 ? "" : Reason()) + " (" + -result + ").");
            }
            return result;
        }

        /* What the session wants to send */
        private async Task Send(CancellationToken token)
        {
            await sending.WaitAsync(token);
            try
            {
                int n;
                while ((n = (int)Check(TlsSession.Get(session, Memory.DataOf(output), Size))) != 0)
                    await inner.WriteAsync(output, 0, n, token);
                await inner.FlushAsync(token);
            }
            finally
            {
                sending.Release();
            }
        }

        private async Task Receive(CancellationToken token) => Put(await inner.ReadAsync(input, 0, Size, token));

        private void Put(int n)
        {
            if (n == 0)
                Check(TlsSession.Put(session, Memory.DataOf(input), 0));
            /* The session has read all it could, so there is room. */
            for (int at = 0; at < n;)
                at += (int)Check(TlsSession.Put(session, Memory.DataOf(input) + at, n - at));
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            CheckReady();
            IOError.CheckRange(buffer, offset, count);
            if (count == 0)
                return 0;
            while (true)
            {
                long n = TlsSession.Read(session, Memory.DataOf(buffer) + offset, count);
                if (n > 0)
                    return (int)n;
                if (n == 0 || n == -Errno.ECONNRESET) /* .NET does not tell these apart either. */
                    return 0;
                if (n != -Errno.EAGAIN)
                {
                    CheckOpen();
                    throw new IOException("The decryption operation failed, see inner exception.", new IOException(Reason()));
                }
                await Send(cancellationToken); /* TLS 1.3 can answer a message that is no data. */
                await Receive(cancellationToken);
            }
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            CheckReady();
            IOError.CheckRange(buffer, offset, count);
            while (count > 0)
            {
                long n = TlsSession.Write(session, Memory.DataOf(buffer) + offset, count);
                if (n != -Errno.EAGAIN)
                {
                    Check(n);
                    offset += (int)n;
                    count -= (int)n;
                }
                await Send(cancellationToken);
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        /// <summary>Tells the server that no more data follows.</summary>
        public virtual async Task ShutdownAsync()
        {
            CheckReady();
            Check(TlsSession.Finish(session));
            await Send(CancellationToken.None);
        }

        /// <summary>For connections that wait for their next use: false if the server has closed it or sent data that nobody
        /// asked for. Tickets of TLS 1.3 are neither.</summary>
        internal bool IsQuiet()
        {
            if (!(inner is NetworkStream n))
                return true;
            var one = new byte[1];
            while (true)
            {
                if (TlsSession.Read(session, Memory.DataOf(one), 1) != -Errno.EAGAIN)
                    return false;
                if (!n.Socket.Poll(0, SelectMode.SelectRead))
                    return true;
                int got = n.Socket.Available == 0 ? 0 : n.Read(input, 0, Size);
                if (got == 0)
                    return false;
                Put(got);
            }
        }

        public override ValueTask DisposeAsync()
        {
            Dispose();
            return default(ValueTask);
        }

        protected override void Dispose(bool disposing)
        {
            if (closed.On)
                return;
            closed.On = true;
            if (session != 0)
                while (TlsSession.Close(session) == -Errno.EBUSY) /* Another thread is in a call, which does not take long. */
                    Thread.Sleep(1);
            if (!leaveOpen)
                inner.Dispose();
        }
    }
}
