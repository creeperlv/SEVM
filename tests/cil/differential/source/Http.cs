using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkTests
{
    /* HttpClient against a small server in the same program */
    public static class Web
    {
        private static string Error(Exception e)
        {
            string s = "";
            for (; e != null; e = e.InnerException)
            {
                s += " ! ";
                if (e is HttpRequestException h)
                    s += "Http " + h.HttpRequestError + " " + (h.StatusCode == null ? "" : ((int)h.StatusCode).ToString()) + (e.InnerException is SocketException ? "" : e.Message);
                else if (e is HttpIOException i)
                    s += "HttpIO " + i.HttpRequestError + " " + i.Message;
                else if (e is SocketException || e is IOException)
                    return s + "IO";
                else if (e is OperationCanceledException)
                    return s + "Canceled " + (e.InnerException is TimeoutException ? e.Message : "");
                else
                    s += (e is InvalidOperationException ? "Invalid " : e is FormatException ? "Format " : e is NotSupportedException ? "NotSupported " : e is ArgumentException ? "Argument " : "other ") + e.Message;
            }
            return s;
        }

        private static string Try(Func<object> f)
        {
            try
            {
                object o = f();
                return o == null ? "<null>" : o.ToString();
            }
            catch (Exception e)
            {
                return Error(e);
            }
        }

        private static async Task<string> TryAsync(Func<Task<string>> f)
        {
            try
            {
                return await f();
            }
            catch (Exception e)
            {
                return Error(e);
            }
        }

        public static void Run()
        {
            Values();
            RequestHeaders();
            Messages();
            Contents().GetAwaiter().GetResult();
            Cookies();
            using (var server = new Server())
            {
                Requests(server).GetAwaiter().GetResult();
                Bodies(server).GetAwaiter().GetResult();
                Broken(server).GetAwaiter().GetResult();
                Handlers(server).GetAwaiter().GetResult();
            }
        }

        /* ---- the server ---- */

        /* Answers by path. Keeps connections open as HTTP/1.1 does. */
        private sealed class Server : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly ConcurrentQueue<TcpClient> open = new ConcurrentQueue<TcpClient>(); /* `lock` needs threads. */
            private readonly Task accepting;
            internal readonly string Address;
            internal int Connections;
            private string last = "";
            internal string Last => Volatile.Read(ref last); /* the request as it came */

            internal Server()
            {
                listener.Start();
                Address = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                accepting = Accept();
            }

            private async Task Accept()
            {
                while (true)
                {
                    TcpClient c;
                    try
                    {
                        c = await listener.AcceptTcpClientAsync();
                    }
                    catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
                    {
                        return;
                    }
                    open.Enqueue(c);
                    Interlocked.Increment(ref Connections);
                    Task ignored = Serve(c);
                }
            }

            private async Task Serve(TcpClient c)
            {
                try
                {
                    NetworkStream s = c.GetStream();
                    while (await One(s))
                    {
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is SocketException)
                {
                }
                c.Dispose();
            }

            private static async Task<string> Line(NetworkStream s)
            {
                var b = new byte[1];
                var line = new StringBuilder();
                while (await s.ReadAsync(b, 0, 1) != 0)
                {
                    if (b[0] == '\n')
                        return line.ToString();
                    if (b[0] != '\r')
                        line.Append((char)b[0]);
                }
                return null;
            }

            private static async Task<string> Bytes(NetworkStream s, int n)
            {
                var b = new byte[n];
                for (int at = 0, k; at < n; at += k)
                    if ((k = await s.ReadAsync(b, at, n - at)) == 0)
                        break;
                return Encoding.UTF8.GetString(b);
            }

            private static Task Send(NetworkStream s, string text)
            {
                byte[] b = Encoding.UTF8.GetBytes(text);
                return s.WriteAsync(b, 0, b.Length);
            }

            private async Task<bool> One(NetworkStream s)
            {
                string first = await Line(s);
                if (first == null)
                    return false;
                var head = new List<string>();
                int length = 0;
                bool chunked = false, wait = false;
                string line;
                while (!String.IsNullOrEmpty(line = await Line(s)))
                {
                    if (line.StartsWith("Content-Length:"))
                        length = int.Parse(line.Substring(15));
                    chunked |= line == "Transfer-Encoding: chunked";
                    wait |= line == "Expect: 100-continue";
                    head.Add(line.Replace(Address.Substring(7), "HOST"));
                }
                string path = first.Split(' ')[1], body = "";
                if (wait && path == "/refuse")
                {
                    await Send(s, "HTTP/1.1 417 No\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                    return false;
                }
                if (wait)
                    await Send(s, "HTTP/1.1 100 Continue\r\n\r\n");
                if (chunked)
                {
                    while (true)
                    {
                        int n = Convert.ToInt32(await Line(s), 16);
                        body += await Bytes(s, n);
                        await Line(s);
                        if (n == 0)
                            break;
                    }
                }
                else
                {
                    body = await Bytes(s, length);
                }
                Volatile.Write(ref last, first + "|" + String.Join("|", head) + "|" + (body.Length > 300 ? body.Length.ToString() : body));
                return await Answer(s, path, first.StartsWith("HEAD"));
            }

            private const string OK = "HTTP/1.1 200 OK\r\n";

            private async Task<bool> Answer(NetworkStream s, string path, bool head)
            {
                switch (path.Split('?')[0])
                {
                    case "/hello": await Send(s, OK + "Content-Length: 5\r\nContent-Type: text/plain\r\nX-Many: 1\r\nX-Many: 2, 3\r\n\r\n" + (head ? "" : "hello")); return true;
                    case "/empty": await Send(s, OK + "Content-Length: 0\r\n\r\n"); return true;
                    case "/none": await Send(s, "HTTP/1.1 204 No Content\r\n\r\n"); return true;
                    case "/chunks": await Send(s, OK + "Transfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n1;ext=1\r\n \r\n5\r\nworld\r\n0\r\nX-After: end\r\n\r\n"); return true;
                    case "/slowly":
                        foreach (char c in OK + "Transfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n0\r\n\r\n")
                            await s.WriteAsync(new[] { (byte)c }, 0, 1);
                        return true;
                    case "/close": await Send(s, "HTTP/1.0 200 Fine\r\nContent-Type: text/plain; charset=iso-8859-1\r\n\r\nuntil the end"); return false;
                    case "/latin": await s.WriteAsync(new byte[] { 72, 84, 84, 80, 47, 49, 46, 49, 32, 50, 48, 48, 13, 10, 67, 111, 110, 116, 101, 110, 116, 45, 84, 121, 112, 101, 58, 97, 47, 98, 59, 99, 104, 97, 114, 115, 101, 116, 61, 108, 97, 116, 105, 110, 49, 13, 10, 13, 10, 0xE9, 0xFC }, 0, 51); return false;
                    case "/big":
                        await Send(s, OK + "Content-Length: 200000\r\n\r\n");
                        for (int i = 0; i < 10; i++)
                            await Send(s, new string((char)('a' + i), 20000));
                        return true;
                    case "/missing": await Send(s, "HTTP/1.1 404 Not Here\r\nContent-Length: 4\r\n\r\ngone"); return true;
                    case "/moved": await Send(s, "HTTP/1.1 302 Found\r\nLocation: /hello?from=moved\r\nContent-Length: 3\r\n\r\nabc"); return true;
                    case "/keep": await Send(s, "HTTP/1.1 307 Again\r\nLocation: " + Address + "/hello\r\nContent-Length: 0\r\n\r\n"); return true;
                    case "/around": await Send(s, "HTTP/1.1 301 Around\r\nLocation: /around\r\nContent-Length: 0\r\n\r\n"); return true;
                    case "/cookie": await Send(s, OK + "Set-Cookie: a=1; Path=/\r\nSet-Cookie: b=2; HttpOnly\r\nSet-Cookie: ;;\r\nContent-Length: 0\r\n\r\n"); return true;
                    case "/early": await Send(s, "HTTP/1.1 103 Early Hints\r\nLink: x\r\n\r\n" + OK + "Content-Length: 1\r\n\r\ne"); return true;
                    case "/folded": await Send(s, OK + "X-Long: one\r\n  two\r\nServer: a/1 (b c) d/2\r\nDate: Sun, 06 Nov 1994 08:49:37 GMT\r\nETag: W/\"x\"\r\nVary: a, b\r\nExpires: 0\r\nAge: 60\r\nContent-Length: 0\r\n\r\n"); return true;
                    case "/garbage": await Send(s, "blah\r\n\r\n"); return false;
                    case "/header": await Send(s, OK + "nothing\r\n\r\n"); return false;
                    case "/short": await Send(s, OK + "Content-Length: 10\r\n\r\nabc"); return false;
                    case "/badchunk": await Send(s, OK + "Transfer-Encoding: chunked\r\n\r\nzz\r\nabc"); return false;
                    case "/shortchunk": await Send(s, OK + "Transfer-Encoding: chunked\r\n\r\n5\r\nabc"); return false;
                    case "/nothing": return false;
                    case "/never": await Task.Delay(3000); return false;
                    case "/half":
                        await Send(s, OK + "Content-Length: 10\r\n\r\nabc");
                        await Task.Delay(3000);
                        return false;
                    case "/bye": await Send(s, OK + "Connection: close\r\nContent-Length: 3\r\n\r\nbye"); return false;
                    case "/quiet": await Send(s, OK + "Content-Length: 5\r\n\r\nquiet"); return false; /* closes without a word */
                    default: await Send(s, "HTTP/1.1 500 Internal\r\nContent-Length: 0\r\n\r\n"); return true;
                }
            }

            public void Dispose()
            {
                listener.Stop();
                while (open.TryDequeue(out TcpClient c))
                    c.Dispose();
                accepting.Wait();
            }
        }

        /* ---- without a network ---- */

        private static void Values()
        {
            foreach (string s in new[] { "text/html; charset=utf-8", "text/html;charset=\"utf-8\" ; a=b", "x", "text/", "a/b;", "*/*;q=0.3", "a/b; c=\"d;e\"", "" })
                Show.Line("media", s + " > " + Try(() => { var m = MediaTypeHeaderValue.Parse(s); return m + " " + m.MediaType + " " + m.CharSet + " " + m.Parameters.Count; }));
            var type = new MediaTypeHeaderValue("a/b") { CharSet = "x" };
            type.Parameters.Add(new NameValueHeaderValue("n", "\"v w\""));
            Show.Line("media", type + " " + type.Equals(MediaTypeHeaderValue.Parse("A/B;charset=X; n=\"v w\"")));
            foreach (string s in new[] { "de;q=0.5", "de", "de;q=2", "a b" })
                Show.Line("quality", Try(() => { var q = StringWithQualityHeaderValue.Parse(s); return q + " " + q.Value + " " + q.Quality; }));
            foreach (string s in new[] { "Basic abc=", "Bearer", "Digest a=\"b, c\", d=e", "" })
                Show.Line("login", Try(() => { var a = AuthenticationHeaderValue.Parse(s); return a + "|" + a.Scheme + "|" + a.Parameter; }));
            foreach (string s in new[] { "no-cache, max-age=5, x=y", "private=\"a, b\", must-revalidate, max-stale", "max-age=x" })
                Show.Line("cache", Try(() => { var c = CacheControlHeaderValue.Parse(s); return c + " " + c.NoCache + c.MaxAge + c.Private + c.MaxStale + c.Extensions.Count; }));
            foreach (string s in new[] { "bytes=0-5", "bytes=-5, 7-", "bytes=5-0", "bytes" })
                Show.Line("range", Try(() => RangeHeaderValue.Parse(s)));
            foreach (string s in new[] { "bytes 0-5/10", "bytes */10", "bytes 0-5/*", "bytes 5-0/10", "x" })
                Show.Line("range", Try(() => { var r = ContentRangeHeaderValue.Parse(s); return r + " " + r.From + r.HasRange + r.HasLength + r.Length; }));
            foreach (string s in new[] { "\"a\"", "W/\"a\"", "*", "a" })
                Show.Line("tag", Try(() => { var t = EntityTagHeaderValue.Parse(s); return t + t.Tag + t.IsWeak; }));
            foreach (string s in new[] { "a/1", "(a b)", "a", "a/b/c" })
                Show.Line("product", Try(() => { var p = ProductInfoHeaderValue.Parse(s); return p + "|" + p.Comment + "|" + p.Product; }));
            Show.Line("retry", Try(() => RetryConditionHeaderValue.Parse("5")) + Try(() => RetryConditionHeaderValue.Parse("Sun, 06 Nov 1994 08:49:37 GMT")) + Try(() => RetryConditionHeaderValue.Parse("x")));
            var d = new ContentDispositionHeaderValue("attachment") { FileName = "a b.txt", FileNameStar = "ü.txt", Size = 5 };
            Show.Line("disposition", d + " " + d.FileName + " " + d.FileNameStar + " " + d.Size);
            d.FileName = "x y";
            d.Name = "\"n m\"";
            Show.Line("disposition", d + " " + d.FileName + " " + d.Name + Try(() => d.FileName = "x\"y"));
            d.FileName = "ü.txt";
            Show.Line("disposition", d + " " + d.FileName);
        }

        private static void RequestHeaders()
        {
            var r = new HttpRequestMessage(HttpMethod.Get, "http://x/");
            HttpRequestHeaders h = r.Headers;
            foreach (string[] a in new[] { new[] { "a b", "x" }, new[] { "", "x" }, new[] { "X", "a\r\nb" }, new[] { "Content-Type", "x/y" }, new[] { "Server", "x" }, new[] { "Accept", "???" }, new[] { "Date", "x" }, new[] { "Max-Forwards", "x" } })
                Show.Line("add", Try(() => { h.Add(a[0], a[1]); return "good"; }));
            Show.Line("try", h.TryAddWithoutValidation("Content-Type", "x/y") + " " + h.TryAddWithoutValidation("a b", "x/y") + " " + h.TryAddWithoutValidation("Date", "x") + " " + h.Date + h.GetValues("date").First());
            h.Clear();
            h.Add("Accept", "a/b, c/d;q=0.5");
            h.Add("X-L", "1, 2");
            h.Add("x-l", "3");
            h.TryAddWithoutValidation("Accept-Language", "de, en;q=0.5");
            Show.Line("get", String.Join("|", h.GetValues("accept")) + " " + String.Join("|", h.GetValues("X-L")) + " " + h.Accept.Count + " " + h.Accept + " " + String.Join("|", h.GetValues("Accept-Language")) + h.Contains("X-l") + h.Contains("Y"));
            Show.Line("get", Try(() => h.GetValues("nope")) + h.Remove("X-L") + h.Remove("X-L"));
            h.UserAgent.ParseAdd("Mozilla/5.0 (X11; Linux) Foo/1.2");
            h.Authorization = new AuthenticationHeaderValue("Basic", "abc=");
            h.Host = "q";
            h.ConnectionClose = true;
            h.ExpectContinue = true;
            h.TransferEncodingChunked = true;
            h.Date = new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.FromHours(1));
            h.Referrer = new Uri("http://r/");
            h.Range = new RangeHeaderValue(1, 5);
            h.IfModifiedSince = h.Date;
            h.IfNoneMatch.Add(new EntityTagHeaderValue("\"a\"", true));
            h.CacheControl = new CacheControlHeaderValue { NoCache = true, MaxAge = TimeSpan.FromSeconds(5) };
            h.MaxForwards = 3;
            h.From = "a@b";
            h.Pragma.ParseAdd("no-cache");
            h.Upgrade.ParseAdd("ws");
            h.CacheControl.NoStore = true;
            Show.Line("typed", h.UserAgent.Count + " " + h.Authorization.Parameter + h.ConnectionClose + h.ExpectContinue + h.Date.Value.UtcDateTime.Hour + h.MaxForwards + h.Accept.Contains(new MediaTypeWithQualityHeaderValue("a/b")) + h.Referrer);
            h.Accept.Remove(new MediaTypeWithQualityHeaderValue("a/b"));
            h.ConnectionClose = null;
            foreach (KeyValuePair<string, IEnumerable<string>> p in h)
                Show.Line("header", p.Key + ": " + String.Join("|", p.Value));
            Show.Line("request", r.ToString());
        }

        private static void Messages()
        {
            Show.Line("response", new HttpResponseMessage().ToString());
            var r = new HttpResponseMessage((HttpStatusCode)299) { Content = new StringContent("é") };
            r.Headers.Location = new Uri("/a", UriKind.Relative);
            Show.Line("response", r + " " + r.IsSuccessStatusCode + (r.ReasonPhrase == null) + r.Headers.Location);
            foreach (HttpStatusCode c in new[] { HttpStatusCode.NotFound, HttpStatusCode.OK, (HttpStatusCode)418, HttpStatusCode.Moved })
                Show.Line("status", c + " " + new HttpResponseMessage(c).ReasonPhrase + Try(() => (int)new HttpResponseMessage(c).EnsureSuccessStatusCode().StatusCode));
            Show.Line("method", Try(() => new HttpMethod("a b")) + new HttpMethod("get") + (new HttpMethod("get") == HttpMethod.Get) + HttpMethod.Post.Equals(HttpMethod.Put));
            Show.Line("version", new Version(1, 2, 3) + " " + Version.Parse("1.2.3.4").Revision + (new Version("1.10") > new Version(1, 9)) + new Version(1, 0).Equals(HttpVersion.Version10));
            Show.Line("base64", Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pässword")) + Encoding.ASCII.GetString(Convert.FromBase64String(" YW Jj\nZA== ")) + Convert.ToBase64String(new byte[0])
                + Try(() => Convert.FromBase64String("abc")) + Try(() => Convert.FromBase64String("ab=c")) + Convert.ToBase64String(new byte[60], Base64FormattingOptions.InsertLineBreaks).Length);
            Show.Line("hex", Convert.ToHexString(new byte[] { 1, 0xAB }) + Convert.FromHexString("fF01")[0] + Try(() => Convert.FromHexString("f")) + Try(() => Convert.FromHexString("zz")) + Convert.ToInt32("ff", 16) + Convert.ToInt32("-7") + Convert.ToString(5, 2) + Convert.ToString(-1, 16) + Convert.ToInt32(2.5));
            var t = new DateTimeOffset(2020, 2, 29, 23, 30, 0, TimeSpan.FromMinutes(-90));
            Show.Line("offset", t + " " + t.ToString("r") + " " + t.ToString("o") + " " + t.UtcDateTime.ToString("o") + " " + t.ToUnixTimeSeconds() + " " + DateTimeOffset.FromUnixTimeSeconds(-1).ToString("u") + (t == t.ToOffset(TimeSpan.FromHours(5))) + t.EqualsExact(t.ToUniversalTime()) + (t.AddHours(1) - t));
            Show.Line("url", WebUtility.UrlEncode("a b&é/*") + WebUtility.UrlDecode("a+b%26%C3%A9"));
        }

        private static async Task Contents()
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["a b"] = "é&=", ["c"] = "*~" });
            Show.Line("form", await form.ReadAsStringAsync() + " " + form.Headers.ContentType + form.Headers.ContentLength);
            var m = new MultipartFormDataContent("BB");
            m.Add(new StringContent("v"), "name");
            m.Add(new ByteArrayContent(new byte[] { 65 }), "file", "a b.txt");
            m.Add(new StreamContent(new MemoryStream(new byte[] { 66, 67 })), "f2", "é.txt");
            Show.Line("multi", m.Headers + await m.ReadAsStringAsync() + m.Headers.ContentLength + m.Count());
            var mixed = new MultipartContent("mixed", "BB");
            Show.Line("mixed", mixed.Headers.ContentType + " " + mixed.Headers.ContentLength + " " + await mixed.ReadAsStringAsync() + Try(() => new MultipartContent("a", "b@")).Substring(0, 6) + new MultipartContent().Headers.ContentType.MediaType);
            var s = new StringContent("héllo", Encoding.Unicode, "a/b");
            Show.Line("string", s.Headers.ContentType + " " + s.Headers.ContentLength + " " + await s.ReadAsStringAsync() + (await s.ReadAsByteArrayAsync()).Length);
            s.Headers.ContentType.CharSet = "nope";
            Show.Line("string", (await TryAsync(() => s.ReadAsStringAsync())).Substring(0, 150));
            var marked = new ByteArrayContent(new byte[] { 0, 0xEF, 0xBB, 0xBF, 65 }, 1, 4);
            Show.Line("mark", await marked.ReadAsStringAsync() + (await marked.ReadAsStringAsync()).Length + await (await marked.ReadAsStreamAsync()).ReadAsync(new byte[9], 0, 9));
            Show.Line("limit", await TryAsync(async () => { await new StringContent("12345").LoadIntoBufferAsync(4); return "read"; }));
            var to = new MemoryStream();
            await new StringContent("copy").CopyToAsync(to);
            Show.Line("copy", to.Length + " " + new StringContent("x").Headers);
        }

        private static void Cookies()
        {
            var c = new CookieContainer();
            var u = new Uri("http://a.example.com/x/y");
            c.SetCookies(u, "a=1; path=/, b=2; Path=/x; HttpOnly");
            c.SetCookies(u, "c=3; domain=example.com");
            c.SetCookies(u, "d=4; Max-Age=0");
            c.SetCookies(u, "e=5; expires=Thu, 01 Jan 2099 00:00:00 GMT; secure");
            c.Add(new Cookie("f", "6", "/", "a.example.com"));
            c.Add(u, new Cookie("g", "7"));
            foreach (string s in new[] { "http://a.example.com/x/y", "http://b.example.com/", "http://b.example.com/x", "https://a.example.com/x/", "http://a.example.com/", "http://a.example.com/xy", "http://example.com/x" })
                Show.Line("cookies", s + " " + c.GetCookieHeader(new Uri(s)));
            foreach (Cookie k in c.GetCookies(u))
                Show.Line("cookie", k + " " + k.Domain + " " + k.Path + " " + k.Expires.Year + k.HttpOnly + k.Secure + k.Expired);
            c.SetCookies(u, "a=changed; path=/");
            Show.Line("cookie", c.GetCookies(u)["A"] + " " + c.Count + Try(() => { c.SetCookies(u, "a=1; domain=other.com"); return ""; }).Substring(0, 9) + new Cookie("n", "v"));
        }

        /* ---- with a network ---- */

        private static async Task<string> Read(HttpClient c, HttpRequestMessage r)
        {
            using (HttpResponseMessage a = await c.SendAsync(r))
                return (int)a.StatusCode + " " + a.ReasonPhrase + " " + a.Version + " " + a.Content.Headers.ContentLength + " " + a.Content.Headers.ContentType + " " + await a.Content.ReadAsStringAsync();
        }

        private static async Task Requests(Server server)
        {
            using (var c = new HttpClient { BaseAddress = new Uri(server.Address + "/a/b") })
            {
                c.DefaultRequestHeaders.Add("X-Default", "d");
                c.DefaultRequestHeaders.UserAgent.ParseAdd("Test/1.0");
                Show.Line("get", await c.GetStringAsync("/hello?a=b c#x") + " " + server.Last);
                HttpResponseMessage r = await c.GetAsync("../hello");
                Show.Line("get", r.StatusCode + " " + String.Join("|", r.Headers.GetValues("X-Many")) + " " + r.Content.Headers.ContentType + r.RequestMessage.RequestUri.AbsolutePath + r.ToString().Contains("X-Many: 1, 2, 3"));
                foreach (HttpMethod m in new[] { HttpMethod.Get, HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Options, HttpMethod.Patch, new HttpMethod("get"), new HttpMethod("OWN") })
                    Show.Line("method", await Read(c, new HttpRequestMessage(m, "/hello")) + " " + server.Last);
                r = await c.PostAsync("/hello", new StringContent("héy"));
                Show.Line("post", server.Last);
                r = await c.PutAsync("/empty", new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("a", "b") }));
                Show.Line("put", server.Last);
                Show.Line("connections", Volatile.Read(ref server.Connections));

                var own = new HttpRequestMessage(HttpMethod.Post, "/hello") { Content = new StringContent("own", Encoding.ASCII, "a/b") };
                own.Headers.Host = "example.org";
                own.Headers.Add("X-Default", "mine");
                own.Headers.TransferEncodingChunked = true;
                own.Content.Headers.ContentLanguage.Add("de");
                r = await c.SendAsync(own);
                Show.Line("chunked", server.Last);
                Show.Line("again", await TryAsync(async () => (await c.SendAsync(own)).ToString()));
                own = new HttpRequestMessage(HttpMethod.Post, "/hello") { Content = new StringContent("wait") };
                own.Headers.ExpectContinue = true;
                Show.Line("continue", await Read(c, own) + server.Last);
                own = new HttpRequestMessage(HttpMethod.Post, "/refuse") { Content = new StringContent("wait") };
                own.Headers.ExpectContinue = true;
                Show.Line("refuse", await Read(c, own));
                own = new HttpRequestMessage(HttpMethod.Get, "/hello") { Version = HttpVersion.Version10 };
                Show.Line("old", await Read(c, own) + server.Last);
                r = await c.PostAsync("/hello", new StreamContent(new NoSeek(new byte[70000])));
                Show.Line("stream", server.Last);
                Show.Line("wrong", await TryAsync(() => c.GetStringAsync("ftp://x/")) + await TryAsync(() => new HttpClient().GetStringAsync("x")) + await TryAsync(() => c.GetStringAsync("/missing"))
                    + Try(() => c.Timeout = TimeSpan.FromSeconds(5)) + Try(() => new HttpClient().BaseAddress = new Uri("a", UriKind.Relative)).Substring(0, 12));
                own = new HttpRequestMessage(HttpMethod.Get, "/hello");
                own.Headers.TransferEncodingChunked = true;
                Show.Line("wrong", await TryAsync(() => Read(c, own)));
                own = new HttpRequestMessage(HttpMethod.Post, "/hello") { Content = new StringContent("abc") };
                own.Content.Headers.ContentLength = 5;
                Show.Line("wrong", (await TryAsync(() => Read(c, own))).Contains("promised 5"));
            }
        }

        private sealed class NoSeek : MemoryStream
        {
            internal NoSeek(byte[] b) : base(b) { }
            public override bool CanSeek => false;
        }

        private static async Task Bodies(Server server)
        {
            string a = server.Address;
            using (var c = new HttpClient())
            {
                foreach (string path in new[] { "/empty", "/none", "/chunks", "/slowly", "/close", "/latin", "/early", "/missing" })
                    Show.Line("body", path + " " + await Read(c, new HttpRequestMessage(HttpMethod.Get, a + path)));
                HttpResponseMessage r = await c.GetAsync(a + "/chunks", HttpCompletionOption.ResponseHeadersRead);
                Stream s = await r.Content.ReadAsStreamAsync();
                var text = new StreamReader(s).ReadToEnd();
                Show.Line("trailer", text + String.Join(",", r.TrailingHeaders.GetValues("X-After")) + r.Headers.TransferEncodingChunked);
                byte[] big = await c.GetByteArrayAsync(a + "/big");
                Show.Line("big", big.Length + " " + big[0] + big[199999]);
                using (s = await c.GetStreamAsync(a + "/big"))
                {
                    int n = await s.ReadAsync(new byte[100], 0, 100);
                    Show.Line("part", n + " " + s.CanRead + s.CanSeek + s.CanWrite);
                }
                r = await c.GetAsync(a + "/folded");
                HttpResponseHeaders h = r.Headers;
                Show.Line("folded", String.Join(",", h.GetValues("X-Long")) + "|" + h.Server.Count + h.Server + "|" + h.Date + "|" + h.ETag + h.Vary.Count + h.Age + r.Content.Headers.Expires.HasValue + String.Join(",", r.Content.Headers.GetValues("Expires")));
                Show.Line("moved", await Read(c, new HttpRequestMessage(HttpMethod.Get, a + "/moved")) + server.Last);
                Show.Line("moved", await Read(c, new HttpRequestMessage(HttpMethod.Post, a + "/moved") { Content = new StringContent("x") }) + server.Last);
                Show.Line("kept", await Read(c, new HttpRequestMessage(HttpMethod.Post, a + "/keep") { Content = new StringContent("x") }) + server.Last);
            }
            using (var handler = new HttpClientHandler { MaxAutomaticRedirections = 3 })
            using (var c = new HttpClient(handler))
            {
                Show.Line("around", await Read(c, new HttpRequestMessage(HttpMethod.Get, a + "/around")));
                handler.CookieContainer.Add(new Uri(a), new Cookie("own", "x"));
                HttpResponseMessage r = await c.GetAsync(a + "/cookie");
                r = await c.GetAsync(a + "/hello");
                Show.Line("cookie", handler.CookieContainer.Count + server.Last);
            }
            using (var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
            {
                var r = new HttpRequestMessage(HttpMethod.Get, a + "/moved");
                r.Headers.Add("Cookie", "by=hand; more=1");
                Show.Line("stay", await Read(c, r) + server.Last);
            }
        }

        private static async Task Broken(Server server)
        {
            string a = server.Address;
            using (var c = new HttpClient())
            {
                foreach (string path in new[] { "/garbage", "/header", "/short", "/badchunk", "/shortchunk", "/nothing" })
                    Show.Line("broken", path + (await TryAsync(() => c.GetStringAsync(a + path))).Replace("\r", "")); /* .NET shows the end of the line. */
                /* A connection that the server has closed is not used again. */
                int before = Volatile.Read(ref server.Connections);
                for (int i = 0; i < 3; i++)
                {
                    await c.GetStringAsync(a + "/quiet");
                    await Task.Delay(20);
                }
                await c.GetStringAsync(a + "/bye");
                string last = await c.GetStringAsync(a + "/hello");
                Show.Line("closed", last + (Volatile.Read(ref server.Connections) - before));
                using (var stop = new CancellationTokenSource(50))
                    Show.Line("canceled", await TryAsync(() => c.GetStringAsync(a + "/never", stop.Token)) + stop.IsCancellationRequested);
                Task<string> pending = TryAsync(() => c.GetStringAsync(a + "/never"));
                await Task.Delay(30);
                c.CancelPendingRequests();
                Show.Line("canceled", await pending + await c.GetStringAsync(a + "/hello"));
            }
            using (var c = new HttpClient { Timeout = TimeSpan.FromMilliseconds(100) })
            {
                Show.Line("timeout", await TryAsync(() => c.GetStringAsync(a + "/never")));
                Show.Line("timeout", await TryAsync(() => c.GetStringAsync(a + "/half")));
            }
            using (var c = new HttpClient { MaxResponseContentBufferSize = 100 })
                Show.Line("size", await TryAsync(() => c.GetStringAsync(a + "/big")));
            var closed = new HttpClient();
            closed.Dispose();
            Show.Line("disposed", Try(() => { closed.GetAsync(a); return ""; }).Length > 0);
            /* A port where nobody listens */
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            string nobody = "http://" + free.LocalEndpoint;
            free.Stop();
            using (var c = new HttpClient())
                Show.Line("nobody", await TryAsync(() => c.GetStringAsync(nobody)) + await TryAsync(() => c.GetStringAsync("http://no-such-name.invalid/")));
        }

        private sealed class Log : DelegatingHandler
        {
            internal string Text = "";

            internal Log(HttpMessageHandler inner) : base(inner) { }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Text += request.Method + request.RequestUri.AbsolutePath;
                request.Headers.Add("X-Log", "1");
                HttpResponseMessage r = await base.SendAsync(request, cancellationToken);
                Text += (int)r.StatusCode + ";";
                return r;
            }
        }

        private sealed class Own : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("own " + request.RequestUri), RequestMessage = request });
        }

        private static async Task Handlers(Server server)
        {
            var log = new Log(new SocketsHttpHandler { MaxConnectionsPerServer = 2, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20) });
            using (var c = new HttpClient(log))
            {
                int before = Volatile.Read(ref server.Connections);
                var all = new Task<string>[8];
                for (int i = 0; i < all.Length; i++)
                    all[i] = c.GetStringAsync(server.Address + "/hello");
                Show.Line("parallel", String.Join("", await Task.WhenAll(all)) + (Volatile.Read(ref server.Connections) - before <= 2) + server.Last.Contains("X-Log: 1"));
            }
            log = new Log(new SocketsHttpHandler
            {
                ConnectCallback = async (context, token) =>
                {
                    var s = new Socket(SocketType.Stream, ProtocolType.Tcp);
                    await s.ConnectAsync("127.0.0.1", new Uri(server.Address).Port);
                    return new NetworkStream(s, true);
                }
            });
            using (var c = new HttpClient(log))
                Show.Line("connect", await c.GetStringAsync("http://some.where/hello") + server.Last + log.Text);
            using (var c = new HttpClient(new Own()))
                Show.Line("own", await c.GetStringAsync("http://a/b"));
            using (var c = new HttpClient())
            using (HttpResponseMessage r = c.Send(new HttpRequestMessage(HttpMethod.Get, server.Address + "/hello")))
                Show.Line("sync", new StreamReader(r.Content.ReadAsStream()).ReadToEnd());
        }
    }
}
