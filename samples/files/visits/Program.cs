// An ordinary .NET program. It does not know where its files really are.
//; args: Ada
//; file: test|visit 1: Grace
//; out: 2 visits, the last one by Ada
//; out: 40000 bytes in /packed/report.txt
//; out: / has 2 directories and 1 file
//; expect: exit 0
using System;
using System.IO;
using System.Text;

public static class Program
{
    public static int Main(string[] args)
    {
        string name = args.Length > 0 ? args[0] : "somebody";
        int visits = 1;
        if (File.Exists("/test"))
            visits += File.ReadAllLines("/test").Length;
        File.AppendAllText("/test", "visit " + visits.ToString() + ": " + name + "\n");
        Console.WriteLine(visits.ToString() + " visits, the last one by " + name);

        StringBuilder report = new StringBuilder();
        for (int i = 0; i < 4000; i++)
            report.Append("same line\n");
        File.WriteAllText("/tmp/report.txt", report.ToString());
        File.Move("/tmp/report.txt", "/packed/report.txt", true);
        Console.WriteLine(File.ReadAllText("/packed/report.txt").Length.ToString() + " bytes in /packed/report.txt");

        Console.WriteLine("/ has " + Directory.GetDirectories("/").Length.ToString() + " directories and "
            + Directory.GetFiles("/").Length.ToString() + " file");
        return 0;
    }
}
