using System;
using System.IO;
using System.Text;

/* Exceptions of the library, and what still works after them. */
public static class Failures
{
    public static int zero;

    private class Broken : Stream
    {
        public bool Closed;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new AppException(count > 0 ? 1 : 0);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new AppException(count);
        protected override void Dispose(bool disposing) => Closed = true;
    }

    /* Those with the message of .NET */
    private static object Same(int what)
    {
        string none = null;
        switch (what)
        {
            case 0: return int.Parse("5x");
            case 1: return int.Parse("");
            case 2: return int.Parse(none);
            case 3: return int.Parse("2147483648");
            case 4: return uint.Parse("-1");
            case 5: return long.Parse("9223372036854775808");
            case 6: return ulong.Parse("18446744073709551616");
            case 7: return short.Parse("32768");
            case 8: return ushort.Parse("65536");
            case 9: return sbyte.Parse("128");
            case 10: return byte.Parse("256");
            case 11: return bool.Parse("yes");
            case 12: return bool.Parse(none);
            case 13: return Math.Abs(int.MinValue + zero);
            case 14: return Math.Abs(long.MinValue + zero);
            case 15: return ((IComparable)5).CompareTo("5");
            case 16: return ((IComparable)true).CompareTo(1);
            case 17: return "abc".Replace("", "x");
            case 18: return "abc".IndexOf(none);
            case 19: return "abc".StartsWith(none);
            case 20: return "abc".Replace(none, "x");
            case 21: return string.Join("x", (string[])null);
            case 22: return new DateTime(2023, 2, 29);
            case 23: return new DateTime(2023, 2, 28, 24, 0, 0);
            case 24: return File.ReadAllText(null);
            case 25: return Path.Combine("a", null);
            case 27: return new StreamReader((Stream)null);
            case 28: return new StringReader(null);
            case 29: { var s = new MemoryStream(); s.Close(); return s.Length; }
            case 30: { var s = new MemoryStream(new byte[2]); s.Write(new byte[3], 0, 3); return s; }
            case 31: return new MemoryStream().Seek(-1, SeekOrigin.Begin);
            case 32: File.WriteAllLines("failures.txt", null); return 0;
            case 33: Environment.SetEnvironmentVariable(null, "x"); return 0;
            case 34: return TimeSpan.FromSeconds(double.NaN);
            case 35: return TimeSpan.FromDays(1e300);
            default: return null;
        }
    }

    /* Those with another message */
    private static object Other(int what)
    {
        switch (what)
        {
            case 0: return "abc".Substring(4);
            case 1: return "abc".Substring(-1);
            case 2: return "abc".Substring(1, 3);
            case 5: return new string('x', -1);
            case 6: return new StringBuilder(-1);
            case 7: return new StringBuilder("abc").Remove(1, 5);
            case 8: return new StringBuilder("abc").Insert(4, "x");
            case 9: return new Random(1).Next(-1);
            case 10: return new Random(1).Next(2, 1);
            case 11: return new DateTime(-1L);
            case 12: return new DateTime(9999, 12, 31).AddDays(1);
            case 13: return DateTime.DaysInMonth(2000, 13);
            case 14: return new DateTime(2000, 1, 1).ToString("%");
            case 15: return Path.GetFullPath(""); /* .NET has another message on each system */
            case 20: return File.ReadAllText("none.txt");
            case 21: return File.ReadAllText("none/none.txt");
            case 22: return File.ReadAllBytes("failures");
            case 23: File.WriteAllText("none/x", "x"); return 0;
            case 24: File.Delete("none.txt"); return 0;
            case 25: File.Delete("none/none.txt"); return 0;
            case 26: File.Copy("failures/a", "failures/b"); return 0;
            case 27: File.Copy("none", "failures/c"); return 0;
            case 28: File.Move("failures/a", "failures/b"); return 0;
            case 29: File.Move("none", "failures/c"); return 0;
            case 30: File.Move("failures/a", "none/a"); return 0;
            case 31: return new FileStream("failures/a", FileMode.CreateNew);
            case 32: return new FileStream("failures/a", FileMode.Append, FileAccess.Read);
            case 33: return new FileStream("failures/a", (FileMode)9);
            case 34: Directory.Delete("none"); return 0;
            case 35: Directory.Delete("failures"); return 0;
            case 36: return Directory.GetFiles("none");
            case 37: Directory.SetCurrentDirectory("none"); return 0;
            case 38: Directory.Move("none", "none2"); return 0;
            case 39: Directory.Move("failures", "failures"); return 0;
            case 40: Directory.CreateDirectory("failures/a"); return 0;
            case 41: File.SetLastWriteTimeUtc("none.txt", new DateTime(2000, 1, 1)); return 0;
            case 42: { FileStream s = File.OpenRead("failures/a"); s.Close(); return s.ReadByte(); }
            case 43: using (FileStream s = File.OpenRead("failures/a")) { s.WriteByte(1); return 0; }
            case 44: using (FileStream s = File.OpenWrite("failures/a")) return s.ReadByte();
            case 45: using (FileStream s = File.OpenRead("failures/a")) return s.Read(new byte[4], 3, 2);
            case 46: using (FileStream s = File.OpenRead("failures/a")) return s.Read(null, 0, 0);
            case 47: { var w = new StreamWriter(new MemoryStream()); w.Close(); w.Write("x"); w.Flush(); return 0; }
            case 48: new Broken().CopyTo(new MemoryStream()); return 0;
            default: return null;
        }
    }

    private static string TypeOf(Exception e)
    {
        string text = e.ToString();
        return text.Substring(0, text.IndexOf(':'));
    }

    private static void All()
    {
        for (int i = 0; i <= 35; i++)
        {
            try { Show.Line("same", Same(i) == null ? "null" : "no exception"); }
            catch (Exception e) { Show.Line("same " + i.ToString() + " " + TypeOf(e), e.Message); }
        }
        for (int i = 0; i <= 48; i++)
        {
            try { Show.Line("other " + i.ToString(), Other(i) == null ? "null" : "no exception"); }
            catch (ArgumentException e) { Show.Line("other " + i.ToString() + " " + TypeOf(e), e.ParamName); }
            catch (Exception e) { Show.Line("other " + i.ToString(), TypeOf(e)); }
        }
    }

    private static void Classes()
    {
        try { File.ReadAllText("none.txt"); }
        catch (FileNotFoundException e) { Show.Line("name", Path.GetFileName(e.FileName)); }
        try { File.ReadAllText("none/none.txt"); }
        catch (IOException) { Show.Line("base", "IOException"); }
        try { int.Parse("99999999999"); }
        catch (ArithmeticException) { Show.Line("base", "ArithmeticException"); }
        Show.Line("actual", new ArgumentOutOfRangeException("n", 5, "wrong").Message.Replace("\r", ""));
        Show.Line("actual", new ArgumentOutOfRangeException("n", null, "wrong").Message);
        Show.Line("disposed", new ObjectDisposedException("thing").ObjectName);
        Show.Line("disposed", new ObjectDisposedException(null, "text").Message);
        Show.Line("defaults", new IOException().Message + new FileNotFoundException().Message + new DirectoryNotFoundException().Message
            + new PathTooLongException().Message + new UnauthorizedAccessException().Message + new DllNotFoundException().Message
            + new EntryPointNotFoundException().Message + new TypeLoadException().Message);
    }

    /* More often than a process can have open files */
    private static void Leaks()
    {
        int caught = 0;
        for (int i = 0; i < 1100; i++)
        {
            try { File.Copy("failures/a", "failures/b"); }
            catch (IOException) { caught++; }
            try
            {
                using (var r = new StreamReader("failures/a"))
                    caught += int.Parse(r.ReadToEnd());
            }
            catch (FormatException) { caught++; }
        }
        Show.Line("caught", caught);
    }

    private static void Afterwards()
    {
        using (FileStream s = File.OpenRead("failures/a"))
        {
            try { s.WriteByte(1); } catch (NotSupportedException) { }
            Show.Line("read", s.ReadByte());
        }
        var b = new StringBuilder("abc");
        try { b.Insert(9, "x"); } catch (ArgumentOutOfRangeException) { }
        Show.Line("builder", b.Append("d").ToString());
        var m = new MemoryStream(new byte[2]);
        m.WriteByte(1);
        try { m.Write(new byte[3], 0, 3); } catch (NotSupportedException) { }
        Show.Line("memory", m.Position * 10 + m.Length);

        /* The stream closes even if the rest of the text cannot be written. */
        var broken = new Broken();
        var w = new StreamWriter(broken);
        w.Write("12345");
        try { w.Close(); } catch (AppException e) { Show.Line("writer", e.Code); }
        Show.Line("closed", broken.Closed);
        w.Close();
    }

    public static void Run()
    {
        if (Directory.Exists("failures"))
            Directory.Delete("failures", true);
        Directory.CreateDirectory("failures");
        File.WriteAllText("failures/a", "text a");
        File.WriteAllText("failures/b", "text b");
        All();
        Classes();
        Leaks();
        Afterwards();
        Show.Line("left", File.ReadAllText("failures/a") + File.ReadAllText("failures/b"));
        Directory.Delete("failures", true);
    }
}
