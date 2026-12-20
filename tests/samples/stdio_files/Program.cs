// The four syscalls of samples/stdio with real files.
//; file: old.txt|old
//; out: missing file: null
//; out: wrong mode: null
//; out: read from stdout: null
//; out: elements: 4
//; out: closed: 0
//; out: whole elements: 3
//; out: at the end: 0
//; out: bytes: 0 1 255 10 13 5 6 7 8 9 10 11
//; out: write to a reader: 0
//; out: nothing: 0
//; out: old.txt: old/new/
//; out: after w: 120
//; err: cannot access 100 bytes
//; err: stdio::fread
//; err: Program::Main
//; expect: exit 1
using libc;

public static class Program
{
    private static void Show(string name, ulong value) => stdio.puts(name + ": " + value.ToString());
    private static void ShowOpen(string name, FILE file) => stdio.puts(name + (file == null ? ": null" : ": open"));

    private static void ShowText(string path)
    {
        FILE file = stdio.fopen(path, "r");
        string text = path + ": ";
        for (int c = stdio.fgetc(file); c != stdio.EOF; c = stdio.fgetc(file))
            if (c != '\r')
                text += (c == '\n' ? '/' : (char)c).ToString();
        stdio.puts(text);
        stdio.fclose(file);
    }

    public static int Main()
    {
        ShowOpen("missing file", stdio.fopen("missing.txt", "r"));
        ShowOpen("wrong mode", stdio.fopen("old.txt", "q"));
        ShowOpen("read from stdout", stdio.fopen("/dev/stdout", "r"));

        /* Binary data, in elements of 3 bytes. */
        byte[] data = { 0, 1, 255, 10, 13, 5, 6, 7, 8, 9, 10, 11 };
        FILE file = stdio.fopen("data.bin", "wb");
        Show("elements", stdio.fwrite(data, 3, 4, file));
        Show("closed", (ulong)stdio.fclose(file));

        byte[] copy = new byte[20];
        file = stdio.fopen("data.bin", "rb");
        Show("whole elements", stdio.fread(copy, 4, 5, file));
        Show("at the end", stdio.fread(copy, 1, 1, file));
        string bytes = "bytes:";
        for (int i = 0; i < data.Length; i++)
            bytes += " " + copy[i].ToString();
        stdio.puts(bytes);
        Show("write to a reader", stdio.fwrite(data, 1, 1, file));
        Show("nothing", stdio.fread(copy, 0, 5, file));
        stdio.fclose(file);

        file = stdio.fopen("old.txt", "a");
        stdio.fputs("new\n", file);
        stdio.fclose(file);
        ShowText("old.txt");

        file = stdio.fopen("old.txt", "w");
        stdio.fputs("x", file);
        stdio.fclose(file);
        file = stdio.fopen("old.txt", "r");
        Show("after w", (ulong)stdio.fgetc(file));

        /* More than the array can hold. The host must refuse it and report the error. */
        stdio.fread(copy, 1, 100, file);
        return 0;
    }
}
