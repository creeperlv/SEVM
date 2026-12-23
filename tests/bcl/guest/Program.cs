// Runs in sevm-urt, and in hosts in C, C++ and C#, with the same files: / is a directory of the host,
// /tmp and /packed are other file systems.
//; options: --root|.|--memory|/tmp|--memory|/packed
//; args: one|two words
//; file: test|from the host
//; in: a line
//; in: the rest
//; out: 2 two words
//; out: from the host
//; out: / /notes
//; out: /notes/1.txt=first
//; out: /notes/deep
//; out: notes packed test tmp
//; out: False False False
//; out: /b /a/c /notes /
//; out: written in /tmp and moved
//; out: 20000 bytes, 0 differences
//; out: 19995 appended
//; out: a line|the rest
//; out: value
//; out: done
//; expect: exit 5
using System;
using System.IO;
using System.Text;

public static class Program
{
    private static string Names(string directory)
    {
        string[] names = Directory.GetFileSystemEntries(directory);
        for (int i = 0; i < names.Length; i++)
            for (int k = i; k > 0 && string.CompareOrdinal(names[k - 1], names[k]) > 0; k--)
            {
                string s = names[k];
                names[k] = names[k - 1];
                names[k - 1] = s;
            }
        for (int i = 0; i < names.Length; i++)
            names[i] = Path.GetFileName(names[i]);
        return string.Join(" ", names);
    }

    public static int Main(string[] args)
    {
        Console.WriteLine(args.Length.ToString() + " " + args[1]);
        Console.Write(File.ReadAllText("/test"));

        /* Paths and directories */
        string before = Directory.GetCurrentDirectory();
        Directory.CreateDirectory("notes/deep");
        Environment.CurrentDirectory = "notes";
        Console.WriteLine(before + " " + Environment.CurrentDirectory);
        File.WriteAllText("1.txt", "first");
        Console.WriteLine("/notes/1.txt=" + File.ReadAllText("/notes/../../notes/./1.txt"));
        Console.WriteLine(Directory.GetDirectories("/notes")[0]);
        Console.WriteLine(Names("/"));
        Console.WriteLine(File.Exists("/etc/passwd").ToString() + " " + File.Exists("C:\\Windows\\win.ini").ToString() + " "
            + Directory.Exists("../../../..//Windows").ToString());
        Console.WriteLine(Path.GetFullPath("../b") + " " + Path.GetFullPath("/a/x/../c") + " " + Path.GetFullPath(".") + " " + Path.GetFullPath("/.."));

        /* From one file system to another */
        File.WriteAllText("/tmp/x", "written in /tmp and moved");
        File.Move("/tmp/x", "x");
        Console.WriteLine(File.ReadAllText("/notes/x") + (File.Exists("/tmp/x") ? " wrongly" : ""));

        /* A larger file, in pieces of different sizes */
        byte[] data = new byte[20000];
        new Random(5).NextBytes(data);
        FileStream f = File.Create("/packed/data");
        for (int i = 0, n = 1; i < data.Length; i += n, n = n * 2 % 1777 + 1)
            f.Write(data, i, Math.Min(n, data.Length - i));
        f.Close();
        byte[] back = File.ReadAllBytes("/packed/data");
        int differences = 0;
        for (int i = 0; i < data.Length; i++)
            if (back[i] != data[i])
                differences++;
        Console.WriteLine(back.Length.ToString() + " bytes, " + differences.ToString() + " differences");
        StringBuilder text = new StringBuilder();
        text.Append('x', 19995);
        File.WriteAllText("/packed/data", text.ToString());
        StreamWriter w = File.AppendText("/packed/data");
        w.WriteLine();
        w.Write("appended");
        w.Close();
        StreamReader r = File.OpenText("/packed/data");
        Console.Write(r.ReadLine().Length);
        Console.WriteLine(" " + r.ReadToEnd());
        r.Close();

        Console.WriteLine(Console.ReadLine() + "|" + Console.In.ReadToEnd().Trim());
        Environment.SetEnvironmentVariable("GUEST", "value");
        Console.WriteLine(Environment.GetEnvironmentVariable("GUEST"));

        Directory.SetCurrentDirectory("/");
        Directory.Delete("/notes", true);
        File.Delete("/packed/data");
        Console.WriteLine(Directory.Exists("notes") ? "not deleted" : "done");
        return 5;
    }
}
