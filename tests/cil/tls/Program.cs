// HttpClient with a TLS of the program instead of the one of the host, which is tested in differential/source/Secure.cs.
//; out: SecureConnectionError AuthenticationException
//; out: GET /a HTTP/1.1|example.test hello
//; out: names: example.test
//; out: SecureConnectionError InvalidOperationException
//; out: GET /b HTTP/1.1|plain hello
//; expect: exit 0
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sevm.Net.Standard;

/// <summary>A protocol of this test instead of TLS: a greeting, and then all bits are inverted. It hides nothing.</summary>
public sealed class Inverted : Stream
{
    private readonly Stream inner;

    public Inverted(Stream inner) => this.inner = inner;

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = inner.Read(buffer, offset, count);
        for (int i = 0; i < n; i++)
            buffer[offset + i] ^= 0xFF;
        return n;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        var copy = new byte[count];
        for (int i = 0; i < count; i++)
            copy[i] = (byte)(buffer[offset + i] ^ 0xFF);
        inner.Write(copy, 0, count);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }
}

public static class Program
{
    private const byte Greeting = 42;

    private static void Serve(TcpListener listener, bool secure)
    {
        using (TcpClient c = listener.AcceptTcpClient())
        {
            Stream s = c.GetStream();
            if (secure)
            {
                if (s.ReadByte() != Greeting)
                    return;
                s = new Inverted(s);
            }
            var reader = new StreamReader(s);
            string first = reader.ReadLine(), host = "";
            for (string line; !String.IsNullOrEmpty(line = reader.ReadLine());)
                if (line.StartsWith("Host: "))
                    host = line.Substring(6);
            string body = first + "|" + (secure ? host : "plain") + " hello";
            byte[] answer = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n" + body);
            s.Write(answer, 0, answer.Length);
        }
    }

    /// <summary>A server without TLS</summary>
    private static void Refuse(TcpListener listener)
    {
        using (TcpClient c = listener.AcceptTcpClient())
        {
            c.GetStream().Write(Encoding.ASCII.GetBytes("no TLS here\r\n"), 0, 13);
            while (c.GetStream().ReadByte() >= 0) { }
        }
    }

    private static async Task<string> Get(HttpClient c, string url)
    {
        try
        {
            return await c.GetStringAsync(url);
        }
        catch (HttpRequestException e)
        {
            return e.HttpRequestError + " " + (e.InnerException is NotSupportedException ? "NotSupportedException" : e.InnerException is AuthenticationException ? "AuthenticationException"
                : e.InnerException is InvalidOperationException ? "InvalidOperationException" : e.ToString());
        }
    }

    public static async Task<int> Main()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string names = "";
        /* The name of the server stays the one of the address, wherever the connection goes. */
        using (var c = new HttpClient(new SocketsHttpHandler
        {
            ConnectCallback = async (context, token) =>
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port);
                return client.GetStream();
            }
        }))
        {
            Task server = Task.Run(() => Refuse(listener));
            Console.WriteLine(await Get(c, "https://127.0.0.1:" + port + "/"));
            await server;

            Tls.Connect = async (stream, name, token) =>
            {
                names += name;
                await stream.WriteAsync(new byte[] { Greeting }, 0, 1, token);
                return new Inverted(stream);
            };
            server = Task.Run(() => Serve(listener, true));
            Console.WriteLine(await Get(c, "https://example.test/a"));
            await server;
            Console.WriteLine("names: " + names);

            Tls.Connect = (stream, name, token) => throw new InvalidOperationException("no certificate");
            server = Task.Run(() => Serve(listener, true));
            Console.WriteLine(await Get(c, "https://example.test/"));
            await server;

            server = Task.Run(() => Serve(listener, false));
            Console.WriteLine(await Get(c, "http://example.test/b"));
            await server;
        }
        listener.Stop();
        return 0;
    }
}
