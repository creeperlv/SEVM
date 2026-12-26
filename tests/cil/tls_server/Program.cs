// Servers with TLS for the tests: tls-server.dll command arguments...
// Runs the command and returns its result. In the arguments, @ports@ becomes name=port,..., and @ca@ the root certificate
// in Base64. All certificates and keys are made now and exist only in this process.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

const SslProtocols Both = SslProtocols.Tls12 | SslProtocols.Tls13;
var now = DateTimeOffset.UtcNow;
var certificates = new List<X509Certificate2>();

X509Certificate2 Make(string name, X509Certificate2 issuer, bool authority = false, bool rsa = false, bool expired = false,
    string usage = "1.3.6.1.5.5.7.3.1", bool address = true)
{
    using ECDsa e = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    using RSA r = rsa ? RSA.Create(2048) : null;
    CertificateRequest q = rsa ? new CertificateRequest("CN=" + name, r, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
        : new CertificateRequest("CN=" + name, e, HashAlgorithmName.SHA256);
    q.CertificateExtensions.Add(new X509BasicConstraintsExtension(authority, false, 0, true));
    q.CertificateExtensions.Add(new X509KeyUsageExtension(authority ? X509KeyUsageFlags.KeyCertSign : X509KeyUsageFlags.DigitalSignature, true));
    q.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(q.PublicKey, false));
    if (!authority)
    {
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        if (address)
            names.AddIpAddress(IPAddress.Loopback);
        q.CertificateExtensions.Add(names.Build());
        q.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(usage) }, false));
    }
    X509Certificate2 made, whole;
    DateTimeOffset from = now.AddDays(-10), to = expired ? now.AddDays(-1) : now.AddDays(10);
    if (issuer == null)
        whole = q.CreateSelfSigned(from.AddDays(-1), to.AddDays(1));
    else
    {
        using ECDsa key = issuer.GetECDsaPrivateKey();
        made = q.Create(issuer.SubjectName, X509SignatureGenerator.CreateForECDsa(key), from, to, RandomNumberGenerator.GetBytes(8));
        whole = rsa ? made.CopyWithPrivateKey(r) : made.CopyWithPrivateKey(e);
    }
    /* Windows does not serve with a key that exists only in memory. The import makes one that goes away with the certificate. */
    X509Certificate2 c = X509CertificateLoader.LoadPkcs12(whole.Export(X509ContentType.Pfx), null);
    certificates.Add(c);
    return c;
}

var ports = new List<string>();

void Listen(string name, Action<NetworkStream, int> serve)
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    ports.Add(name + "=" + ((IPEndPoint)listener.LocalEndpoint).Port);
    new Thread(() =>
    {
        for (int count = 1; ; count++)
        {
            TcpClient c = listener.AcceptTcpClient();
            int number = count;
            new Thread(() =>
            {
                using (c)
                    try
                    {
                        serve(c.GetStream(), number);
                    }
                    catch (Exception e) when (e is IOException or AuthenticationException or ObjectDisposedException)
                    {
                        /* The client has refused, or has gone. */
                    }
            }) { IsBackground = true }.Start();
        }
    }) { IsBackground = true }.Start();
}

void Secure(string name, X509Certificate2 c, SslProtocols versions, Action<SslStream, Cut, int> serve, params X509Certificate2[] between)
{
    SslStreamCertificateContext context = SslStreamCertificateContext.Create(c, new X509Certificate2Collection(between), true);
    Listen(name, (s, number) =>
    {
        var cut = new Cut(s);
        using var t = new SslStream(cut);
        t.AuthenticateAsServer(new SslServerAuthenticationOptions { ServerCertificateContext = context, EnabledSslProtocols = versions });
        serve(t, cut, number);
    });
}

X509Certificate2 root = Make("SEVM test root", null, authority: true), other = Make("SEVM other root", null, authority: true),
    good = Make("example.test", root);

Secure("web", good, Both, Web);
Secure("rsa", Make("example.test", root, rsa: true), Both, Web);
Secure("old", Make("old.test", root), SslProtocols.Tls12, Web);
Secure("new", good, SslProtocols.Tls13, Web);
Secure("name", Make("elsewhere.test", root, address: false), Both, Web);
Secure("wild", Make("*.example.test", root, address: false), Both, Web);
Secure("expired", Make("example.test", root, expired: true), Both, Web);
Secure("unknown", Make("example.test", other), Both, Web);
Secure("both", Make("elsewhere.test", other, address: false), Both, Web);
Secure("client", Make("example.test", root, usage: "1.3.6.1.5.5.7.3.2"), Both, Web);
Secure("echo", good, Both, (s, cut, number) => Echo(s));
if (OperatingSystem.IsWindows())
    ports.Add("chain=0"); /* .NET would put the certificate into the store of the user. */
else
{
    X509Certificate2 between = Make("SEVM test intermediate", root, authority: true), leaf = Make("example.test", between);
    Secure("chain", leaf, Both, Web, between);
}
/* On macOS, a session of .NET cannot send any more when the client has ended its side. */
ports.Add("half=" + (OperatingSystem.IsMacOS() ? 0 : 1));
Listen("garbage", (s, number) =>
{
    s.ReadByte();
    s.Write("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n"u8);
    s.Socket.Shutdown(SocketShutdown.Send);
    s.CopyTo(Stream.Null); /* Otherwise the system can throw the answer away. */
});
Listen("closed", (s, number) =>
{
    s.Socket.Shutdown(SocketShutdown.Send);
    s.CopyTo(Stream.Null);
});
Listen("silent", (s, number) => s.CopyTo(Stream.Null));

var start = new ProcessStartInfo(args[0]) { UseShellExecute = false };
foreach (string a in args.Skip(1))
    start.ArgumentList.Add(a.Replace("@ports@", String.Join(",", ports)).Replace("@ca@", Convert.ToBase64String(root.RawData)));
int result;
using (Process p = Process.Start(start))
{
    p.WaitForExit();
    result = p.ExitCode;
}
foreach (X509Certificate2 c in certificates)
    c.Dispose();
return result;

/* HTTP/1.1 with connections that stay open */
static void Web(SslStream s, Cut cut, int number)
{
    var input = new BufferedStream(s, 16384);
    for (int request = 1; ; request++)
    {
        string first = Line(input);
        if (first == null)
            return;
        int length = 0;
        for (string line; (line = Line(input)) != "";)
            if (line.StartsWith("Content-Length: ", StringComparison.OrdinalIgnoreCase))
                length = Int32.Parse(line.Substring(16));
        var body = new byte[length];
        input.ReadExactly(body);
        string path = first.Split(' ')[1];
        byte[] answer = path == "/big" ? Big(3000000) : path == "/echo" ? body
            : Encoding.UTF8.GetBytes($"{path} connection {number} request {request} name '{s.TargetHostName}' "
                + (s.SslProtocol == SslProtocols.Tls13 ? "TLS 1.3" : "TLS 1.2"));
        bool ends = path is "/shutdown" or "/drop" or "/cut";
        s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + (ends ? "Connection: close" : "Content-Length: " + answer.Length) + "\r\n\r\n"));
        s.Write(answer);
        if (path is "/shutdown" or "/leave")
            s.ShutdownAsync().Wait();
        if (path == "/cut")
        {
            cut.Now = true;
            s.Write(Big(1000)); /* only a part of this record arrives */
        }
        if (ends || path == "/leave")
        {
            cut.Socket.Shutdown(SocketShutdown.Send);
            cut.CopyTo(Stream.Null);
            return;
        }
    }
}

static byte[] Big(int n)
{
    var b = new byte[n];
    for (int i = 0; i < n; i++)
        b[i] = (byte)(i * 7 + i / 251);
    return b;
}

static string Line(Stream s)
{
    var b = new StringBuilder();
    for (int c; (c = s.ReadByte()) >= 0;)
    {
        if (c == '\n')
            return b.ToString().TrimEnd('\r');
        b.Append((char)c);
    }
    return null;
}

/* Never makes the client wait for its own reading. */
static void Echo(SslStream s)
{
    using var queue = new BlockingCollection<byte[]>();
    var writer = new Thread(() =>
    {
        try
        {
            foreach (byte[] b in queue.GetConsumingEnumerable())
                s.Write(b);
            s.ShutdownAsync().Wait();
        }
        catch (Exception e) when (e is IOException or AggregateException or ObjectDisposedException)
        {
        }
    });
    writer.Start();
    var buffer = new byte[20000];
    try
    {
        for (int n; (n = s.Read(buffer)) > 0;)
            queue.Add(buffer.AsSpan(0, n).ToArray());
    }
    finally
    {
        queue.CompleteAdding();
        writer.Join();
    }
}

/* A connection that can break in the middle of a record */
sealed class Cut(NetworkStream inner) : Stream
{
    public bool Now;
    public Socket Socket => inner.Socket;
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => inner.Read(buffer);
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, Now ? count / 2 : count);
    public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(Now ? buffer.Slice(0, buffer.Length / 2) : buffer);
}
