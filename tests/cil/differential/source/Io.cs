using System;
using System.Diagnostics;
using System.IO;
using System.Text;

/* System.IO, dates and text. Paths are compared with '/', because .NET on Windows uses '\'. */
public static class Io
{
    private static void Name(string name, string path) => Show.Line(name, path == null ? null : path.Replace('\\', '/'));

    private static void Sorted(string name, string[] entries)
    {
        for (int i = 0; i < entries.Length; i++)
            for (int k = i; k > 0 && string.CompareOrdinal(entries[k - 1], entries[k]) > 0; k--)
            {
                string s = entries[k];
                entries[k] = entries[k - 1];
                entries[k - 1] = s;
            }
        Name(name, string.Join("|", entries));
    }

    private static void Paths()
    {
        string[] paths = { "a", "a.txt", "dir/a.txt", "dir/", "dir/sub/a.tar.gz", ".hidden", "dir.x/a", "a.", "/", "/a", "/a/", "/a//b", "", ".", "..", "x/.." };
        foreach (string p in paths)
        {
            Name("name", Path.GetFileName(p));
            Name("stem", Path.GetFileNameWithoutExtension(p));
            Name("extension", Path.GetExtension(p));
            Show.Line("has", Path.HasExtension(p));
            Name("directory", Path.GetDirectoryName(p));
            Name("change", Path.ChangeExtension(p, "new"));
            Name("change2", Path.ChangeExtension(p, ".new"));
            Name("change3", Path.ChangeExtension(p, null));
            Show.Line("rooted", Path.IsPathRooted(p));
            Name("combine", Path.Combine(p, "b"));
            Name("combine2", Path.Combine("b", p));
            Name("combine3", Path.Combine("b", p, "c"));
        }
        Name("null", Path.GetFileName(null));
        string here = Directory.GetCurrentDirectory().Replace('\\', '/') + "/";
        string[] relative = { "x", "./x", "x/../y", "x/./y//z", "x/y/", "x/y/..", "x/.", "x/./", "x/y/../", ".", "x/.." };
        foreach (string p in relative)
            Show.Line("full", Path.GetFullPath(p).Replace('\\', '/').Replace(here, "<here>").Replace(here.Substring(0, here.Length - 1), "<here>"));
        Show.Line("up", Path.GetFullPath("..").Replace('\\', '/') + "/" + Path.GetFileName(Directory.GetCurrentDirectory()) + "/" == here);
        Show.Line("root", Path.GetFullPath("/../../a/../b").Replace('\\', '/').EndsWith("/b"));
    }

    private static void Directories()
    {
        if (Directory.Exists("d"))
            Directory.Delete("d", true);
        Directory.CreateDirectory("d/e/f");
        Directory.CreateDirectory("d/e/f");
        Show.Line("exists", Directory.Exists("d/e/f/") && !Directory.Exists("d/x") && !Directory.Exists(""));
        File.WriteAllText("d/one.txt", "1");
        File.WriteAllText("d/two.txt", "2");
        File.WriteAllText("d/three.dat", "3");
        Show.Line("file", Directory.Exists("d/one.txt"));
        Sorted("entries", Directory.GetFileSystemEntries("d"));
        Sorted("files", Directory.GetFiles("d"));
        Sorted("files*", Directory.GetFiles("d", "*.txt"));
        Sorted("files?", Directory.GetFiles("d", "t??.*"));
        Sorted("files0", Directory.GetFiles("d", "*x*x*"));
        Sorted("directories", Directory.GetDirectories("d"));
        Directory.Move("d/e", "d/g");
        Sorted("moved", Directory.GetFileSystemEntries("d", "g*"));
        Directory.Delete("d/g/f");
        for (int i = 0; i < 40; i++)
            File.WriteAllText("d/g/" + i.ToString(), "");
        Show.Line("many", Directory.GetFiles("d/g").Length);
        Environment.CurrentDirectory = "d";
        Show.Line("cd", File.ReadAllText("one.txt"));
        Name("cd", Path.GetFileName(Environment.CurrentDirectory));
        Directory.SetCurrentDirectory("..");
        Directory.Delete("d", true);
        Show.Line("gone", Directory.Exists("d"));
    }

    private static string Text(byte[] data)
    {
        StringBuilder b = new StringBuilder();
        foreach (byte x in data)
            b.Append((int)x).Append(' ');
        return b.ToString();
    }

    private static void Exercise(string name, Stream s)
    {
        Show.Line(name, s.CanRead && s.CanWrite && s.CanSeek);
        s.WriteByte(1);
        s.Write(new byte[] { 9, 2, 3, 4, 9 }, 1, 3);
        Show.Line("position", s.Position);
        Show.Line("length", s.Length);
        s.Position = 1;
        Show.Line("byte", s.ReadByte());
        Show.Line("position", s.Position);
        s.WriteByte(7); /* after reading, where the reader is and not its buffer */
        Show.Line("byte", s.ReadByte());
        Show.Line("end", s.ReadByte());
        byte[] all = new byte[6];
        Show.Line("seek", s.Seek(-4, SeekOrigin.End));
        Show.Line("read", s.Read(all, 1, 5));
        Show.Line("all", Text(all));
        Show.Line("seek", s.Seek(3, SeekOrigin.Current));
        Show.Line("end", s.Read(all, 0, 6));
        s.WriteByte(5);
        Show.Line("length", s.Length);
        s.SetLength(6);
        Show.Line("position", s.Position);
        s.SetLength(7);
        s.Seek(4, SeekOrigin.Begin);
        all[0] = all[1] = all[2] = 8;
        Show.Line("read", s.Read(all, 0, 6));
        Show.Line("all", Text(all));
        s.Position = 0;
        byte[] large = new byte[10000];
        for (int i = 0; i < large.Length; i++)
            large[i] = (byte)(i * 7);
        s.Write(large, 0, large.Length);
        s.Position = 0;
        int sum = 0, count = 0;
        for (int b = s.ReadByte(); b >= 0; b = s.ReadByte())
        {
            sum = sum * 31 + b;
            count++;
        }
        Show.Line("sum", sum);
        Show.Line("count", count);
        s.Position = 5000;
        MemoryStream copy = new MemoryStream();
        s.CopyTo(copy);
        Show.Line("copy", copy.Length);
        Show.Line("copy", copy.ToArray()[17]);
        s.Flush();
        s.Close();
        s.Dispose();
        Show.Line("closed", s.CanRead || s.CanWrite || s.CanSeek);
    }

    private static void Streams()
    {
        const string path = "stream.bin";
        Exercise("memory", new MemoryStream());
        Exercise("file", new FileStream(path, FileMode.Create));
        Show.Line("written", File.ReadAllBytes(path).Length);
        FileStream f = new FileStream(path, FileMode.Append);
        Show.Line("append", f.Position);
        Show.Line("canread", f.CanRead);
        f.WriteByte(3);
        f.Close();
        f = File.OpenRead(path);
        Show.Line("canwrite", f.CanWrite);
        Show.Line("length", f.Length);
        byte[] half = new byte[6000];
        f.ReadByte();
        int n = 0, got;
        while ((got = f.Read(half, n, half.Length - n)) > 0)
            n += got;
        Show.Line("half", n);
        Show.Line("position", f.Position);
        f.Close();
        f = new FileStream(path, FileMode.Truncate, FileAccess.Write);
        Show.Line("truncated", f.Length);
        f.Close();
        f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite);
        f.WriteByte(1);
        f.Close();
        MemoryStream fixedSize = new MemoryStream(new byte[] { 1, 2, 3 }, false);
        Show.Line("fixed", fixedSize.CanWrite);
        Show.Line("fixed", fixedSize.ReadByte() + fixedSize.Length);

        StreamWriter w = new StreamWriter(path);
        w.NewLine = "\n";
        w.Write("text ");
        w.Write(12);
        w.Write(' ');
        w.Write(-5L);
        w.Write(true);
        w.WriteLine();
        w.WriteLine("ä line");
        w.WriteLine(7u);
        w.Write((string)null);
        w.WriteLine((string)null);
        for (int i = 0; i < 3000; i++)
            w.Write(i);
        w.Write("\r\nafter return\rand again");
        w.Close();
        w = File.AppendText(path);
        w.AutoFlush = true;
        w.Write("+");
        Show.Line("flushed", w.BaseStream.Position);
        w.Close();
        StreamReader r = new StreamReader(path);
        for (string line = r.ReadLine(); line != null; line = r.ReadLine())
            Show.Line("line", line);
        Show.Line("end", r.EndOfStream);
        r.Close();
        r = File.OpenText(path);
        Show.Line("peek", r.Peek());
        Show.Line("read", r.Read());
        Show.Line("rest", r.ReadToEnd());
        Show.Line("peek", r.Peek());
        r.Dispose();
        File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF, 65, 13, 13, 10, 66 });
        Sorted("lines", File.ReadAllLines(path));
        r = new StreamReader(new MemoryStream(new byte[0]));
        Show.Line("empty", r.ReadLine());
        Show.Line("empty", r.ReadToEnd());
        StringReader sr = new StringReader("a\nb\r\n\rc");
        for (string line = sr.ReadLine(); line != null; line = sr.ReadLine())
            Show.Line("string", line);
        StringWriter sw = new StringWriter();
        sw.NewLine = ";";
        sw.WriteLine(1);
        sw.WriteLine("x");
        sw.Write('c');
        Show.Line("writer", sw.ToString());
        TextWriter old = Console.Out;
        Console.SetOut(sw);
        Console.Write("captured");
        Console.SetOut(old);
        Show.Line("writer", sw.ToString());
        File.Delete(path);
    }

    private static void Files()
    {
        File.WriteAllText("a", "first");
        File.AppendAllText("a", " second");
        File.AppendAllText("b", "new");
        File.Copy("a", "c");
        File.Copy("b", "c", true);
        Show.Line("copy", File.ReadAllText("a") + File.ReadAllText("c"));
        File.Move("c", "d");
        File.Move("a", "d", true);
        Show.Line("move", File.ReadAllText("d") + File.Exists("a").ToString() + File.Exists("c").ToString());
        DateTime when = new DateTime(2020, 2, 29, 12, 30, 15, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc("d", when);
        Show.Line("time", File.GetLastWriteTimeUtc("d").ToString("o"));
        Show.Line("local", File.GetLastWriteTime("d").ToString("o"));
        File.SetLastWriteTime("d", when.ToLocalTime().AddHours(1));
        Show.Line("time", File.GetLastWriteTimeUtc("d") - when == TimeSpan.FromHours(1));
        Show.Line("none", File.GetLastWriteTimeUtc("none").ToString("s"));
        File.WriteAllLines("d", new string[] { "x", "", "y" });
        Show.Line("lines", File.ReadAllLines("d").Length);
        File.Delete("b");
        File.Delete("d");
        Environment.SetEnvironmentVariable("SEVM_NEW", "value");
        Show.Line("set", Environment.GetEnvironmentVariable("SEVM_NEW"));
        Environment.SetEnvironmentVariable("SEVM_NEW", null);
        Show.Line("removed", Environment.GetEnvironmentVariable("SEVM_NEW"));
    }

    private static void Builders()
    {
        StringBuilder b = new StringBuilder("ab");
        b.Append('c').Append(-5).Append(7UL).Append(true).Append("xyz", 1, 2).Append('-', 3).Append((string)null).Append(3L).Append(4u);
        Show.Line("builder", b.ToString());
        b.Insert(0, "<").Insert(b.Length, ">").Insert(3, "||").Remove(1, 2).Remove(b.Length - 1, 1);
        Show.Line("builder", b.ToString());
        Show.Line("part", b.ToString(2, 3));
        b[0] = '#';
        Show.Line("char", b[0] + b[1]);
        b.Length = 3;
        Show.Line("shorter", b.ToString());
        b.Clear();
        for (int i = 0; i < 1000; i++)
            b.Append(i);
        Show.Line("long", b.Length);
        Show.Line("hash", b.ToString().Substring(2000, 20));
        string[] parts = "a,b,,c,".Split(',');
        Show.Line("split", parts.Length);
        Show.Line("split", string.Join("|", parts));
        Show.Line("split", "".Split(',').Length);
        Show.Line("replace", "one two one".Replace("one", "1") + "aaa".Replace("aa", "b") + "abc".Replace("b", "") + "a.b".Replace('.', '/'));
        Show.Line("last", "a/b/c".LastIndexOf('/') + "abc".LastIndexOf('x') * 100);
        Show.Line("white", string.IsNullOrWhiteSpace(" \t") && !string.IsNullOrWhiteSpace(" x"));
        Show.Line("starts", "abc".StartsWith('a') && "abc".EndsWith('c') && !"".StartsWith('a') && "abc".Contains('b'));
    }

    private static void Dates()
    {
        long[] ticks = { 0, 1, 863999999999, 864000000000, 50491295999999999, 621355968000000000, 630822816000000000, 638400000000000000,
            638449344000000000, 3155378975999999999 };
        string[] formats = { "o", "s", "u", "d", "D", "t", "T", "g", "yy M d h:m:s t", "MMM ddd tt hh", "MMMM dddd HH fff", "ss.FFFFFFF", "HH.FFF", "'q''x'\\d\"y\"", "%d" };
        foreach (long t in ticks)
        {
            DateTime d = new DateTime(t, DateTimeKind.Utc);
            Show.Line("date", d.ToString());
            Show.Line("fields", d.Year * 10000 + d.Month * 100 + d.Day);
            Show.Line("fields", d.Hour * 10000 + d.Minute * 100 + d.Second);
            Show.Line("fields", d.Millisecond * 10000 + d.DayOfYear * 10 + (int)d.DayOfWeek);
            Show.Line("back", new DateTime(d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second, d.Millisecond, d.Kind).Ticks);
            foreach (string f in formats)
                Show.Line(f, d.ToString(f));
        }
        DateTime day = new DateTime(2024, 1, 31, 10, 20, 30, 456);
        for (int i = -30; i < 30; i += 7)
        {
            Show.Line("months", day.AddMonths(i).ToString("o"));
            Show.Line("years", day.AddMonths(1).AddYears(i).ToString("o"));
            Show.Line("days", day.AddDays(i * 30.5).ToString("o"));
            Show.Line("hours", day.AddHours(i).AddMinutes(i).AddSeconds(i).AddMilliseconds(i).ToString("o"));
        }
        for (int month = 1; month <= 12; month++)
        {
            DateTime u = new DateTime(2024, month, 28, 1, 30, 0, DateTimeKind.Utc);
            Show.Line("local", u.ToLocalTime().ToString("o"));
            Show.Line("offset", u.ToLocalTime().ToString("z zz zzz"));
            Show.Line("utc", u.ToLocalTime().ToUniversalTime() == u);
        }
        Show.Line("leap", DateTime.IsLeapYear(2000) && !DateTime.IsLeapYear(1900) && DateTime.IsLeapYear(2024) && !DateTime.IsLeapYear(2023));
        Show.Line("compare", DateTime.MinValue < DateTime.UnixEpoch && DateTime.UnixEpoch <= DateTime.MaxValue && day.Date + day.TimeOfDay == day);
        TimeSpan difference = new DateTime(2024, 3, 1) - new DateTime(2023, 3, 1);
        Show.Line("days", difference.Days);
        TimeSpan off = DateTime.Now - DateTime.UtcNow.ToLocalTime();
        Show.Line("now", DateTime.UtcNow.Year >= 2024 && off.Duration() < TimeSpan.FromSeconds(5));

        TimeSpan[] spans = { TimeSpan.Zero, new TimeSpan(1), new TimeSpan(-1), new TimeSpan(1, 2, 3), new TimeSpan(4, 5, 6, 7), new TimeSpan(-1, -2, -3, -4, -5),
            TimeSpan.MinValue, TimeSpan.MaxValue, TimeSpan.FromDays(1.5), TimeSpan.FromHours(-0.1), TimeSpan.FromMilliseconds(1.23456), TimeSpan.FromSeconds(100000.25) };
        foreach (TimeSpan s in spans)
        {
            Show.Line("span", s.ToString());
            Show.Line("span", s.Ticks);
            Show.Line("span", s.Days * 1000 + s.Hours);
            Show.Line("span", s.Minutes * 100000 + s.Seconds * 1000 + s.Milliseconds);
            Show.Line("span", s.TotalDays);
            Show.Line("span", s.TotalHours);
            Show.Line("span", s.TotalMinutes);
            Show.Line("span", s.TotalSeconds);
        }
        Show.Line("sum", (spans[3] + spans[4] - spans[5]).ToString() + (-spans[3]).ToString());

        Stopwatch w = Stopwatch.StartNew();
        long before = Environment.TickCount64;
        while (Environment.TickCount64 - before < 40) { }
        w.Stop();
        long once = w.ElapsedMilliseconds;
        Show.Line("stopwatch", once >= 20 && once < 20000 && !w.IsRunning && w.ElapsedMilliseconds == once && w.Elapsed > TimeSpan.Zero);
        w.Reset();
        Show.Line("reset", w.ElapsedTicks);
    }

    private static void Randoms()
    {
        int[] seeds = { 0, 1, -1, 42, 161803398, int.MaxValue, int.MinValue };
        foreach (int seed in seeds)
        {
            Random r = new Random(seed);
            Show.Line("next", r.Next());
            Show.Line("next", r.Next(100));
            Show.Line("next", r.Next(-5, 6));
            Show.Line("next", r.Next(int.MinValue, int.MaxValue));
            Show.Line("next", r.NextDouble());
            byte[] some = new byte[60];
            r.NextBytes(some);
            Show.Line("bytes", Text(some));
        }
    }

    public static void Run()
    {
        Paths();
        Directories();
        Files();
        Streams();
        Builders();
        Dates();
        Randoms();
    }
}
