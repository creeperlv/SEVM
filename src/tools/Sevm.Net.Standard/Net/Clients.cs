using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    /// <summary>The data of a connection. Reading ends with 0 when the other side has finished.</summary>
    public class NetworkStream : Stream
    {
        private readonly bool owns;
        private bool closed;

        public NetworkStream(Socket socket) : this(socket, false) { }

        public NetworkStream(Socket socket, bool ownsSocket)
        {
            if (socket == null)
                UrtRuntime.ArgumentNull("socket");
            if (!socket.Connected)
                throw new IOException("The operation is not allowed on non-connected sockets.");
            Socket = socket;
            owns = ownsSocket;
        }

        public Socket Socket { get; }
        public override bool CanRead => !closed;
        public override bool CanWrite => !closed;
        public override bool CanSeek => false;
        public bool DataAvailable => Socket.Poll(0, SelectMode.SelectRead) && Socket.Available != 0;
        public override long Length => throw Seeking();
        public override long Seek(long offset, SeekOrigin origin) => throw Seeking();
        public override void SetLength(long value) => throw Seeking();
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private static Exception Seeking() => new NotSupportedException("This stream does not support seek operations.");

        public override long Position
        {
            get => throw Seeking();
            set => throw Seeking();
        }

        public int ReadTimeout
        {
            get => Socket.ReceiveTimeout == 0 ? -1 : Socket.ReceiveTimeout;
            set => Socket.ReceiveTimeout = value;
        }

        public int WriteTimeout
        {
            get => Socket.SendTimeout == 0 ? -1 : Socket.SendTimeout;
            set => Socket.SendTimeout = value;
        }

        private void Check()
        {
            if (closed)
                throw new ObjectDisposedException("System.Net.Sockets.NetworkStream");
        }

        private static Exception Failed(bool reading, Exception e) =>
            new IOException((reading ? "Unable to read data from the transport connection: " : "Unable to write data to the transport connection: ") + e.Message + ".", e);

        public override int Read(byte[] buffer, int offset, int count)
        {
            Check();
            IOError.CheckRange(buffer, offset, count);
            try
            {
                return Socket.Receive(buffer, offset, count, SocketFlags.None);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                throw Failed(true, e);
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Check();
            IOError.CheckRange(buffer, offset, count);
            try
            {
                Socket.Send(buffer, offset, count, SocketFlags.None);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                throw Failed(false, e);
            }
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Check();
            try
            {
                return await Socket.ReceiveAsync(buffer, offset, count, SocketFlags.None, cancellationToken);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                throw Failed(true, e);
            }
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Check();
            try
            {
                await Socket.SendAsync(buffer, offset, count, SocketFlags.None, cancellationToken);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                throw Failed(false, e);
            }
        }

        public override ValueTask DisposeAsync()
        {
            Dispose();
            return default(ValueTask);
        }

        protected override void Dispose(bool disposing)
        {
            if (closed)
                return;
            closed = true;
            if (!owns)
                return;
            try
            {
                Socket.Shutdown(SocketShutdown.Both);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
            {
                /* The other side was faster. */
            }
            Socket.Dispose();
        }
    }

    public class TcpClient : IDisposable
    {
        private Socket client;
        private NetworkStream stream;
        private readonly AddressFamily family;

        public TcpClient() : this(AddressFamily.Unspecified) { }

        /// <summary>Without a family, it is the one of the address it connects to.</summary>
        public TcpClient(AddressFamily family)
        {
            this.family = family;
            if (family != AddressFamily.Unspecified)
                client = New(family);
        }

        public TcpClient(string hostname, int port) : this() => Connect(hostname, port);
        internal TcpClient(Socket accepted) : this() { client = accepted; }

        private static Socket New(AddressFamily family) => new Socket(family, SocketType.Stream, ProtocolType.Tcp);

        public Socket Client
        {
            get => client;
            set => client = value;
        }

        public bool Connected => client != null && client.Connected;
        public int Available => client.Available;

        public bool NoDelay
        {
            get => client.NoDelay;
            set => client.NoDelay = value;
        }

        public int ReceiveTimeout
        {
            get => client.ReceiveTimeout;
            set => client.ReceiveTimeout = value;
        }

        public int SendTimeout
        {
            get => client.SendTimeout;
            set => client.SendTimeout = value;
        }

        /* Each address gets a socket of its own: a socket that has failed cannot always try again. */
        private Socket Next(IPAddress address)
        {
            if (family != AddressFamily.Unspecified && address.AddressFamily != family)
                return null;
            if (client != null && client.Connected)
                throw new SocketException((int)SocketError.IsConnected);
            client?.Dispose();
            return client = New(address.AddressFamily);
        }

        public void Connect(IPAddress address, int port) => Connect(new[] { address }, port);
        public void Connect(IPEndPoint remoteEP) => Connect(remoteEP.Address, remoteEP.Port);
        public void Connect(string hostname, int port) => Connect(Dns.GetHostAddresses(hostname), port);

        public void Connect(IPAddress[] ipAddresses, int port)
        {
            Exception last = new SocketException((int)SocketError.HostNotFound);
            foreach (IPAddress a in ipAddresses)
            {
                Socket s = Next(a);
                if (s == null)
                    continue;
                try
                {
                    s.Connect(new IPEndPoint(a, port));
                    return;
                }
                catch (SocketException e)
                {
                    last = e;
                }
            }
            throw last;
        }

        public Task ConnectAsync(IPAddress address, int port) => ConnectAsync(new[] { address }, port, CancellationToken.None);
        public Task ConnectAsync(IPEndPoint remoteEP) => ConnectAsync(new[] { remoteEP.Address }, remoteEP.Port, CancellationToken.None);
        public Task ConnectAsync(string host, int port) => ConnectAsync(host, port, CancellationToken.None);
        public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken) => await ConnectAsync(await Dns.GetHostAddressesAsync(host), port, cancellationToken);

        public async Task ConnectAsync(IPAddress[] addresses, int port, CancellationToken cancellationToken)
        {
            Exception last = new SocketException((int)SocketError.HostNotFound);
            foreach (IPAddress a in addresses)
            {
                Socket s = Next(a);
                if (s == null)
                    continue;
                try
                {
                    await s.ConnectAsync(new IPEndPoint(a, port), cancellationToken);
                    return;
                }
                catch (SocketException e)
                {
                    last = e;
                }
            }
            throw last;
        }

        public NetworkStream GetStream()
        {
            if (stream != null)
                return stream;
            if (!Connected)
                throw new InvalidOperationException("The operation is not allowed on non-connected sockets.");
            return stream = new NetworkStream(client, true);
        }

        public void Close() => Dispose();
        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (stream != null)
                stream.Dispose();
            else
                client?.Dispose();
        }
    }

    public class TcpListener
    {
        private readonly IPEndPoint endPoint;
        private Socket server;
        private bool active;

        public TcpListener(IPEndPoint localEP)
        {
            if (localEP == null)
                UrtRuntime.ArgumentNull("localEP");
            endPoint = localEP;
            server = new Socket(localEP.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        }

        public TcpListener(IPAddress localaddr, int port) : this(new IPEndPoint(localaddr, port)) { }

        public static TcpListener Create(int port)
        {
            var result = new TcpListener(IPAddress.IPv6Any, port);
            result.server.DualMode = true;
            return result;
        }

        public Socket Server => server;
        protected bool Active => active;
        public EndPoint LocalEndpoint => active ? server.LocalEndPoint : endPoint;

        public void Start() => Start(128);

        public void Start(int backlog)
        {
            if (active)
                return;
            if (server == null)
                server = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            server.Bind(endPoint);
            server.Listen(backlog);
            active = true;
        }

        public void Stop()
        {
            server?.Dispose();
            server = null;
            active = false;
        }

        public void Dispose() => Stop();

        private Socket Started()
        {
            if (!active)
                throw new InvalidOperationException("Not listening. You must call the Start() method before calling this method.");
            return server;
        }

        public bool Pending() => Started().Poll(0, SelectMode.SelectRead);
        public Socket AcceptSocket() => Started().Accept();
        public TcpClient AcceptTcpClient() => new TcpClient(Started().Accept());
        public Task<Socket> AcceptSocketAsync() => Started().AcceptAsync();
        public Task<TcpClient> AcceptTcpClientAsync() => AcceptTcpClientAsync(CancellationToken.None);
        public async Task<TcpClient> AcceptTcpClientAsync(CancellationToken cancellationToken) => new TcpClient(await Started().AcceptAsync(cancellationToken));
    }

    public class UdpClient : IDisposable
    {
        private const int Largest = 65536;
        private IPEndPoint remote;

        public UdpClient() : this(AddressFamily.InterNetwork) { }
        public UdpClient(AddressFamily family) { Client = new Socket(family, SocketType.Dgram, ProtocolType.Udp); }
        public UdpClient(int port) : this(new IPEndPoint(IPAddress.Any, port)) { }
        public UdpClient(IPEndPoint localEP) : this(localEP.AddressFamily) => Client.Bind(localEP);
        public UdpClient(string hostname, int port) : this() => Connect(hostname, port);

        public Socket Client { get; set; }
        public int Available => Client.Available;

        public bool EnableBroadcast
        {
            get => Client.EnableBroadcast;
            set => Client.EnableBroadcast = value;
        }

        public void Connect(string hostname, int port) => Connect(Find(hostname, port));
        public void Connect(IPAddress addr, int port) => Connect(new IPEndPoint(addr, port));

        public void Connect(IPEndPoint endPoint)
        {
            Client.Connect(endPoint);
            remote = endPoint;
        }

        private IPEndPoint Find(string hostname, int port)
        {
            foreach (IPAddress a in Dns.GetHostAddresses(hostname))
                if (a.AddressFamily == Client.AddressFamily)
                    return new IPEndPoint(a, port);
            throw new SocketException((int)SocketError.HostNotFound);
        }

        public byte[] Receive(ref IPEndPoint remoteEP)
        {
            var b = new byte[Largest];
            EndPoint from = remoteEP;
            int n = Client.ReceiveFrom(b, 0, b.Length, SocketFlags.None, ref from);
            remoteEP = (IPEndPoint)from;
            Array.Resize(ref b, n);
            return b;
        }

        public async Task<UdpReceiveResult> ReceiveAsync()
        {
            var b = new byte[Largest];
            SocketReceiveFromResult r = await Client.ReceiveFromAsync(new ArraySegment<byte>(b), SocketFlags.None, null);
            Array.Resize(ref b, r.ReceivedBytes);
            return new UdpReceiveResult(b, (IPEndPoint)r.RemoteEndPoint);
        }

        public int Send(byte[] dgram, int bytes, IPEndPoint endPoint)
        {
            if (remote != null && endPoint != null)
                throw new InvalidOperationException("Cannot send packets to an arbitrary host while connected.");
            return endPoint == null ? Client.Send(dgram, 0, bytes, SocketFlags.None) : Client.SendTo(dgram, 0, bytes, SocketFlags.None, endPoint);
        }

        public int Send(byte[] dgram, int bytes) => Send(dgram, bytes, null);
        public int Send(byte[] dgram, int bytes, string hostname, int port) => Send(dgram, bytes, Find(hostname, port));
        public Task<int> SendAsync(byte[] datagram, int bytes, IPEndPoint endPoint) => endPoint == null ? Client.SendAsync(new ArraySegment<byte>(datagram, 0, bytes), SocketFlags.None) : Client.SendToAsync(new ArraySegment<byte>(datagram, 0, bytes), SocketFlags.None, endPoint);
        public Task<int> SendAsync(byte[] datagram, int bytes) => SendAsync(datagram, bytes, null);
        public void Close() => Dispose();
        public void Dispose() => Client.Dispose();
    }
}
