using System.Text;
using Sevm.Format;

namespace Sevm.Asm;

public sealed record Diagnostic(string File, int Line, int Column, string Code, string Message)
{
    public override string ToString() => Line > 0 ? $"{File}:{Line}:{Column}: error {Code}: {Message}" : $"{File}: error {Code}: {Message}";
}

public readonly record struct Token(string Text, int Column);

/// <summary>Code names start with a dot in the source; the dot is not part of <c>Text</c>.</summary>
public readonly record struct Name(bool IsCode, string Text)
{
    public override string ToString() => IsCode ? "." + Text : Text;
}

/// <summary>Reported at a column of the current line; the assembler continues with the next line.</summary>
public sealed class AsmException(string code, int column, string message) : Exception(message)
{
    public string Code { get; } = code;
    public int Column { get; } = column;
}

/// <summary>Splits lines into words. Quoted parts belong to the word they touch.</summary>
public static class Lexer
{
    public static List<Token> Split(string line)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < line.Length)
        {
            if (char.IsWhiteSpace(line[i]))
            {
                i++;
                continue;
            }
            if (line[i] == ';')
                break;
            int start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != ';')
            {
                if (line[i] is '"' or '\'')
                {
                    int open = i;
                    char quote = line[i++];
                    while (i < line.Length && line[i] != quote)
                        i += line[i] == '\\' ? 2 : 1;
                    if (i >= line.Length)
                        throw new AsmException("ASM001", open + 1, "missing closing quote");
                }
                i++;
            }
            tokens.Add(new Token(line[start..i], start + 1));
        }
        return tokens;
    }

    /// <summary>Value of a text that starts and ends with a quote.</summary>
    public static byte[] Unquote(Token t, int start)
    {
        string s = t.Text;
        if (s.Length - start < 2 || s[start] is not ('"' or '\'') || s[^1] != s[start])
            throw new AsmException("ASM004", t.Column, $"expected a quoted text, found {s}");
        var bytes = new List<byte>();
        int i = start + 1, end = s.Length - 1;
        while (i < end)
        {
            if (s[i] == s[start])
                throw new AsmException("ASM001", t.Column + i, "unexpected text after the closing quote");
            if (s[i] != '\\')
            {
                int n = char.IsHighSurrogate(s[i]) && i + 1 < end ? 2 : 1;
                bytes.AddRange(Encoding.UTF8.GetBytes(s[i..(i + n)]));
                i += n;
                continue;
            }
            char c = i + 1 < end ? s[i + 1] : '\0';
            i += 2;
            if (c == 'x' && i + 2 <= end && byte.TryParse(s.AsSpan(i, 2), System.Globalization.NumberStyles.AllowHexSpecifier, null, out byte b))
            {
                bytes.Add(b);
                i += 2;
                continue;
            }
            bytes.Add(c switch
            {
                'n' => (byte)'\n',
                'r' => (byte)'\r',
                't' => (byte)'\t',
                '0' => 0,
                '\\' or '"' or '\'' => (byte)c,
                _ => throw new AsmException("ASM001", t.Column + i - 2, "invalid escape sequence")
            });
        }
        return [.. bytes];
    }

    public static string UnquoteText(Token t, int start = 0)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(Unquote(t, start));
        }
        catch (DecoderFallbackException)
        {
            throw new AsmException("ASM001", t.Column, "the text is not valid UTF-8");
        }
    }

    public static Name Name(Token t)
    {
        string s = t.Text;
        bool code = s.StartsWith('.');
        int start = code ? 1 : 0;
        if (s.Length > start && s[start] == '\'')
        {
            string quoted = UnquoteText(t, start);
            if (quoted.Length == 0 || quoted.Contains('\0'))
                throw new AsmException("ASM004", t.Column, "invalid name");
            return new Name(code, quoted);
        }
        if (s.Length == start || !s.All(AsmText.IsNameChar) || (!code && (char.IsDigit(s[0]) || s[0] is '$' or '@' or '-')))
            throw new AsmException("ASM004", t.Column, $"expected a name, found {s}");
        return new Name(code, s[start..]);
    }
}
