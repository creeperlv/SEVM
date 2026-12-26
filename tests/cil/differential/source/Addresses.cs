using System;
using System.Net;

namespace NetworkTests
{
    /* Uri, IPAddress and their relatives, without a network */
    public static class Addresses
    {
        private static string Try(Action a)
        {
            try
            {
                a();
                return "no exception";
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidOperationException)
            {
                return (e is UriFormatException ? "Uri: " : e is FormatException ? "Format: " : e is InvalidOperationException ? "Invalid: " : "Argument: ") + e.Message;
            }
        }

        public static void Run()
        {
            Parts();
            Relative();
            Escapes();
            Builder();
            Numbers();
        }

        private static readonly string[] all =
        {
            "http://example.com", "HTTP://User:Pa%20ss@Example.COM:80/a/./b/../c?q=a b&x=%41#fr ag", "https://example.com:8443/%7euser/%2f%2F%zz/é/ü?é=1",
            "http://a.b/c%20d/{x}|\\y\"<>^`", "http://[::1]:5000/x", "http://[2001:DB8::0:1]/", "file:///C:/Temp/a b.txt", "file:///etc/passwd",
            "rel/path?x#y", "", "urn:isbn:123", "ftp://ftp.x.org/a", "http://x", "http://x?y", "http://x#z", "http://", "http:///a",
            "http://x:99999/", "http://x:/", "http://x:0/a", "  http://x/ ", "http://bücher.de/", "http://ä.ö.example/",
            "http://1.2.3/", "http://127.1/a", "http://a_b/", "http://a b/", "ws://x/y", "wss://x:443/y", "custom://Host/Path/../q", "http://x/a//b/", "http://x/a/../../b",
            "http://x/%e9", "http://x/a?b?c/../d", "http://x/a#b#c", "http://x./", "http://-x/", "http://x/a%2e%2e/b", "http://user@x/", "http://@x/",
            "data:text/plain,hi", "1http://x", "a+b.c-d://h/", "http://X/a'()*!$,;:@&=+~-._", "tel:+1-234", "news:a.b", "x:", "http://localhost/%",
            "http://x/%F0%9F%98%80?%F0%9F%98%80", "http://x/😀", "http://a.-b/", "http://a..b/", "http://x/a/.", "http://x/a/..", "http://x/..a/.b"
        };

        private static void Parts()
        {
            foreach (string s in all)
            {
                Uri u;
                if (!Uri.TryCreate(s, UriKind.RelativeOrAbsolute, out u))
                {
                    Show.Line("uri", s + " fails");
                    continue;
                }
                if (!u.IsAbsoluteUri)
                {
                    Show.Line("uri", u + " is relative, " + u.OriginalString + Try(() => { string x = u.Host; }));
                    continue;
                }
                Show.Line("uri", u.AbsoluteUri + " " + u + " " + u.Scheme + " host " + u.Host + " " + u.DnsSafeHost + " " + u.IdnHost + " " + u.Port + u.IsDefaultPort + " " + u.Authority);
                Show.Line("uri2", u.UserInfo + " path " + u.AbsolutePath + " " + u.LocalPath + " " + u.Query + " " + u.Fragment + " " + u.PathAndQuery + " " + String.Join(",", u.Segments)
                    + " " + (int)u.HostNameType + u.IsFile + u.IsLoopback + u.IsUnc);
            }
            foreach (string s in new[] { "http://x:99999/", "http://", "", "http://a b/", "rel" })
                Show.Line("bad", Try(() => new Uri(s)));
            Show.Line("null", Try(() => new Uri((string)null)));
        }

        private static void Relative()
        {
            var b = new Uri("http://a/b/c/d;p?q");
            foreach (string r in "gg:h g ./g g/ /g //g ?y g?y #s g#s g?y#s ;x g;x . ./ .. ../ ../g ../.. ../../ ../../g ../../../g /./g /../g g. .g ./../g ./g/. g/./h g/../h g;x=1/./y g?y/./x http:g".Split(' '))
                Show.Line("relative", r + " " + new Uri(b, r));
            Show.Line("relative", new Uri(b, "") + " " + new Uri(b, " g h "));
            foreach (string s in new[] { "http://a/b/x/y?z", "http://b/", "http://a/b/c/", "http://a/b/c/d;p?q", "http://a/b/c/d;p", "http://a/#x", "http://a/b/c/e/f" })
                Show.Line("make", b.MakeRelativeUri(new Uri(s)) + " " + b.IsBaseOf(new Uri(s)));
            Show.Line("make", new Uri("http://a/b/c/").MakeRelativeUri(new Uri("http://a/b/c/")).ToString());
            Show.Line("equal", (new Uri("http://A/b#x") == new Uri("http://a/b#y")).ToString() + (new Uri("http://a/B") == new Uri("http://a/b")) + new Uri("http://a/").Equals("http://a") + (new Uri("a", UriKind.Relative) == null));
            foreach (UriPartial p in new[] { UriPartial.Scheme, UriPartial.Authority, UriPartial.Path, UriPartial.Query })
                Show.Line("left", new Uri("http://u@a:8/b?c#d").GetLeftPart(p));
        }

        private static void Escapes()
        {
            Show.Line("escape", Uri.EscapeDataString("a b/é😀-_.~!*'()+%&="));
            Show.Line("unescape", Uri.UnescapeDataString("a%20b%2F%C3%A9%zz%4+%f0%9f%98%80%80x%"));
            Show.Line("schemes", Uri.CheckSchemeName("a+1").ToString() + Uri.CheckSchemeName("1a") + Uri.CheckSchemeName("") + Uri.CheckSchemeName("a b"));
            foreach (string s in new[] { "a.b", "1.2.3.4", "::1", "a b", "", "a-b", "a-", "[::1]", "a_b", "a." })
                Show.Line("name", s + " " + (int)Uri.CheckHostName(s));
            foreach (string s in new[] { "http://x/a b", "http://x/a", "http://x/%20", "a/b", "http://x/%zz", "http://x/a|b" })
                Show.Line("formed", s + " " + Uri.IsWellFormedUriString(s, UriKind.Absolute) + Uri.IsWellFormedUriString(s, UriKind.RelativeOrAbsolute));
            Show.Line("hex", Uri.HexEscape(' ') + Uri.HexEscape('z'));
        }

        private static void Builder()
        {
            var b = new UriBuilder("http://x/a") { Port = 81, Query = "q=1", Fragment = "f", Path = "z y" };
            Show.Line("builder", b.Uri + " " + b);
            Show.Line("builder", new UriBuilder("https", "h").Uri + " " + new UriBuilder("x.org").Uri + " " + new UriBuilder("http", "h", 80, "p") + " " + new UriBuilder());
            b = new UriBuilder(new Uri("http://me:secret@h:8/p?q#f")) { Query = "?a=b", Host = "::1" };
            Show.Line("builder", b.UserName + " " + b.Password + " " + b + " " + b.Host + Try(() => b.Port = 70000).Substring(0, 9));
            b.Port = -1;
            b.Password = "";
            b.Scheme = "HTTPS";
            Show.Line("builder", b.ToString());
        }

        private static void Numbers()
        {
            foreach (string s in new[] { "1.2.3.4", "1.2.3", "0x7f.1", "010.1.1.1", "1.2.3.4.5", "256.1.1.1", "1.2.3.", "4294967295", "4294967296", "::", "::1", "1::", "1:2:3:4:5:6:7:8", "1:2:3:4:5:6:7::",
                "2001:db8:0:0:1:0:0:1", "::ffff:1.2.3.4", "::1.2.3.4", "fe80::1%3", "1:2", ":::", "[::1]", "[::1]:80", "::g", "1:0:0:2:0:0:0:3", "0:0:1::", "", " 1.2.3.4", "12345::", "::0001:0A0b" })
            {
                IPAddress a;
                if (IPAddress.TryParse(s, out a))
                    Show.Line("ip", s + " " + a + " " + (int)a.AddressFamily + IPAddress.IsLoopback(a) + a.IsIPv4MappedToIPv6 + a.IsIPv6LinkLocal + a.GetAddressBytes().Length);
                else
                    Show.Line("ip", s + " fails");
            }
            Show.Line("ip", Try(() => IPAddress.Parse("x")) + IPAddress.Any + IPAddress.Broadcast + IPAddress.IPv6Loopback + IPAddress.IPv6Any + IPAddress.Loopback.Equals(IPAddress.Parse("127.0.0.1")));
            Show.Line("map", IPAddress.Loopback.MapToIPv6() + " " + IPAddress.Parse("::ffff:9.8.7.6").MapToIPv4() + " " + new IPAddress(new byte[] { 9, 8, 7, 6 }) + Try(() => new IPAddress(new byte[5])));
            Show.Line("order", IPAddress.HostToNetworkOrder(0x01020304) + " " + IPAddress.NetworkToHostOrder((short)0x0102) + " " + IPAddress.HostToNetworkOrder(1L));
            var e = new IPEndPoint(IPAddress.IPv6Loopback, 80);
            Show.Line("point", e + " " + new IPEndPoint(IPAddress.Loopback, 65535) + " " + e.Equals(new IPEndPoint(IPAddress.IPv6Loopback, 80)) + (Try(() => new IPEndPoint(IPAddress.Any, 65536)).StartsWith("Argument")));
            foreach (string s in new[] { "1.2.3.4:80", "1.2.3.4", "[::1]:443", "::1", "1.2.3.4:x", "1.2.3.4:65536", "a:1" })
            {
                IPEndPoint p;
                Show.Line("point", s + " " + (IPEndPoint.TryParse(s, out p) ? p.ToString() : "fails"));
            }
            Show.Line("dns", new DnsEndPoint("a.b", 5).ToString());
        }
    }
}
