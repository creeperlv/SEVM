using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using sevmciltcore;
using Sevm.Net.Standard.Posix;
using Posix = Sevm.Net.Standard.Posix.Sockets;
using Calls = Sevm.Net.Standard.Posix.Net;

namespace System.ComponentModel
{
    public class Win32Exception : Exception
    {
        public int NativeErrorCode { get; }
        public Win32Exception(int error) : this(error, "Error " + error) { }

        public Win32Exception(int error, string message) : base(message) { NativeErrorCode = error; }
    }
}

namespace System.Net.Sockets
{
    public enum AddressFamily { Unknown = -1, Unspecified = 0, Unix = 1, InterNetwork = 2, InterNetworkV6 = 23 }
    public enum SocketType { Unknown = -1, Stream = 1, Dgram = 2 }
    public enum ProtocolType { Unknown = -1, Unspecified = 0, IP = 0, Tcp = 6, Udp = 17 }
    public enum SocketShutdown { Receive, Send, Both }

    [Flags]
    public enum SocketFlags { None = 0, Peek = 2 }

    public enum SelectMode { SelectRead, SelectWrite, SelectError }
    public enum SocketOptionLevel { IP = 0, Tcp = 6, Udp = 17, IPv6 = 41, Socket = 0xFFFF }
    public enum SocketOptionName { NoDelay = 1, ReuseAddress = 4, KeepAlive = 8, IPv6Only = 27, Broadcast = 32, Linger = 128, SendBuffer = 4097, ReceiveBuffer = 4098, SendTimeout = 4101, ReceiveTimeout = 4102, Error = 4103 }

    /// <summary>The numbers of .NET, which are those of Windows</summary>
    public enum SocketError
    {
        SocketError = -1, Success = 0, OperationAborted = 995, IOPending = 997, Interrupted = 10004, AccessDenied = 10013, Fault = 10014, InvalidArgument = 10022,
        TooManyOpenSockets = 10024, WouldBlock = 10035, InProgress = 10036, AlreadyInProgress = 10037, NotSocket = 10038, DestinationAddressRequired = 10039,
        MessageSize = 10040, ProtocolType = 10041, ProtocolOption = 10042, ProtocolNotSupported = 10043, SocketNotSupported = 10044, OperationNotSupported = 10045,
        ProtocolFamilyNotSupported = 10046, AddressFamilyNotSupported = 10047, AddressAlreadyInUse = 10048, AddressNotAvailable = 10049, NetworkDown = 10050,
        NetworkUnreachable = 10051, NetworkReset = 10052, ConnectionAborted = 10053, ConnectionReset = 10054, NoBufferSpaceAvailable = 10055, IsConnected = 10056,
        NotConnected = 10057, Shutdown = 10058, TimedOut = 10060, ConnectionRefused = 10061, HostDown = 10064, HostUnreachable = 10065, HostNotFound = 11001, TryAgain = 11002, NoData = 11004
    }

    public class SocketException : Win32Exception
    {
        public SocketException(int errorCode) : base(errorCode, MessageOf((SocketError)errorCode)) { }
        public SocketException(int errorCode, string message) : base(errorCode, message) { }

        /* The negative number of a syscall */
        internal SocketException(long result) : this((int)Of(result)) { }

        public SocketError SocketErrorCode => (SocketError)NativeErrorCode;
        public int ErrorCode => NativeErrorCode;

        internal static SocketError Of(long result)
        {
            switch ((int)-result)
            {
                case 0: return SocketError.Success;
                case Errno.EACCES:
                case Errno.EPERM: return SocketError.AccessDenied;
                case Errno.EINVAL: return SocketError.InvalidArgument;
                case Errno.EMFILE:
                case Errno.ENFILE: return SocketError.TooManyOpenSockets;
                case Errno.EAGAIN: return SocketError.WouldBlock;
                case Errno.EINPROGRESS: return SocketError.InProgress;
                case Errno.EALREADY: return SocketError.AlreadyInProgress;
                case Errno.EBADF:
                case Errno.ENOTSOCK: return SocketError.NotSocket;
                case Errno.EDESTADDRREQ: return SocketError.DestinationAddressRequired;
                case Errno.EMSGSIZE: return SocketError.MessageSize;
                case Errno.EPROTOTYPE: return SocketError.ProtocolType;
                case Errno.ENOPROTOOPT: return SocketError.ProtocolOption;
                case Errno.EPROTONOSUPPORT: return SocketError.ProtocolNotSupported;
                case Errno.EOPNOTSUPP: return SocketError.OperationNotSupported;
                case Errno.EAFNOSUPPORT: return SocketError.AddressFamilyNotSupported;
                case Errno.EADDRINUSE: return SocketError.AddressAlreadyInUse;
                case Errno.EADDRNOTAVAIL: return SocketError.AddressNotAvailable;
                case Errno.ENETDOWN: return SocketError.NetworkDown;
                case Errno.ENETUNREACH: return SocketError.NetworkUnreachable;
                case Errno.ECONNABORTED: return SocketError.ConnectionAborted;
                case Errno.ECONNRESET: return SocketError.ConnectionReset;
                case Errno.ENOBUFS:
                case Errno.ENOMEM: return SocketError.NoBufferSpaceAvailable;
                case Errno.EISCONN: return SocketError.IsConnected;
                case Errno.ENOTCONN: return SocketError.NotConnected;
                case Errno.EPIPE: return SocketError.Shutdown;
                case Errno.ETIMEDOUT: return SocketError.TimedOut;
                case Errno.ECONNREFUSED: return SocketError.ConnectionRefused;
                case Errno.EHOSTUNREACH: return SocketError.HostUnreachable;
                case Errno.EINTR: return SocketError.Interrupted;
                default: return SocketError.SocketError;
            }
        }

        private static string MessageOf(SocketError error)
        {
            switch (error)
            {
                case SocketError.AccessDenied: return "Permission denied";
                case SocketError.AddressAlreadyInUse: return "Address already in use";
                case SocketError.AddressNotAvailable: return "Cannot assign requested address";
                case SocketError.ConnectionRefused: return "Connection refused";
                case SocketError.ConnectionReset: return "Connection reset by peer";
                case SocketError.HostNotFound: return "Name or service not known";
                case SocketError.HostUnreachable: return "No route to host";
                case SocketError.NetworkUnreachable: return "Network is unreachable";
                case SocketError.NotConnected: return "Transport endpoint is not connected";
                case SocketError.Shutdown: return "Broken pipe";
                case SocketError.TimedOut: return "Connection timed out";
                case SocketError.WouldBlock: return "Resource temporarily unavailable";
                case SocketError.InvalidArgument: return "Invalid argument";
                default: return "Socket error " + (int)error;
            }
        }
    }

    public struct UdpReceiveResult
    {
        public byte[] Buffer { get; }
        public IPEndPoint RemoteEndPoint { get; }

        public UdpReceiveResult(byte[] buffer, IPEndPoint remoteEndPoint)
        {
            Buffer = buffer;
            RemoteEndPoint = remoteEndPoint;
        }
    }

    public struct SocketReceiveFromResult
    {
        public int ReceivedBytes;
        public EndPoint RemoteEndPoint;
    }

    /// <summary>
    /// Every socket of the system is in non-blocking mode. A call that must wait does so here, in short pieces, so that
    /// it ends when another thread closes the socket or cancels, and other emulated threads go on.
    /// </summary>
    public class Socket : IDisposable
    {
        private const int Slice = 50; /* milliseconds */
        private const int In = 1, Out = 4;

        private readonly int fd;
        private readonly AddressFamily family;
        private readonly SocketType type;
        private readonly ProtocolType protocol;
        private int users; /* calls that run now. The last one closes it. The lock is `this`. */
        private Flag closed, connected;
        private bool listening;
        private int receiveTimeout, sendTimeout;
        private IPEndPoint remote;

        [SevmSyscallExists(0x0008, 0x01)] private static extern bool Exists();

        public static bool OSSupportsIPv4 => Exists();
        public static bool OSSupportsIPv6 => Exists();

        public Socket(SocketType socketType, ProtocolType protocolType) : this(AddressFamily.InterNetworkV6, socketType, protocolType) { }

        public Socket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType)
        {
            if (!Exists())
                throw new NotSupportedException("This host has no network.");
            int f = addressFamily == AddressFamily.InterNetwork ? Posix.AF_INET : addressFamily == AddressFamily.InterNetworkV6 ? Posix.AF_INET6 : -1;
            if (f < 0)
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);
            long r = Calls.Socket(f, (int)socketType, (int)protocolType);
            if (r < 0)
                throw new SocketException(r);
            fd = (int)r;
            family = addressFamily;
            type = socketType;
            protocol = protocolType;
            Io.SetNonblock(fd, 1);
            if (type == SocketType.Stream && Info.Os() != OsId.WINDOWS)
                Calls.Setsockopt(fd, Posix.SOL_SOCKET, Posix.SO_REUSEADDR, 1); /* as .NET: a server can start again at once */
        }

        private Socket(int fd, Socket listener, IPEndPoint remote)
        {
            this.fd = fd;
            this.remote = remote;
            family = listener.family;
            type = listener.type;
            protocol = listener.protocol;
            Connected = true;
            Io.SetNonblock(fd, 1);
        }

        public AddressFamily AddressFamily => family;
        public SocketType SocketType => type;
        public ProtocolType ProtocolType => protocol;
        public bool Blocking { get; set; } = true;

        public bool Connected
        {
            get => connected.On;
            private set => connected.On = value;
        }

        public bool IsBound => LocalEndPoint != null;

        /* ---- the life of the descriptor ---- */

        private void Enter()
        {
            using (new Gate(this))
            {
                if (closed.On)
                    throw new ObjectDisposedException("System.Net.Sockets.Socket");
                users++;
            }
        }

        private void Exit()
        {
            bool last;
            using (new Gate(this))
                last = --users == 0 && closed.On;
            if (last)
                Io.Close(fd);
        }

        public void Close() => Dispose();
        public void Close(int timeout) => Dispose();

        public void Dispose()
        {
            bool last;
            using (new Gate(this))
            {
                if (closed.On)
                    return;
                closed.On = true;
                Connected = false;
                last = users == 0;
            }
            if (last)
                Io.Close(fd);
        }

        protected virtual void Dispose(bool disposing) => Dispose();

        /* ---- waiting ---- */

        private bool IsReady(int events, int milliseconds)
        {
            MemPtr p = Memory.AllocData(8);
            Memory.Store(p, fd);
            Memory.Store(p + 4, events);
            long n = Io.Poll(p, 1, milliseconds);
            Memory.Free(p);
            return n != 0;
        }

        /// <summary>false: too late</summary>
        private bool Wait(int events, long end, CancellationToken token)
        {
            int pause = 1;
            while (true)
            {
                if (closed.On)
                    throw new SocketException((int)SocketError.OperationAborted);
                token.ThrowIfCancellationRequested();
                int left = Slice;
                if (end != -1)
                {
                    long ns = end - Clock.Now();
                    if (ns <= 0)
                        return IsReady(events, 0);
                    if (ns < Slice * 1000000L)
                        left = (int)(ns / 1000000) + 1;
                }
                if (Sync.Kind == ThreadKind.System)
                {
                    if (IsReady(events, left))
                        return true;
                    continue;
                }
                if (IsReady(events, 0))
                    return true;
                if (Sync.Kind == ThreadKind.None)
                {
                    if (!ThreadPool.TryRunOne() && IsReady(events, left < 10 ? left : 10))
                        return true;
                    continue;
                }
                Clock.Sleep(pause * 1000000L);
                if (pause < 5)
                    pause++;
            }
        }

        private static long End(int timeout) => timeout <= 0 ? -1 : Clock.End(timeout);

        /* An asynchronous call. With threads, one of the pool waits. Without, the call goes to the end of the queue after each try. */
        private async Task<T> Later<T>(Func<CancellationToken, Tried<T>> call, int events, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Enter();
            try
            {
                while (true)
                {
                    Tried<T> t = call(token);
                    if (t.Done)
                        return t.Value;
                    if (Sync.Kind != ThreadKind.None)
                    {
                        await Task.Run(() => PoolWait(events, token));
                        continue;
                    }
                    await Task.Yield();
                    while (!IsReady(events, ThreadPool.IsEmpty ? 5 : 0))
                    {
                        if (closed.On)
                            throw new SocketException((int)SocketError.OperationAborted);
                        token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
            }
            finally
            {
                Exit();
            }
        }

        private void PoolWait(int events, CancellationToken token)
        {
            ThreadPool.Waits(1);
            try
            {
                Wait(events, -1, token);
            }
            finally
            {
                ThreadPool.Waits(-1);
            }
        }

        private struct Tried<T>
        {
            internal bool Done;
            internal T Value;
        }

        private static Tried<T> Is<T>(T value) => new Tried<T> { Done = true, Value = value };

        /* ---- connecting ---- */

        private static IPEndPoint Address(EndPoint e, string name)
        {
            if (e == null)
                UrtRuntime.ArgumentNull(name);
            if (!(e is IPEndPoint ip))
                throw new ArgumentException("This kind of EndPoint is not supported here.", name);
            return ip;
        }

        private byte[] Native(IPEndPoint e)
        {
            var b = new byte[IPEndPoint.Size];
            if (family == AddressFamily.InterNetworkV6 && e.AddressFamily == AddressFamily.InterNetwork)
                e = new IPEndPoint(e.Address.MapToIPv6(), e.Port);
            else if (family != e.AddressFamily)
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);
            e.Store(b);
            return b;
        }

        public void Bind(EndPoint localEP)
        {
            byte[] a = Native(Address(localEP, "localEP"));
            Enter();
            try
            {
                Check(Calls.Bind(fd, Memory.DataOf(a)));
            }
            finally
            {
                Exit();
            }
        }

        public void Listen() => Listen(128);

        public void Listen(int backlog)
        {
            Enter();
            try
            {
                Check(Calls.Listen(fd, backlog));
                listening = true;
            }
            finally
            {
                Exit();
            }
        }

        private static long Check(long result)
        {
            if (result < 0)
                throw new SocketException(result);
            return result;
        }

        private Tried<Socket> TryAccept()
        {
            if (!listening)
                throw new InvalidOperationException("You must call the Listen method before performing this operation.");
            var a = new byte[IPEndPoint.Size];
            long r = Calls.Accept(fd, Memory.DataOf(a));
            return r == -Errno.EAGAIN || r == -Errno.ECONNABORTED ? default(Tried<Socket>) : Is(new Socket((int)Check(r), this, IPEndPoint.Load(a, 0)));
        }

        public Socket Accept()
        {
            Enter();
            try
            {
                while (true)
                {
                    Tried<Socket> t = TryAccept();
                    if (t.Done)
                        return t.Value;
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    Wait(In, -1, CancellationToken.None);
                }
            }
            finally
            {
                Exit();
            }
        }

        public Task<Socket> AcceptAsync() => AcceptAsync(CancellationToken.None);
        public Task<Socket> AcceptAsync(CancellationToken cancellationToken) => Later(t => TryAccept(), In, cancellationToken);

        /* The first call starts to connect, the next one asks for the result. */
        private Tried<bool> TryConnect(IPEndPoint to, ref bool started)
        {
            if (!started)
            {
                byte[] a = Native(to);
                long r = Calls.Connect(fd, Memory.DataOf(a));
                started = true;
                if (r == -Errno.EINPROGRESS || r == -Errno.EAGAIN || r == -Errno.EALREADY)
                    return default(Tried<bool>);
                Check(r);
            }
            else
            {
                Check(Calls.Getsockopt(fd, Posix.SOL_SOCKET, Posix.SO_ERROR, out int error));
                Check(-error);
            }
            remote = to;
            Connected = true;
            return Is(true);
        }

        public void Connect(EndPoint remoteEP)
        {
            if (remoteEP is DnsEndPoint name)
            {
                Connect(name.Host, name.Port);
                return;
            }
            IPEndPoint to = Address(remoteEP, "remoteEP");
            Enter();
            try
            {
                bool started = false;
                while (!TryConnect(to, ref started).Done)
                {
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    Wait(Out, -1, CancellationToken.None);
                }
            }
            finally
            {
                Exit();
            }
        }

        public void Connect(IPAddress address, int port) => Connect(new IPEndPoint(address, port));
        public void Connect(string host, int port) => Connect(Dns.GetHostAddresses(host), port);

        /// <summary>Tries one after the other. The system may refuse a socket that has failed once, so only TcpClient takes a new one for each.</summary>
        public void Connect(IPAddress[] addresses, int port)
        {
            Exception last = null;
            foreach (IPAddress a in addresses)
            {
                if (a.AddressFamily != family && family != AddressFamily.InterNetworkV6)
                    continue;
                try
                {
                    Connect(new IPEndPoint(a, port));
                    return;
                }
                catch (SocketException e)
                {
                    last = e;
                }
            }
            throw last ?? new SocketException((int)SocketError.HostNotFound);
        }

        public Task ConnectAsync(EndPoint remoteEP) => ConnectAsync(remoteEP, CancellationToken.None);
        public Task ConnectAsync(IPAddress address, int port) => ConnectAsync(new IPEndPoint(address, port), CancellationToken.None);
        public Task ConnectAsync(string host, int port) => ConnectAsync(new DnsEndPoint(host, port), CancellationToken.None);

        public async Task ConnectAsync(EndPoint remoteEP, CancellationToken cancellationToken)
        {
            if (remoteEP is DnsEndPoint name)
            {
                Exception last = new SocketException((int)SocketError.HostNotFound);
                foreach (IPAddress a in await Dns.GetHostAddressesAsync(name.Host))
                {
                    if (a.AddressFamily != family && family != AddressFamily.InterNetworkV6)
                        continue;
                    try
                    {
                        await ConnectAsync(new IPEndPoint(a, name.Port), cancellationToken);
                        return;
                    }
                    catch (SocketException e)
                    {
                        last = e;
                    }
                }
                throw last;
            }
            IPEndPoint to = Address(remoteEP, "remoteEP");
            bool started = false;
            await Later(t => TryConnect(to, ref started), Out, cancellationToken);
        }

        /* ---- data ---- */

        private static int Size(byte[] buffer) => buffer == null ? 0 : buffer.Length; /* CheckRange refuses null. */

        private static void CheckRange(byte[] buffer, int offset, int size)
        {
            if (buffer == null)
                UrtRuntime.ArgumentNull("buffer");
            if (offset < 0 || offset > buffer.Length)
                UrtRuntime.ArgumentOutOfRange("offset");
            if (size < 0 || size > buffer.Length - offset)
                UrtRuntime.ArgumentOutOfRange("size");
        }

        private Tried<int> TryReceive(byte[] buffer, int offset, int size, SocketFlags flags)
        {
            long r = Calls.Recv(fd, Memory.DataOf(buffer) + offset, size, (int)flags);
            return r == -Errno.EAGAIN ? default(Tried<int>) : Is((int)CheckData(r));
        }

        private Tried<int> TrySend(byte[] buffer, int offset, int size, SocketFlags flags)
        {
            long r = Calls.Send(fd, Memory.DataOf(buffer) + offset, size, (int)flags);
            return r == -Errno.EAGAIN ? default(Tried<int>) : Is((int)CheckData(r));
        }

        private long CheckData(long r)
        {
            if (r == -Errno.ECONNRESET || r == -Errno.EPIPE || r == -Errno.ECONNABORTED || r == -Errno.ETIMEDOUT)
                Connected = false;
            return Check(r);
        }

        public int Receive(byte[] buffer) => Receive(buffer, 0, Size(buffer), SocketFlags.None);
        public int Receive(byte[] buffer, SocketFlags socketFlags) => Receive(buffer, 0, Size(buffer), socketFlags);
        public int Receive(byte[] buffer, int size, SocketFlags socketFlags) => Receive(buffer, 0, size, socketFlags);

        public int Receive(byte[] buffer, int offset, int size, SocketFlags socketFlags)
        {
            CheckRange(buffer, offset, size);
            Enter();
            try
            {
                for (long end = End(receiveTimeout); ;)
                {
                    Tried<int> t = TryReceive(buffer, offset, size, socketFlags);
                    if (t.Done)
                        return t.Value;
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    if (!Wait(In, end, CancellationToken.None))
                        throw new SocketException((int)SocketError.TimedOut);
                }
            }
            finally
            {
                Exit();
            }
        }

        public int Send(byte[] buffer) => Send(buffer, 0, Size(buffer), SocketFlags.None);
        public int Send(byte[] buffer, SocketFlags socketFlags) => Send(buffer, 0, Size(buffer), socketFlags);
        public int Send(byte[] buffer, int size, SocketFlags socketFlags) => Send(buffer, 0, size, socketFlags);

        /// <summary>In blocking mode, all of it</summary>
        public int Send(byte[] buffer, int offset, int size, SocketFlags socketFlags)
        {
            CheckRange(buffer, offset, size);
            Enter();
            try
            {
                int sent = 0;
                for (long end = End(sendTimeout); ;)
                {
                    Tried<int> t = TrySend(buffer, offset + sent, size - sent, socketFlags);
                    sent += t.Value;
                    if (t.Done && (sent == size || !Blocking))
                        return sent;
                    if (t.Done)
                        continue;
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    if (!Wait(Out, end, CancellationToken.None))
                        throw new SocketException((int)SocketError.TimedOut);
                }
            }
            finally
            {
                Exit();
            }
        }

        public Task<int> ReceiveAsync(byte[] buffer) => ReceiveAsync(buffer, 0, Size(buffer), SocketFlags.None, CancellationToken.None);
        public Task<int> ReceiveAsync(byte[] buffer, SocketFlags socketFlags) => ReceiveAsync(buffer, 0, Size(buffer), socketFlags, CancellationToken.None);
        public Task<int> ReceiveAsync(ArraySegment<byte> buffer, SocketFlags socketFlags) => ReceiveAsync(buffer.Array, buffer.Offset, buffer.Count, socketFlags, CancellationToken.None);

        internal Task<int> ReceiveAsync(byte[] buffer, int offset, int size, SocketFlags flags, CancellationToken token)
        {
            CheckRange(buffer, offset, size);
            return Later(t => TryReceive(buffer, offset, size, flags), In, token);
        }

        public Task<int> SendAsync(byte[] buffer) => SendAsync(buffer, 0, Size(buffer), SocketFlags.None, CancellationToken.None);
        public Task<int> SendAsync(byte[] buffer, SocketFlags socketFlags) => SendAsync(buffer, 0, Size(buffer), socketFlags, CancellationToken.None);
        public Task<int> SendAsync(ArraySegment<byte> buffer, SocketFlags socketFlags) => SendAsync(buffer.Array, buffer.Offset, buffer.Count, socketFlags, CancellationToken.None);

        internal async Task<int> SendAsync(byte[] buffer, int offset, int size, SocketFlags flags, CancellationToken token)
        {
            CheckRange(buffer, offset, size);
            int sent = 0;
            do
                sent += await Later(t => TrySend(buffer, offset + sent, size - sent, flags), Out, token);
            while (sent < size && type == SocketType.Stream);
            return sent;
        }

        /* ---- datagrams ---- */

        private Tried<int> TryReceiveFrom(byte[] buffer, int offset, int size, SocketFlags flags, ref EndPoint from)
        {
            var a = new byte[IPEndPoint.Size];
            long r = Calls.Recvfrom(fd, Memory.DataOf(buffer) + offset, size, (int)flags, Memory.DataOf(a));
            if (r == -Errno.EAGAIN)
                return default(Tried<int>);
            Check(r);
            from = IPEndPoint.Load(a, 0);
            return Is((int)r);
        }

        public int ReceiveFrom(byte[] buffer, ref EndPoint remoteEP) => ReceiveFrom(buffer, 0, Size(buffer), SocketFlags.None, ref remoteEP);

        public int ReceiveFrom(byte[] buffer, int offset, int size, SocketFlags socketFlags, ref EndPoint remoteEP)
        {
            CheckRange(buffer, offset, size);
            Enter();
            try
            {
                for (long end = End(receiveTimeout); ;)
                {
                    Tried<int> t = TryReceiveFrom(buffer, offset, size, socketFlags, ref remoteEP);
                    if (t.Done)
                        return t.Value;
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    if (!Wait(In, end, CancellationToken.None))
                        throw new SocketException((int)SocketError.TimedOut);
                }
            }
            finally
            {
                Exit();
            }
        }

        private Tried<SocketReceiveFromResult> TryReceiveFrom(ArraySegment<byte> buffer, SocketFlags flags, EndPoint from)
        {
            Tried<int> t = TryReceiveFrom(buffer.Array, buffer.Offset, buffer.Count, flags, ref from);
            return t.Done ? Is(new SocketReceiveFromResult { ReceivedBytes = t.Value, RemoteEndPoint = from }) : default(Tried<SocketReceiveFromResult>);
        }

        public Task<SocketReceiveFromResult> ReceiveFromAsync(ArraySegment<byte> buffer, SocketFlags socketFlags, EndPoint remoteEndPoint) =>
            Later(t => TryReceiveFrom(buffer, socketFlags, remoteEndPoint), In, CancellationToken.None);

        private Tried<int> TrySendTo(byte[] buffer, int offset, int size, SocketFlags flags, byte[] to)
        {
            long r = Calls.Sendto(fd, Memory.DataOf(buffer) + offset, size, (int)flags, Memory.DataOf(to));
            return r == -Errno.EAGAIN ? default(Tried<int>) : Is((int)Check(r));
        }

        public int SendTo(byte[] buffer, EndPoint remoteEP) => SendTo(buffer, 0, Size(buffer), SocketFlags.None, remoteEP);

        public int SendTo(byte[] buffer, int offset, int size, SocketFlags socketFlags, EndPoint remoteEP)
        {
            CheckRange(buffer, offset, size);
            byte[] to = Native(Address(remoteEP, "remoteEP"));
            Enter();
            try
            {
                while (true)
                {
                    Tried<int> t = TrySendTo(buffer, offset, size, socketFlags, to);
                    if (t.Done)
                        return t.Value;
                    if (!Blocking)
                        throw new SocketException((int)SocketError.WouldBlock);
                    Wait(Out, -1, CancellationToken.None);
                }
            }
            finally
            {
                Exit();
            }
        }

        public Task<int> SendToAsync(ArraySegment<byte> buffer, SocketFlags socketFlags, EndPoint remoteEP)
        {
            byte[] to = Native(Address(remoteEP, "remoteEP"));
            return Later(t => TrySendTo(buffer.Array, buffer.Offset, buffer.Count, socketFlags, to), Out, CancellationToken.None);
        }

        /* ---- state and options ---- */

        /// <summary>-1 waits for ever</summary>
        public bool Poll(int microSeconds, SelectMode mode)
        {
            Enter();
            try
            {
                if (mode == SelectMode.SelectError)
                    return false;
                return Wait(mode == SelectMode.SelectRead ? In : Out, microSeconds < 0 ? -1 : Clock.Now() + microSeconds * 1000L, CancellationToken.None);
            }
            finally
            {
                Exit();
            }
        }

        public void Shutdown(SocketShutdown how)
        {
            Enter();
            try
            {
                Check(Calls.Shutdown(fd, (int)how));
                if (how == SocketShutdown.Both)
                    Connected = false;
            }
            finally
            {
                Exit();
            }
        }

        public void Disconnect(bool reuseSocket)
        {
            if (reuseSocket)
                throw new NotSupportedException("A socket cannot be used again.");
            Shutdown(SocketShutdown.Both);
        }

        public EndPoint LocalEndPoint
        {
            get
            {
                Enter();
                try
                {
                    var a = new byte[IPEndPoint.Size];
                    if (Calls.Getsockname(fd, Memory.DataOf(a)) < 0)
                        return null;
                    IPEndPoint e = IPEndPoint.Load(a, 0);
                    return e.Port == 0 ? null : e;
                }
                finally
                {
                    Exit();
                }
            }
        }

        public EndPoint RemoteEndPoint
        {
            get
            {
                Enter();
                Exit();
                return remote;
            }
        }

        public int Available
        {
            get
            {
                if (type == SocketType.Dgram && !Poll(0, SelectMode.SelectRead))
                    return 0;
                Enter();
                var b = new byte[65536];
                try
                {
                    long r = Calls.Recv(fd, Memory.DataOf(b), b.Length, Posix.MSG_PEEK);
                    return r == -Errno.EAGAIN ? 0 : (int)Check(r);
                }
                finally
                {
                    Exit();
                }
            }
        }

        private int Option(int level, int name)
        {
            Enter();
            try
            {
                Check(Calls.Getsockopt(fd, level, name, out int value));
                return value;
            }
            finally
            {
                Exit();
            }
        }

        private void Option(int level, int name, int value)
        {
            Enter();
            try
            {
                Check(Calls.Setsockopt(fd, level, name, value));
            }
            finally
            {
                Exit();
            }
        }

        public bool NoDelay
        {
            get => Option(Posix.IPPROTO_TCP, Posix.TCP_NODELAY) != 0;
            set => Option(Posix.IPPROTO_TCP, Posix.TCP_NODELAY, value ? 1 : 0);
        }

        /// <summary>For an IPv6 socket: also IPv4 addresses</summary>
        public bool DualMode
        {
            get => family == AddressFamily.InterNetworkV6 && Option(Posix.IPPROTO_IPV6, Posix.IPV6_V6ONLY) == 0;
            set => Option(Posix.IPPROTO_IPV6, Posix.IPV6_V6ONLY, value ? 0 : 1);
        }

        public bool EnableBroadcast
        {
            get => Option(Posix.SOL_SOCKET, Posix.SO_BROADCAST) != 0;
            set => Option(Posix.SOL_SOCKET, Posix.SO_BROADCAST, value ? 1 : 0);
        }

        public int ReceiveBufferSize
        {
            get => Option(Posix.SOL_SOCKET, Posix.SO_RCVBUF);
            set => Option(Posix.SOL_SOCKET, Posix.SO_RCVBUF, value);
        }

        public int SendBufferSize
        {
            get => Option(Posix.SOL_SOCKET, Posix.SO_SNDBUF);
            set => Option(Posix.SOL_SOCKET, Posix.SO_SNDBUF, value);
        }

        /// <summary>In milliseconds, for the methods that are not asynchronous. 0: no limit</summary>
        public int ReceiveTimeout
        {
            get => receiveTimeout;
            set
            {
                if (value < -1)
                    UrtRuntime.ArgumentOutOfRange("value");
                receiveTimeout = value < 0 ? 0 : value;
            }
        }

        public int SendTimeout
        {
            get => sendTimeout;
            set
            {
                if (value < -1)
                    UrtRuntime.ArgumentOutOfRange("value");
                sendTimeout = value < 0 ? 0 : value;
            }
        }

        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, bool optionValue) => SetSocketOption(optionLevel, optionName, optionValue ? 1 : 0);

        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, int optionValue)
        {
            if (optionLevel == SocketOptionLevel.Tcp && optionName == SocketOptionName.NoDelay)
                NoDelay = optionValue != 0;
            else if (optionLevel == SocketOptionLevel.IPv6 && optionName == SocketOptionName.IPv6Only)
                DualMode = optionValue == 0;
            else if (optionLevel != SocketOptionLevel.Socket)
                throw new SocketException((int)SocketError.ProtocolOption);
            else if (optionName == SocketOptionName.ReceiveTimeout)
                ReceiveTimeout = optionValue;
            else if (optionName == SocketOptionName.SendTimeout)
                SendTimeout = optionValue;
            else
                Option(Posix.SOL_SOCKET, Number(optionName), optionValue);
        }

        public object GetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName)
        {
            if (optionLevel == SocketOptionLevel.Tcp && optionName == SocketOptionName.NoDelay)
                return NoDelay ? 1 : 0;
            if (optionLevel == SocketOptionLevel.IPv6 && optionName == SocketOptionName.IPv6Only)
                return DualMode ? 0 : 1;
            if (optionLevel != SocketOptionLevel.Socket)
                throw new SocketException((int)SocketError.ProtocolOption);
            return optionName == SocketOptionName.ReceiveTimeout ? receiveTimeout : optionName == SocketOptionName.SendTimeout ? sendTimeout : Option(Posix.SOL_SOCKET, Number(optionName));
        }

        private static int Number(SocketOptionName name)
        {
            switch (name)
            {
                case SocketOptionName.ReuseAddress: return Posix.SO_REUSEADDR;
                case SocketOptionName.KeepAlive: return Posix.SO_KEEPALIVE;
                case SocketOptionName.Broadcast: return Posix.SO_BROADCAST;
                case SocketOptionName.SendBuffer: return Posix.SO_SNDBUF;
                case SocketOptionName.ReceiveBuffer: return Posix.SO_RCVBUF;
                case SocketOptionName.Error: return Posix.SO_ERROR;
                default: throw new SocketException((int)SocketError.ProtocolOption);
            }
        }
    }
}
