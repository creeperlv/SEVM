using System.Text;
using System.Threading.Tasks;
using sevmciltcore;
using Sevm.Net.Standard.Posix;
using System.Net.Sockets;

namespace System.Net
{
    public class IPAddress
    {
        public static readonly IPAddress Any = new IPAddress(new byte[4]);
        public static readonly IPAddress Loopback = new IPAddress(new byte[] { 127, 0, 0, 1 });
        public static readonly IPAddress Broadcast = new IPAddress(new byte[] { 255, 255, 255, 255 });
        public static readonly IPAddress None = Broadcast;
        public static readonly IPAddress IPv6Any = new IPAddress(new byte[16]);
        public static readonly IPAddress IPv6Loopback = new IPAddress(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        public static readonly IPAddress IPv6None = IPv6Any;

        private readonly byte[] bytes;
        private long scope;

        public IPAddress(byte[] address) : this(address, 0) { }

        public IPAddress(byte[] address, long scopeid)
        {
            if (address == null)
                UrtRuntime.ArgumentNull("address");
            if (address.Length != 4 && address.Length != 16)
                throw new ArgumentException("An invalid IP address was specified.", "address");
            bytes = (byte[])address.Clone();
            scope = scopeid;
        }

        /// <summary>The first byte of the address is the lowest one of the number.</summary>
        public IPAddress(long newAddress)
        {
            if ((ulong)newAddress > 0xFFFFFFFF)
                UrtRuntime.ArgumentOutOfRange("newAddress");
            bytes = new[] { (byte)newAddress, (byte)(newAddress >> 8), (byte)(newAddress >> 16), (byte)(newAddress >> 24) };
        }

        public AddressFamily AddressFamily => bytes.Length == 4 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6;
        public byte[] GetAddressBytes() => (byte[])bytes.Clone();
        internal byte At(int i) => bytes[i];

        public long ScopeId
        {
            get => scope;
            set => scope = value;
        }

        private bool StartsWithZeros(int count)
        {
            for (int i = 0; i < count; i++)
                if (bytes[i] != 0)
                    return false;
            return true;
        }

        public bool IsIPv4MappedToIPv6 => bytes.Length == 16 && StartsWithZeros(10) && bytes[10] == 0xFF && bytes[11] == 0xFF;
        public bool IsIPv6LinkLocal => bytes.Length == 16 && bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80;
        public bool IsIPv6Multicast => bytes.Length == 16 && bytes[0] == 0xFF;
        public static bool IsLoopback(IPAddress address) => address.bytes.Length == 4 ? address.bytes[0] == 127 : address.Equals(IPv6Loopback) || (address.IsIPv4MappedToIPv6 && address.bytes[12] == 127);

        public IPAddress MapToIPv6()
        {
            if (bytes.Length == 16)
                return this;
            var b = new byte[16];
            b[10] = b[11] = 0xFF;
            Array.Copy(bytes, 0, b, 12, 4);
            return new IPAddress(b);
        }

        public IPAddress MapToIPv4() => bytes.Length == 4 ? this : new IPAddress(new[] { bytes[12], bytes[13], bytes[14], bytes[15] });

        public static short HostToNetworkOrder(short host) => (short)((host & 0xFF) << 8 | (host >> 8 & 0xFF));
        public static short NetworkToHostOrder(short network) => HostToNetworkOrder(network);
        public static int HostToNetworkOrder(int host) => (int)((uint)host << 24 | ((uint)host & 0xFF00) << 8 | ((uint)host >> 8 & 0xFF00) | (uint)host >> 24);
        public static int NetworkToHostOrder(int network) => HostToNetworkOrder(network);
        public static long HostToNetworkOrder(long host) => (long)(uint)HostToNetworkOrder((int)host) << 32 | (uint)HostToNetworkOrder((int)(host >> 32));
        public static long NetworkToHostOrder(long network) => HostToNetworkOrder(network);

        /* ---- text ---- */

        private static string FourText(byte[] b, int at) => b[at] + "." + b[at + 1] + "." + b[at + 2] + "." + b[at + 3];

        public override string ToString()
        {
            if (bytes.Length == 4)
                return FourText(bytes, 0);
            /* The longest row of two or more zeros becomes `::`. */
            int best = -1, length = 1;
            for (int i = 0, n; i < 8; i += n + 1)
            {
                for (n = 0; i + n < 8 && Word(i + n) == 0;)
                    n++;
                if (n > length)
                {
                    best = i;
                    length = n;
                }
            }
            bool mixed = StartsWithZeros(8) && Word(6) != 0 && ((Word(4) == 0 && (Word(5) == 0 || Word(5) == 0xFFFF)) || (Word(4) == 0xFFFF && Word(5) == 0));
            var b = new StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                if (i == best)
                {
                    b.Append("::");
                    i += length - 1;
                    continue;
                }
                if (i != 0 && i != best + length)
                    b.Append(':');
                if (mixed && i == 6)
                {
                    b.Append(FourText(bytes, 12));
                    break;
                }
                b.Append(Word(i).ToString("x"));
            }
            if (scope != 0)
                b.Append('%').Append(scope);
            return b.ToString();
        }

        private int Word(int i) => bytes[i * 2] << 8 | bytes[i * 2 + 1];

        public static IPAddress Parse(string ipString)
        {
            if (ipString == null)
                UrtRuntime.ArgumentNull("ipString");
            if (!TryParse(ipString, out IPAddress result))
                throw new FormatException("An invalid IP address was specified.");
            return result;
        }

        public static bool TryParse(string ipString, out IPAddress address)
        {
            address = null;
            if (ipString == null)
                return false;
            if (ipString.IndexOf(':') < 0)
            {
                if (!Four(ipString, 0, ipString.Length, false, out uint four))
                    return false;
                address = new IPAddress(new[] { (byte)(four >> 24), (byte)(four >> 16), (byte)(four >> 8), (byte)four });
                return true;
            }
            address = Six(ipString);
            return address != null;
        }

        /* Numbers can be decimal, octal (`010`) or hexadecimal (`0x10`), and the last one can stand for several bytes. */
        private static bool Four(string s, int at, int end, bool strict, out uint result)
        {
            result = 0;
            for (int part = 0; part < 4; part++)
            {
                int radix = 10, start = at;
                if (!strict && at + 1 < end && s[at] == '0')
                {
                    radix = (s[at + 1] | 32) == 'x' ? 16 : s[at + 1] == '.' ? 10 : 8;
                    if (radix == 16)
                        start = at += 2;
                }
                ulong n = 0;
                for (; at < end && s[at] != '.'; at++)
                {
                    int c = s[at] | 32, d = s[at] >= '0' && s[at] <= '9' ? s[at] - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : 99;
                    if (d >= radix)
                        return false;
                    n = n * (uint)radix + (uint)d;
                    if (n > 0xFFFFFFFF)
                        return false;
                }
                if (at == start || (strict && at - start > 1 && s[start] == '0'))
                    return false;
                if (at == end)
                {
                    if ((strict && part != 3) || n > 0xFFFFFFFFul >> 8 * part)
                        return false;
                    result |= (uint)n;
                    return true;
                }
                if (n > 255 || part == 3)
                    return false;
                result |= (uint)n << 24 - 8 * part;
                at++;
            }
            return false;
        }

        private static IPAddress Six(string s)
        {
            int at = 0, end = s.Length, words = 0, gap = -1;
            long scope = 0;
            if (s[0] == '[')
            {
                at = 1;
                end = s.IndexOf(']');
                if (end < 0 || (end != s.Length - 1 && s[end + 1] != ':'))
                    return null;
            }
            int percent = s.IndexOf('%');
            if (percent >= 0 && percent < end)
            {
                if (!Int64.TryParse(s.Substring(percent + 1, end - percent - 1), out scope) || scope < 0)
                    return null;
                end = percent;
            }
            var b = new byte[16];
            if (end - at < 2 || (s[at] == ':' && s[at + 1] != ':'))
                return null;
            while (at < end)
            {
                if (s[at] == ':')
                {
                    /* at a separator */
                    if (at + 1 < end && s[at + 1] == ':')
                    {
                        if (gap >= 0)
                            return null;
                        gap = words;
                        at += 2;
                        continue;
                    }
                    if (++at == end || s[at] == ':')
                        return null;
                }
                int start = at, n = 0;
                while (at < end && s[at] != ':' && s[at] != '.')
                {
                    int c = s[at] | 32, d = s[at] >= '0' && s[at] <= '9' ? s[at] - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                    if (d < 0)
                        return null;
                    n = n << 4 | d;
                    at++;
                }
                if (at < end && s[at] == '.')
                {
                    if (words > 6 || !Four(s, start, end, true, out uint four))
                        return null;
                    b[words * 2] = (byte)(four >> 24);
                    b[words * 2 + 1] = (byte)(four >> 16);
                    b[words * 2 + 2] = (byte)(four >> 8);
                    b[words * 2 + 3] = (byte)four;
                    words += 2;
                    break;
                }
                if (at == start || at - start > 4 || words == 8)
                    return null;
                b[words * 2] = (byte)(n >> 8);
                b[words * 2 + 1] = (byte)n;
                words++;
            }
            if (gap < 0 ? words != 8 : words > 7)
                return null;
            if (gap >= 0)
            {
                int move = 8 - words;
                for (int i = words * 2 - 1; i >= gap * 2; i--)
                {
                    b[i + move * 2] = b[i];
                    b[i] = 0;
                }
            }
            return new IPAddress(b, scope);
        }

        public override bool Equals(object comparand)
        {
            if (!(comparand is IPAddress other) || other.bytes.Length != bytes.Length || other.scope != scope)
                return false;
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] != other.bytes[i])
                    return false;
            return true;
        }

        public override int GetHashCode()
        {
            int hash = (int)scope;
            for (int i = 0; i < bytes.Length; i++)
                hash = hash * 31 + bytes[i];
            return hash;
        }
    }

    public abstract class EndPoint
    {
        public virtual AddressFamily AddressFamily => AddressFamily.Unspecified;
    }

    public class IPEndPoint : EndPoint
    {
        public const int MinPort = 0, MaxPort = 65535;
        private IPAddress address;
        private int port;

        public IPEndPoint(IPAddress address, int port)
        {
            if (address == null)
                UrtRuntime.ArgumentNull("address");
            Check(port);
            this.address = address;
            this.port = port;
        }

        public IPEndPoint(long address, int port) : this(new IPAddress(address), port) { }

        internal static void Check(int port)
        {
            if ((uint)port > MaxPort)
                UrtRuntime.ArgumentOutOfRange("port");
        }

        public override AddressFamily AddressFamily => address.AddressFamily;

        public IPAddress Address
        {
            get => address;
            set => address = value;
        }

        public int Port
        {
            get => port;
            set
            {
                Check(value);
                port = value;
            }
        }

        public static IPEndPoint Parse(string s)
        {
            if (s == null)
                UrtRuntime.ArgumentNull("s");
            if (!TryParse(s, out IPEndPoint result))
                throw new FormatException("An invalid IPEndPoint was specified.");
            return result;
        }

        public static bool TryParse(string s, out IPEndPoint result)
        {
            result = null;
            if (s == null)
                return false;
            int colon = s.LastIndexOf(':'), port = 0;
            string host = s;
            if (colon > 0 && (s[colon - 1] == ']' || s.IndexOf(':') == colon))
            {
                host = s.Substring(0, colon);
                if (!Int32.TryParse(s.Substring(colon + 1), Globalization.NumberStyles.None, null, out port) || port > MaxPort)
                    return false;
            }
            if (!IPAddress.TryParse(host, out IPAddress address))
                return false;
            result = new IPEndPoint(address, port);
            return true;
        }

        public override string ToString() => (address.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + address + "]" : address.ToString()) + ":" + port;
        public override bool Equals(object comparand) => comparand is IPEndPoint other && other.address.Equals(address) && other.port == port;
        public override int GetHashCode() => address.GetHashCode() ^ port;

        /* ---- `sockaddr` of the runtime: 32 bytes ---- */

        internal const int Size = 32;

        internal void Store(byte[] to)
        {
            Array.Clear(to, 0, Size);
            bool six = address.AddressFamily == AddressFamily.InterNetworkV6;
            to[0] = six ? (byte)Sevm.Net.Standard.Posix.Sockets.AF_INET6 : (byte)Sevm.Net.Standard.Posix.Sockets.AF_INET;
            to[2] = (byte)port;
            to[3] = (byte)(port >> 8);
            for (int i = 0; i < (six ? 16 : 4); i++)
                to[8 + i] = address.At(i);
            for (int i = 0; i < 4; i++)
                to[24 + i] = (byte)(address.ScopeId >> 8 * i);
        }

        internal static IPEndPoint Load(byte[] from, int at)
        {
            var b = new byte[from[at] == Sevm.Net.Standard.Posix.Sockets.AF_INET6 ? 16 : 4];
            Array.Copy(from, at + 8, b, 0, b.Length);
            long scope = b.Length == 4 ? 0 : (uint)(from[at + 24] | from[at + 25] << 8 | from[at + 26] << 16 | from[at + 27] << 24);
            return new IPEndPoint(new IPAddress(b, scope), from[at + 2] | from[at + 3] << 8);
        }
    }

    public class DnsEndPoint : EndPoint
    {
        public DnsEndPoint(string host, int port) : this(host, port, AddressFamily.Unspecified) { }

        public DnsEndPoint(string host, int port, AddressFamily addressFamily)
        {
            if (host == null)
                UrtRuntime.ArgumentNull("host");
            if (host.Length == 0)
                throw new ArgumentException("The value cannot be an empty string.", "host");
            IPEndPoint.Check(port);
            Host = host;
            Port = port;
            AddressFamily = addressFamily;
        }

        public string Host { get; }
        public int Port { get; }
        public override AddressFamily AddressFamily { get; }
        public override string ToString() => AddressFamily + "/" + Host + ":" + Port;
    }

    public class IPHostEntry
    {
        public string HostName { get; set; }
        public string[] Aliases { get; set; }
        public IPAddress[] AddressList { get; set; }
    }

    /// <summary>Names of computers. The host looks them up.</summary>
    public static class Dns
    {
        public static string GetHostName()
        {
            var b = new byte[256];
            long n = Sevm.Net.Standard.Posix.Net.Gethostname(Memory.DataOf(b), b.Length);
            if (n < 0)
                throw new SocketException(n);
            return Encoding.UTF8.GetString(b, 0, (int)n);
        }

        public static IPAddress[] GetHostAddresses(string hostNameOrAddress) => GetHostAddresses(hostNameOrAddress, AddressFamily.Unspecified);

        public static IPAddress[] GetHostAddresses(string hostNameOrAddress, AddressFamily family)
        {
            if (hostNameOrAddress == null)
                UrtRuntime.ArgumentNull("hostNameOrAddress");
            if (IPAddress.TryParse(hostNameOrAddress, out IPAddress address))
                return new[] { address };
            if (hostNameOrAddress.Length == 0)
                hostNameOrAddress = GetHostName();
            int wanted = family == AddressFamily.InterNetwork ? Sevm.Net.Standard.Posix.Sockets.AF_INET : family == AddressFamily.InterNetworkV6 ? Sevm.Net.Standard.Posix.Sockets.AF_INET6 : 0;
            for (int count = 16; ; count *= 2)
            {
                var b = new byte[count * IPEndPoint.Size];
                long n = Sevm.Net.Standard.Posix.Net.Resolve(hostNameOrAddress, 0, wanted, Sevm.Net.Standard.Posix.Sockets.SOCK_STREAM, Memory.DataOf(b), count);
                if (n < 0)
                    throw n == -Errno.ENOENT ? new SocketException((int)SocketError.HostNotFound) : new SocketException(n);
                if (n > count)
                    continue;
                var result = new IPAddress[n];
                for (int i = 0; i < n; i++)
                    result[i] = IPEndPoint.Load(b, i * IPEndPoint.Size).Address;
                return result;
            }
        }

        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress) => Task.Run(() => GetHostAddresses(hostNameOrAddress));
        public static IPHostEntry GetHostEntry(string hostNameOrAddress) => new IPHostEntry { HostName = hostNameOrAddress.Length == 0 ? GetHostName() : hostNameOrAddress, Aliases = new string[0], AddressList = GetHostAddresses(hostNameOrAddress) };
        public static Task<IPHostEntry> GetHostEntryAsync(string hostNameOrAddress) => Task.Run(() => GetHostEntry(hostNameOrAddress));
    }
}
