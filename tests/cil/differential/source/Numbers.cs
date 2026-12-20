using System;

public static class Numbers
{
    private static byte byteField;
    private static sbyte sbyteField;
    private static short shortField;
    private static ushort ushortField;
    private static char charField;

    public static void Run()
    {
        Ints();
        Uints();
        Longs();
        Ulongs();
        Floats();
        Doubles();
        Small();
        Mixed();
        FromFloat();
    }

    private static void Ints()
    {
        int[] values = { 0, 1, -1, 7, -13, 255, 256, 32768, -32769, 65536, int.MaxValue, int.MinValue };
        for (int i = 0; i < values.Length; i++)
        {
            int a = values[i];
            Show.Line("int.not", ~a);
            Show.Line("int.shl", a << i);
            Show.Line("int.shr", a >> i);
            Show.Line("int.shlbig", a << (i + 60));
            Show.Line("int.neg", -a);
            Show.Line("int.sbyte", (sbyte)(sbyte)a);
            Show.Line("int.byte", (byte)(byte)a);
            Show.Line("int.short", (short)(short)a);
            Show.Line("int.ushort", (ushort)(ushort)a);
            Show.Line("int.char", (int)(char)a);
            Show.Line("int.int", (int)(int)a);
            Show.Line("int.uint", (uint)(uint)a);
            Show.Line("int.long", (long)(long)a);
            Show.Line("int.ulong", (ulong)(ulong)a);
            Show.Line("int.float", (float)a);
            Show.Line("int.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                int b = values[j];
                Show.Line("int.add", a + b);
                Show.Line("int.sub", a - b);
                Show.Line("int.mul", a * b);
                if (b != 0 && !(a == int.MinValue && b == -1))
                {
                    Show.Line("int.div", a / b);
                    Show.Line("int.mod", a % b);
                }
                Show.Line("int.and", a & b);
                Show.Line("int.or", a | b);
                Show.Line("int.xor", a ^ b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("int.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("int.branch", n);
            }
        }
    }

    private static void Uints()
    {
        uint[] values = { 0, 1, 7, 255, 256, 32768, 65536, 2147483648, uint.MaxValue };
        for (int i = 0; i < values.Length; i++)
        {
            uint a = values[i];
            Show.Line("uint.not", ~a);
            Show.Line("uint.shl", a << i);
            Show.Line("uint.shr", a >> i);
            Show.Line("uint.shlbig", a << (i + 60));
            Show.Line("uint.neg", -a);
            Show.Line("uint.sbyte", (sbyte)(sbyte)a);
            Show.Line("uint.byte", (byte)(byte)a);
            Show.Line("uint.short", (short)(short)a);
            Show.Line("uint.ushort", (ushort)(ushort)a);
            Show.Line("uint.char", (int)(char)a);
            Show.Line("uint.int", (int)(int)a);
            Show.Line("uint.uint", (uint)(uint)a);
            Show.Line("uint.long", (long)(long)a);
            Show.Line("uint.ulong", (ulong)(ulong)a);
            Show.Line("uint.float", (float)a);
            Show.Line("uint.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                uint b = values[j];
                Show.Line("uint.add", a + b);
                Show.Line("uint.sub", a - b);
                Show.Line("uint.mul", a * b);
                if (b != 0)
                {
                    Show.Line("uint.div", a / b);
                    Show.Line("uint.mod", a % b);
                }
                Show.Line("uint.and", a & b);
                Show.Line("uint.or", a | b);
                Show.Line("uint.xor", a ^ b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("uint.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("uint.branch", n);
            }
        }
    }

    private static void Longs()
    {
        long[] values = { 0, 1, -1, 7, -13, 255, 65536, 2147483648, -2147483649, 4294967296, long.MaxValue, long.MinValue };
        for (int i = 0; i < values.Length; i++)
        {
            long a = values[i];
            Show.Line("long.not", ~a);
            Show.Line("long.shl", a << i);
            Show.Line("long.shr", a >> i);
            Show.Line("long.shlbig", a << (i + 60));
            Show.Line("long.neg", -a);
            Show.Line("long.sbyte", (sbyte)(sbyte)a);
            Show.Line("long.byte", (byte)(byte)a);
            Show.Line("long.short", (short)(short)a);
            Show.Line("long.ushort", (ushort)(ushort)a);
            Show.Line("long.char", (int)(char)a);
            Show.Line("long.int", (int)(int)a);
            Show.Line("long.uint", (uint)(uint)a);
            Show.Line("long.long", (long)(long)a);
            Show.Line("long.ulong", (ulong)(ulong)a);
            Show.Line("long.float", (float)a);
            Show.Line("long.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                long b = values[j];
                Show.Line("long.add", a + b);
                Show.Line("long.sub", a - b);
                Show.Line("long.mul", a * b);
                if (b != 0 && !(a == long.MinValue && b == -1))
                {
                    Show.Line("long.div", a / b);
                    Show.Line("long.mod", a % b);
                }
                Show.Line("long.and", a & b);
                Show.Line("long.or", a | b);
                Show.Line("long.xor", a ^ b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("long.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("long.branch", n);
            }
        }
    }

    private static void Ulongs()
    {
        ulong[] values = { 0, 1, 7, 255, 65536, 4294967296, 9223372036854775808, ulong.MaxValue };
        for (int i = 0; i < values.Length; i++)
        {
            ulong a = values[i];
            Show.Line("ulong.not", ~a);
            Show.Line("ulong.shl", a << i);
            Show.Line("ulong.shr", a >> i);
            Show.Line("ulong.shlbig", a << (i + 60));
            Show.Line("ulong.sbyte", (sbyte)(sbyte)a);
            Show.Line("ulong.byte", (byte)(byte)a);
            Show.Line("ulong.short", (short)(short)a);
            Show.Line("ulong.ushort", (ushort)(ushort)a);
            Show.Line("ulong.char", (int)(char)a);
            Show.Line("ulong.int", (int)(int)a);
            Show.Line("ulong.uint", (uint)(uint)a);
            Show.Line("ulong.long", (long)(long)a);
            Show.Line("ulong.ulong", (ulong)(ulong)a);
            Show.Line("ulong.float", (float)a);
            Show.Line("ulong.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                ulong b = values[j];
                Show.Line("ulong.add", a + b);
                Show.Line("ulong.sub", a - b);
                Show.Line("ulong.mul", a * b);
                if (b != 0)
                {
                    Show.Line("ulong.div", a / b);
                    Show.Line("ulong.mod", a % b);
                }
                Show.Line("ulong.and", a & b);
                Show.Line("ulong.or", a | b);
                Show.Line("ulong.xor", a ^ b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("ulong.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("ulong.branch", n);
            }
        }
    }

    private static void Floats()
    {
        float[] values = { 0f, -0f, 1f, -1f, 0.1f, 3.5f, -2.5f, 1e30f, 1e-30f, float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
        for (int i = 0; i < values.Length; i++)
        {
            float a = values[i];
            Show.Line("float.neg", -a);
            Show.Line("float.float", (float)a);
            Show.Line("float.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                float b = values[j];
                Show.Line("float.add", a + b);
                Show.Line("float.sub", a - b);
                Show.Line("float.mul", a * b);
                Show.Line("float.div", a / b);
                Show.Line("float.mod", a % b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("float.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("float.branch", n);
            }
        }
    }

    private static void Doubles()
    {
        double[] values = { 0.0, -0.0, 1, -1, 0.1, 3.5, -2.5, 1e300, 1e-300, double.MaxValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
        for (int i = 0; i < values.Length; i++)
        {
            double a = values[i];
            Show.Line("double.neg", -a);
            Show.Line("double.float", (float)a);
            Show.Line("double.double", (double)a);
            for (int j = 0; j < values.Length; j++)
            {
                double b = values[j];
                Show.Line("double.add", a + b);
                Show.Line("double.sub", a - b);
                Show.Line("double.mul", a * b);
                Show.Line("double.div", a / b);
                Show.Line("double.mod", a % b);
                bool lt = a < b, le = a <= b, gt = a > b, ge = a >= b, eq = a == b, ne = a != b;
                Show.Line("double.cmp", (lt ? 1 : 0) + (le ? 2 : 0) + (gt ? 4 : 0) + (ge ? 8 : 0) + (eq ? 16 : 0) + (ne ? 32 : 0));
                int n = 0;
                if (a < b) n += 1;
                if (a <= b) n += 2;
                if (a > b) n += 4;
                if (a >= b) n += 8;
                if (a == b) n += 16;
                if (a != b) n += 32;
                if (!(a < b)) n += 64;
                if (!(a <= b)) n += 128;
                if (!(a > b)) n += 256;
                if (!(a >= b)) n += 512;
                bool notLess = !(a < b), notGreater = !(a > b);
                if (notLess) n += 1024;
                if (notGreater) n += 2048;
                Show.Line("double.branch", n);
            }
        }
    }

    /* CIL computes in 32 bits; values of small types must be cut to size. */
    private static int ByteArgument(byte b, sbyte s, short h, ushort u, char c)
    {
        b += 200;
        s += 100;
        h += 30000;
        u -= 1000;
        c--;
        return b + s + h + u + c;
    }

    private static byte ReturnByte(int v) => (byte)v;
    private static sbyte ReturnSbyte(int v) => (sbyte)v;
    private static short ReturnShort(int v) => (short)v;
    private static char ReturnChar(int v) => (char)v;

    private static void Small()
    {
        byte b = 250;
        sbyte s = 120;
        short h = 32760;
        ushort u = 65530;
        char c = 'z';
        for (int i = 0; i < 20; i++)
        {
            b++;
            s++;
            h++;
            u++;
            c += (char)4000;
            byteField += b;
            sbyteField -= s;
            shortField *= h;
            shortField++;
            ushortField = (ushort)(ushortField * 31 + u);
            charField ^= c;
            Show.Line("small.byte", b);
            Show.Line("small.sbyte", s);
            Show.Line("small.short", h);
            Show.Line("small.ushort", u);
            Show.Line("small.char", (int)c);
            Show.Line("small.fields", byteField + sbyteField + shortField + ushortField + charField);
            Show.Line("small.args", ByteArgument(b, s, h, u, c));
            Show.Line("small.returns", ReturnByte(i * 77) + ReturnSbyte(i * 77) + ReturnShort(i * 7777) + ReturnChar(-i));
        }
        byte[] bytes = { 1, 200, 255 };
        bytes[0]--;
        bytes[0]--;
        bytes[1] += 100;
        bytes[2]++;
        Show.Line("small.elements", bytes[0] * 65536 + bytes[1] * 256 + bytes[2]);
        Show.Line("small.compare", b == (byte)(b + 256));
        Show.Line("small.shift", (byte)(b << 3) >> 1);
        long wide = (uint)(int)-h;
        Show.Line("small.zeroextend", wide);
        uint big = 4000000000;
        wide = big;
        Show.Line("small.uint", wide);
        wide = (int)big;
        Show.Line("small.int", wide);
        big += 1000000000;
        wide = big;
        Show.Line("small.wrap", wide);
        ulong big2 = (ulong)(int)-u;
        Show.Line("small.sign", big2);
    }

    private static void Mixed()
    {
        int i = -7;
        long l = 1234567890123;
        float f = 1.5f;
        double d = 2.25;
        uint u = 3000000000;
        Show.Line("mixed.1", i + l);
        Show.Line("mixed.2", i * f);
        Show.Line("mixed.3", f * d);
        Show.Line("mixed.4", l / d);
        Show.Line("mixed.5", u + i);
        Show.Line("mixed.6", u * d);
        Show.Line("mixed.7", (float)u);
        Show.Line("mixed.8", (double)ulong.MaxValue);
        Show.Line("mixed.9", (float)ulong.MaxValue);
        Show.Line("mixed.10", u > i);
        Show.Line("mixed.11", l < f);
        Show.Line("mixed.12", (i & 0xFF) | (int)(l >> 8));
        d += i;
        f -= i;
        Show.Line("mixed.13", d);
        Show.Line("mixed.14", f);
        Show.Line("mixed.15", float.IsNaN(0f / (f - f)));
        Show.Line("mixed.16", double.IsInfinity(1 / (d - d)));
    }

    private static void FromFloat()
    {
        double[] values = { 0, 1.9, -1.9, 100.5, -100.5, 127, 255, 30000.7, 65535, 2000000000, 2147483647 };
        foreach (double d in values)
        {
            Show.Line("from.int", (int)d);
            Show.Line("from.long", (long)d);
            Show.Line("from.float", (float)d);
            Show.Line("from.longf", (long)(float)d);
            if (d >= 0)
            {
                Show.Line("from.uint", (uint)d);
                Show.Line("from.ulong", (ulong)d);
            }
            if (d > -100 && d <= 127)
                Show.Line("from.small", (sbyte)d * 1000 + (short)d);
        }
        Show.Line("from.4e9", (uint)4e9);
        double large = 1e19;
        Show.Line("from.1e19", (ulong)large);
    }
}
