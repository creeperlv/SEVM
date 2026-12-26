using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkTests
{
    /* Real sockets on this computer */
    public static class Connections
    {
        internal static string Error(Exception e) => e is SocketException s ? "Socket " + s.SocketErrorCode : e is IOException && e.InnerException is SocketException t ? "IO " + t.SocketErrorCode
            : e is ObjectDisposedException ? "Disposed" : e is OperationCanceledException ? "Canceled" : e is InvalidOperationException ? "Invalid" : e is ArgumentException ? "Argument" : "other " + e;

        private static string Try(Action a)
        {
            try
            {
                a();
                return "no exception";
            }
            catch (Exception e)
            {
                return Error(e);
            }
        }

        private static async Task<string> TryAsync(Func<Task> a)
        {
            try
            {
                await a();
                return "no exception";
            }
            catch (Exception e)
            {
                return Error(e);
            }
        }

        public static void Run()
        {
            Blocking();
            Streams().GetAwaiter().GetResult();
            Datagrams().GetAwaiter().GetResult();
            Options();
            Failures().GetAwaiter().GetResult();
            Names();
        }

        private static void Blocking()
        {
            using (var server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                server.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                server.Listen(5);
                var at = (IPEndPoint)server.LocalEndPoint;
                Show.Line("bound", server.IsBound.ToString() + at.Address + (at.Port > 0) + server.Connected + server.Poll(0, SelectMode.SelectRead));
                using (var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    client.Connect(at);
                    using (Socket peer = server.Accept())
                    {
                        Show.Line("connected", client.Connected.ToString() + peer.Connected + client.RemoteEndPoint.Equals(at) + peer.RemoteEndPoint.Equals(client.LocalEndPoint) + client.Poll(0, SelectMode.SelectRead) + client.Poll(1000, SelectMode.SelectWrite));
                        var b = new byte[10];
                        int sent = client.Send(Encoding.ASCII.GetBytes("hello world"));
                        peer.Poll(-1, SelectMode.SelectRead);
                        int peeked = peer.Receive(b, 2, 3, SocketFlags.Peek);
                        int n = peer.Receive(b, 1, 5, SocketFlags.None), rest = peer.Available;
                        Show.Line("data", sent + " " + peeked + " " + n + " " + rest + Encoding.ASCII.GetString(b, 1, 5));
                        client.Shutdown(SocketShutdown.Send);
                        int all = 0;
                        while ((n = peer.Receive(b)) != 0)
                            all += n;
                        peer.Send(new byte[] { 65, 66 });
                        n = client.Receive(b);
                        Show.Line("half", all + " " + n + " " + b[0] + b[1]);
                        client.ReceiveTimeout = 30;
                        Show.Line("timeout", client.ReceiveTimeout + Try(() => client.Receive(b)));
                        client.Blocking = false;
                        Show.Line("block", Try(() => client.Receive(b)));
                        client.Blocking = true;
                        Show.Line("range", Try(() => client.Receive(b, 5, 6, SocketFlags.None)) + Try(() => client.Receive((byte[])null)) + Try(() => client.Send(b, 11, 0, SocketFlags.None)));
                    }
                }
            }
        }

        private static byte[] Pattern(int n)
        {
            var b = new byte[n];
            for (int i = 0; i < n; i++)
                b[i] = (byte)(i * 7 + (i >> 8));
            return b;
        }

        private static async Task Echo(TcpListener server)
        {
            using (TcpClient c = await server.AcceptTcpClientAsync())
            using (NetworkStream s = c.GetStream())
            {
                var b = new byte[5000];
                int n;
                while ((n = await s.ReadAsync(b, 0, b.Length)) != 0)
                    await s.WriteAsync(b, 0, n);
            }
        }

        private static async Task Streams()
        {
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int port = ((IPEndPoint)server.LocalEndpoint).Port;
            Show.Line("pending", server.Pending());
            var echoes = new Task[3];
            var clients = new Task<string>[3];
            for (int i = 0; i < 3; i++)
            {
                echoes[i] = Echo(server);
                clients[i] = Client(port, 100000 * i + 10);
            }
            await Task.WhenAll(echoes);
            foreach (string s in await Task.WhenAll(clients))
                Show.Line("echo", s);

            /* The synchronous methods, against a task */
            Task echo = Task.Run(() => Echo(server));
            using (var c = new TcpClient())
            {
                c.Connect("127.0.0.1", port);
                NetworkStream s = c.GetStream();
                Show.Line("stream", s.CanRead.ToString() + s.CanWrite + s.CanSeek + s.DataAvailable + c.Connected + s.ReadTimeout);
                var writer = new StreamWriter(s) { AutoFlush = true };
                var reader = new StreamReader(s);
                writer.WriteLine("one line");
                writer.WriteLine("two");
                Show.Line("lines", reader.ReadLine() + reader.ReadLine());
                c.Client.Shutdown(SocketShutdown.Send);
                Show.Line("end", reader.ReadLine());
            }
            await echo;
            server.Stop();
            Show.Line("stopped", Try(() => server.AcceptTcpClient()));
        }

        private static async Task<string> Client(int port, int size)
        {
            using (var c = new TcpClient())
            {
                await c.ConnectAsync(IPAddress.Loopback, port);
                c.NoDelay = true;
                NetworkStream s = c.GetStream();
                byte[] b = Pattern(size), result = new byte[size];
                Task write = Write(s, b);
                int at = 0, n;
                while (at < size && (n = await s.ReadAsync(result, at, size - at)) != 0)
                    at += n;
                await write;
                c.Client.Shutdown(SocketShutdown.Send);
                int bad = 0;
                for (int i = 0; i < size; i++)
                    if (b[i] != result[i])
                        bad++;
                return at + " " + bad + " " + await s.ReadAsync(result, 0, 5);
            }
        }

        private static async Task Write(NetworkStream s, byte[] b)
        {
            for (int at = 0; at < b.Length; at += 30000)
                await s.WriteAsync(b, at, Math.Min(30000, b.Length - at));
        }

        private static async Task Datagrams()
        {
            using (var a = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            using (var b = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                var to = (IPEndPoint)b.Client.LocalEndPoint;
                Show.Line("udp", a.Send(Encoding.ASCII.GetBytes("packet"), 6, to) + a.Send(new byte[0], 0, to));
                IPEndPoint from = null;
                byte[] got = b.Receive(ref from);
                Show.Line("udp", Encoding.ASCII.GetString(got) + from.Equals(a.Client.LocalEndPoint) + b.Receive(ref from).Length);
                Task<UdpReceiveResult> later = b.ReceiveAsync();
                a.Connect(to);
                await a.SendAsync(new byte[] { 1, 2, 3 }, 3);
                UdpReceiveResult r = await later;
                Show.Line("udp", r.Buffer.Length + " " + r.Buffer[2] + r.RemoteEndPoint.Equals(from) + Try(() => a.Send(got, 1, to)));
                b.Client.ReceiveTimeout = 20;
                Show.Line("udp", Try(() => b.Receive(ref from)));
            }
        }

        private static void Options()
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                Show.Line("options", s.NoDelay.ToString() + s.Blocking + s.ReceiveTimeout + s.SendTimeout + (int)s.AddressFamily + (int)s.SocketType + (int)s.ProtocolType + s.IsBound);
                s.NoDelay = true;
                s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                s.SendTimeout = 70;
                s.ReceiveBufferSize = 20000;
                Show.Line("options", s.NoDelay.ToString() + ((int)s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive) != 0) + s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendTimeout) + (s.ReceiveBufferSize >= 20000));
                Show.Line("options", Try(() => s.Listen(1)).StartsWith("Socket") + Try(() => s.Send(new byte[1])).Replace("Shutdown", "NotConnected") + Try(() => s.ReceiveTimeout = -2) + Try(() => { EndPoint e = s.RemoteEndPoint; }));
                s.Dispose();
                s.Dispose();
                Show.Line("options", Try(() => s.Send(new byte[1])) + Try(() => { bool x = s.NoDelay; }) + s.Connected);
            }
            using (var s = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp))
            {
                bool before = s.DualMode;
                s.DualMode = true;
                Show.Line("dual", s.DualMode);
            }
        }

        private static async Task Failures()
        {
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            var at = (IPEndPoint)server.LocalEndpoint;
            using (var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                Show.Line("in use", Try(() => { second.Bind(at); second.Listen(1); }).Replace("AccessDenied", "AddressAlreadyInUse"));
            using (var c = new TcpClient())
            {
                Show.Line("unconnected", c.Connected + Try(() => c.GetStream()));
                await c.ConnectAsync(IPAddress.Loopback, at.Port);
                TcpClient peer = server.AcceptTcpClient();
                NetworkStream s = c.GetStream();
                using (var stop = new CancellationTokenSource(30))
                    Show.Line("canceled", await TryAsync(() => s.ReadAsync(new byte[5], 0, 5, stop.Token)));
                s.Write(new byte[9], 0, 9);
                peer.Client.Poll(-1, SelectMode.SelectRead);
                peer.Client.Dispose(); /* It has not read everything, which the other side learns. */
                Show.Line("reset", await TryAsync(() => s.ReadAsync(new byte[5], 0, 5)));
                s.Dispose();
                Show.Line("closed", Try(() => s.ReadByte()) + await TryAsync(() => s.WriteAsync(new byte[5], 0, 5)) + s.CanRead);
            }
            Task<TcpClient> never = server.AcceptTcpClientAsync();
            await Task.Delay(20);
            server.Stop();
            Show.Line("stop", await TryAsync(() => never));
            using (var c = new TcpClient())
                Show.Line("refused", await TryAsync(() => c.ConnectAsync(IPAddress.Loopback, at.Port)));
        }

        private static void Names()
        {
            Show.Line("names", Dns.GetHostName().Length > 0);
            bool found = false;
            foreach (IPAddress a in Dns.GetHostAddresses("localhost"))
                found |= IPAddress.IsLoopback(a);
            Show.Line("names", found.ToString() + Dns.GetHostAddresses("1.2.3.4")[0] + Try(() => Dns.GetHostAddresses("no-such-name.invalid")).Replace("TryAgain", "HostNotFound").Replace("NoData", "HostNotFound"));
        }
    }
}
