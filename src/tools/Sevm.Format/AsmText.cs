using System.Globalization;
using System.Text;

namespace Sevm.Format;

/// <summary>Writes names, strings and bytes the way ASSEMBLY.md defines them.</summary>
public static class AsmText
{
    public static bool IsNameChar(char c) =>
        char.IsLetterOrDigit(c) || "_.$:<>(),[]`/-*&@".Contains(c);

    /// <summary>Source text of a data or library name.</summary>
    public static string Name(string name)
    {
        bool plain = name.Length > 0 && name.All(IsNameChar) && (char.IsLetter(name[0]) || name[0] is '_' or '<')
            && name[^1] != ':' && name is not ("_" or "align");
        return plain ? name : Quote(name);
    }

    /// <summary>Source text of a function name or label, with its leading dot.</summary>
    public static string Label(string name) =>
        "." + (name.Length > 0 && name.All(IsNameChar) && name[^1] != ':' ? name : Quote(name));

    private static string Quote(string name) => "'" + Escape(name).Replace("'", "\\'") + "'";

    public static string String(string text) => "\"" + Escape(text) + "\"";

    private static string Escape(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\0' => "\\0",
                '\\' => "\\\\",
                '"' => "\\\"",
                < ' ' or '\x7F' => $"\\x{(int)c:X2}",
                _ => c.ToString()
            });
        }
        return sb.ToString();
    }

    public static string Bytes(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder("x\"");
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
                sb.Append(' ');
            sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.Append('"').ToString();
    }

    /// <summary>A register value as the operands of `set`, after the mnemonic.</summary>
    public static string SetOperands(byte register, ulong value) =>
        (long)value is >= -0xFFFF and <= 0xFFFFFF ? $"set.int64 ${register} {(long)value}" : $"set.uint64 ${register} 0x{value:X}";
}
