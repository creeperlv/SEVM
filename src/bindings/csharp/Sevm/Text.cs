using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Sevm;

internal static unsafe class Text
{
    /// <summary>UTF-8 with a NUL at the end.</summary>
    public static byte[] ToNative(string text)
    {
        if (text == null)
            throw new ArgumentNullException(nameof(text));
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, 0, text.Length, bytes, 0);
        return bytes;
    }

    public static string FromNative(byte* text)
    {
        int length = 0;
        while (text[length] != 0)
            length++;
        return Encoding.UTF8.GetString(text, length);
    }

    public static byte[] Copy(void* from, nuint length)
    {
        var bytes = new byte[checked((int)length)];
        Marshal.Copy((IntPtr)from, bytes, 0, bytes.Length);
        return bytes;
    }
}
