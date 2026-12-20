// Copies standard input to standard output, line by line.
//; in: first line
//; in:   second, with ; and ünïcödé
//; in: last
//; out: first line
//; out:   second, with ; and ünïcödé
//; out: last
//; expect: exit 0
using libc;

public static class Program
{
    public static int Main()
    {
        byte[] line = new byte[256];
        int length = 0, c;
        do
        {
            c = stdio.fgetc(stdio.stdin);
            if (c != stdio.EOF)
                line[length++] = (byte)c;
            /* Not only when the buffer is full, so that each line comes back at once. */
            if (c == '\n' || c == stdio.EOF || length == line.Length)
            {
                if (stdio.fwrite(line, 1, (ulong)length, stdio.stdout) != (ulong)length)
                    return 1;
                length = 0;
            }
        }
        while (c != stdio.EOF);
        return 0;
    }
}
