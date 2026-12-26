using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkTests
{
    /* TLS with the servers of tests/cil/tls_server, which are not part of this program */
    public static class Secure
    {
        private static readonly Dictionary<string, int> Ports = new Dictionary<string, int>();
        private static X509Certificate2 root;

        private static X509ChainPolicy Trust()
        {
            var p = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            p.CustomTrustStore.Add(root);
            return p;
        }

        private static string Url(string server, string path) => "https://127.0.0.1:" + Ports[server] + path;

        private static string Name(Exception e)
        {
            string s = e is AuthenticationException ? "AuthenticationException" : e is HttpRequestException h ? "HttpRequestException " + h.HttpRequestError
                : e is TaskCanceledException ? "TaskCanceledException" : e is HttpIOException i ? "HttpIOException " + i.HttpRequestError : e is IOException ? "IOException"
                : e is ObjectDisposedException ? "ObjectDisposedException" : e is InvalidOperationException ? "InvalidOperationException"
                : e is ArgumentException ? "ArgumentException" : e.ToString();
            return e.InnerException is AuthenticationException || e is HttpRequestException && e.InnerException != null ? s + " < " + Name(e.InnerException) : s;
        }

        private static async Task Get(string label, HttpClient c, string server, string path = "/")
        {
            if (Ports[server] == 0)
            {
                Console.WriteLine(label + ": not on this system");
                return;
            }
            try
            {
                Console.WriteLine(label + ": " + await c.GetStringAsync(Url(server, path)));
            }
            catch (Exception e)
            {
                Console.WriteLine(label + ": " + Name(e));
            }
        }

        private static HttpClient Client(string name, SslProtocols versions = SslProtocols.None, RemoteCertificateValidationCallback callback = null, bool trust = true)
        {
            var h = new SocketsHttpHandler();
            h.SslOptions.EnabledSslProtocols = versions;
            h.SslOptions.RemoteCertificateValidationCallback = callback;
            if (trust)
                h.SslOptions.CertificateChainPolicy = Trust();
            var c = new HttpClient(h);
            c.DefaultRequestHeaders.Host = name;
            return c;
        }

        public static void Run(string ports, string ca)
        {
            foreach (string p in ports.Split(','))
                Ports[p.Substring(0, p.IndexOf('='))] = Int32.Parse(p.Substring(p.IndexOf('=') + 1));
            root = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(ca));
            Certificates();
            Https().GetAwaiter().GetResult();
            Callbacks().GetAwaiter().GetResult();
            Streams();
            Duplex().GetAwaiter().GetResult();
        }

        private static void Certificates()
        {
            string pem = root.ExportCertificatePem();
            X509Certificate2 again = X509Certificate2.CreateFromPem("text before\n" + pem + "\n");
            Console.WriteLine(pem.StartsWith("-----BEGIN CERTIFICATE-----\n") + " " + again.Equals(root) + " " + (again.GetHashCode() == root.GetHashCode())
                + " " + (again.RawData.Length == root.GetRawCertData().Length));
            Console.WriteLine(X509CertificateLoader.LoadCertificate(Encoding.ASCII.GetBytes(pem)).Equals((object)root));
            var all = new X509Certificate2Collection();
            all.ImportFromPem(pem + "\n" + pem);
            Console.WriteLine(all.Count + " " + all[1].Equals(root));
            try
            {
                X509Certificate2.CreateFromPem("nothing");
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                Console.WriteLine("CryptographicException");
            }
        }

        private static async Task Https()
        {
            using (HttpClient c = Client("example.test"))
            {
                await Get("web", c, "web", "/a");
                await Get("web", c, "web", "/b"); /* the same connection */
                await Get("rsa", c, "rsa");
                await Get("new", c, "new");
                await Get("chain", c, "chain");
                await Get("expired", c, "expired");
                await Get("unknown", c, "unknown");
                await Get("both", c, "both");
                await Get("client", c, "client");
                await Get("garbage", c, "garbage");
                await Get("closed", c, "closed");
                await Get("again", c, "web", "/c"); /* The failures have changed nothing. */
                c.DefaultRequestHeaders.Host = "other.test:1"; /* The open connection is not good for this name. */
                await Get("other name", c, "web");
                c.DefaultRequestHeaders.Host = "example.test:1";
                await Get("with a port", c, "rsa");
                c.DefaultRequestHeaders.Host = "example.test";

                byte[] big = await c.GetByteArrayAsync(Url("web", "/big"));
                long sum = 0;
                for (int i = 0; i < big.Length; i++)
                    sum = sum * 31 + big[i];
                Console.WriteLine(big.Length + " " + sum);
                HttpResponseMessage r = await c.PostAsync(Url("web", "/echo"), new ByteArrayContent(big));
                byte[] back = await r.Content.ReadAsByteArrayAsync();
                long sum2 = 0;
                for (int i = 0; i < back.Length; i++)
                    sum2 = sum2 * 31 + back[i];
                Console.WriteLine(back.Length + " " + (sum == sum2));

                await Get("shutdown", c, "new", "/shutdown");
                await Get("drop", c, "new", "/drop");
                await Get("cut", c, "new", "/cut");
                await Get("leave", c, "rsa", "/leave"); /* closes a connection that would stay open */
                await Get("after", c, "rsa", "/after");
            }
            using (HttpClient c = Client("old.test")) /* A name of its own, because Schannel remembers in .NET which versions a server has. */
            {
                await Get("old", c, "old");
                await Get("shutdown", c, "old", "/shutdown");
                await Get("drop", c, "old", "/drop");
                await Get("cut", c, "old", "/cut");
            }
            using (HttpClient c = Client(null)) /* the name in the address, which is a number here */
            {
                await Get("address", c, "web");
                await Get("no address", c, "name");
            }
            using (HttpClient c = Client("a.example.test"))
            {
                await Get("wildcard", c, "wild");
                await Get("wrong name", c, "web");
            }
            using (HttpClient c = Client("example.test"))
                await Get("no wildcard", c, "wild");
            using (HttpClient c = Client("a.b.example.test"))
                await Get("no wildcard", c, "wild");
            using (HttpClient c = Client("example.test", trust: false))
                await Get("roots of the system", c, "web");
            using (HttpClient c = Client("example.test", SslProtocols.Tls12))
            {
                await Get("only 1.2", c, "web");
                await Get("only 1.2", c, "new");
            }
            using (HttpClient c = Client("example.test", SslProtocols.Tls13))
            {
                await Get("only 1.3", c, "web");
                c.DefaultRequestHeaders.Host = "old.test";
                await Get("only 1.3", c, "old");
            }
            using (HttpClient c = Client("example.test"))
            {
                c.Timeout = TimeSpan.FromMilliseconds(300);
                try
                {
                    await c.GetStringAsync(Url("silent", "/"));
                }
                catch (TaskCanceledException)
                {
                    Console.WriteLine("too slow");
                }
            }
        }

        private static async Task Callbacks()
        {
            var seen = new List<string>();
            foreach (string server in new[] { "web", "expired", "unknown", "both" })
                using (HttpClient c = Client("example.test", callback: (sender, certificate, chain, errors) =>
                {
                    seen.Add((sender is SslStream) + " " + (certificate.GetRawCertData().Length > 100) + " " + (int)errors);
                    return server != "web";
                }))
                {
                    await Get(server, c, server);
                    Console.WriteLine(String.Join("; ", seen));
                }

            var h = new HttpClientHandler();
            h.ServerCertificateCustomValidationCallback = (request, certificate, chain, errors) =>
            {
                Console.WriteLine(request.RequestUri.AbsolutePath + " " + (int)errors + " " + certificate.Equals(root));
                return request.RequestUri.AbsolutePath == "/yes";
            };
            using (var c = new HttpClient(h))
            {
                await Get("handler", c, "name", "/no");
                await Get("handler", c, "name", "/yes");
            }
            h = new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator };
            using (var c = new HttpClient(h))
                await Get("any", c, "both");
        }

        private static string Fails(Action a)
        {
            try
            {
                a();
                return "no exception";
            }
            catch (Exception e)
            {
                return Name(e);
            }
        }

        private static void Streams()
        {
            using (var client = new TcpClient("127.0.0.1", Ports["echo"]))
            {
                var s = new SslStream(client.GetStream(), true);
                Console.WriteLine(s.IsAuthenticated + " " + s.CanRead + " " + s.CanWrite + " " + Fails(() => s.ReadByte()) + ", " + Fails(() => s.WriteByte(1)));
                s.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = "example.test", CertificateChainPolicy = Trust() });
                Console.WriteLine(s.IsAuthenticated + " " + s.IsEncrypted + " " + s.IsServer + " " + s.CanRead + " " + s.CanWrite + " " + s.CanSeek + " "
                    + s.TargetHostName + " " + (s.SslProtocol == SslProtocols.Tls13) + " " + (s.RemoteCertificate.GetRawCertData().Length > 100));
                byte[] hello = Encoding.UTF8.GetBytes("hello");
                s.Write(hello, 0, 5);
                s.Write(hello, 0, 0);
                var b = new byte[10];
                int n = 0;
                while (n < 5)
                    n += s.Read(b, n, 3); /* less than the record has */
                Console.WriteLine(Encoding.UTF8.GetString(b, 0, n));
                s.ShutdownAsync().GetAwaiter().GetResult();
                Console.WriteLine(s.Read(b, 0, 10) + " " + s.Read(b, 0, 10));
                s.Dispose();
                s.Dispose();
                Console.WriteLine(s.CanRead + " " + Fails(() => s.ReadByte()) + ", " + Fails(() => s.Write(b, 0, 1)));
                Console.WriteLine(client.Client.Poll(0, SelectMode.SelectWrite)); /* leaveInnerStreamOpen */
            }
            using (var client = new TcpClient("127.0.0.1", Ports["unknown"]))
            using (var s = new SslStream(client.GetStream(), false, (sender, certificate, chain, errors) => errors == SslPolicyErrors.RemoteCertificateChainErrors))
            {
                Console.WriteLine(Fails(() => s.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = "example.test",
                    RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => true })));
                s.AuthenticateAsClient("example.test");
                Console.WriteLine(s.IsAuthenticated);
            }
            using (var client = new TcpClient("127.0.0.1", Ports["closed"]))
            using (var s = new SslStream(client.GetStream()))
                Console.WriteLine(Fails(() => s.AuthenticateAsClient("example.test")));
            Console.WriteLine(Fails(() => new SslStream(null)) + ", " + Fails(() => new SslStream(new MemoryStream(new byte[1], false))));
        }

        /* Reads and writes at the same time */
        private static async Task Duplex()
        {
            const int total = 1000000;
            using (var client = new TcpClient("127.0.0.1", Ports["echo"]))
            using (var s = new SslStream(client.GetStream()))
            {
                await s.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "example.test", CertificateChainPolicy = Trust() }, CancellationToken.None);
                Task writer = Task.Run(async () =>
                {
                    var b = new byte[33333];
                    for (int at = 0; at < total;)
                    {
                        int n = Math.Min(b.Length, total - at);
                        for (int i = 0; i < n; i++)
                            b[i] = (byte)((at + i) % 253);
                        await s.WriteAsync(b, 0, n);
                        at += n;
                    }
                });
                var buffer = new byte[40000];
                int got = 0, wrong = 0;
                for (int n; got < total && (n = await s.ReadAsync(buffer, 0, buffer.Length)) != 0;)
                    for (int i = 0; i < n; i++)
                        if (buffer[i] != (byte)(got++ % 253))
                            wrong++;
                await writer;
                Console.WriteLine(got + " " + wrong);
                if (Ports["half"] == 0)
                {
                    Console.WriteLine("half closed: not on this system");
                    return;
                }
                /* Reading works after the end of writing. Not at the same time, because .NET on Windows then fails now and then. */
                await s.WriteAsync(new byte[total], 0, total);
                await s.ShutdownAsync();
                got = 0;
                for (int n; (n = await s.ReadAsync(buffer, 0, buffer.Length)) != 0;)
                    got += n;
                Console.WriteLine(got);
            }
        }
    }
}
