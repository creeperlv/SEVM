using System.Threading;

namespace System.Text.RegularExpressions
{
    /// <summary>
    /// Runs a program. It goes back to the last choice when something does not match. The choices, and what to
    /// restore on the way back, are frames on a stack of its own, so a long text cannot exhaust the calls of the VM.
    /// </summary>
    internal sealed class Matcher
    {
        /* Frames have four numbers, the kind is the last one. */
        private const int Choice = 0; /* instruction, position */
        private const int Register = 1; /* register, value */
        private const int Captured = 2; /* group: remove its last capture */
        private const int Uncaptured = 3; /* group, capture */
        private const int Fewer = 4; /* instruction of the loop, first position, position */
        private const int More = 5; /* instruction of the loop, how many are left, position */

        private readonly Program program;
        private readonly int[] code;
        private readonly int[] registers;
        private int[] stack = new int[128];
        private int top;

        /* The captures. Each points to the one before it of its group. */
        private int[] captures = new int[48];
        private int captured;
        internal readonly int[] LastCapture;

        private string text;
        private int low, high, last;
        private long end;
        private int steps;

        internal Matcher(Program program, int groups)
        {
            this.program = program;
            code = program.Code;
            registers = new int[program.Registers];
            LastCapture = new int[groups];
        }

        internal int CaptureStart(int c) => captures[c * 3];
        internal int CaptureEnd(int c) => captures[c * 3 + 1];
        internal int CaptureBefore(int c) => captures[c * 3 + 2];

        internal void Forget() => text = null;

        /// <summary>Looks for a match in text[low..high]. `last` is where `\G` matches.</summary>
        internal bool Find(string text, int low, int high, int at, int last, bool backwards, long end)
        {
            this.text = text;
            this.low = low;
            this.high = high;
            this.last = last;
            this.end = end;
            int first = program.FirstByte;
            while (true)
            {
                if (first >= 0)
                {
                    while (at < high && text[at] != first)
                        at++;
                    if (at == high)
                        return false;
                }
                if (program.AtStart && at != low)
                    return false;
                if (Match(at))
                    return true;
                if (at == (backwards ? low : high))
                    return false;
                Read(ref at, backwards);
            }
        }

        private int Read(ref int at, bool backwards)
        {
            int size, c;
            if (backwards)
            {
                c = text[at - 1];
                if (c < 0x80)
                {
                    at--;
                    return c;
                }
                c = Unicode.DecodeBefore(text, at, out size);
                at -= size;
                return c;
            }
            c = text[at];
            if (c < 0x80)
            {
                at++;
                return c;
            }
            c = Unicode.Decode(text, at, out size);
            at += size;
            return c;
        }

        private void Push(int a, int b, int c, int kind)
        {
            if (top == stack.Length)
                Array.Resize(ref stack, top * 2);
            stack[top] = a;
            stack[top + 1] = b;
            stack[top + 2] = c;
            stack[top + 3] = kind;
            top += 4;
        }

        private void Set(int register, int value)
        {
            Push(register, registers[register], 0, Register);
            registers[register] = value;
        }

        private void Capture(int group, int start, int stop)
        {
            if (captured * 3 == captures.Length)
                Array.Resize(ref captures, captures.Length * 2);
            captures[captured * 3] = start;
            captures[captured * 3 + 1] = stop;
            captures[captured * 3 + 2] = LastCapture[group];
            LastCapture[group] = captured++;
            Push(group, 0, 0, Captured);
        }

        private void Undo()
        {
            int a = stack[top];
            switch (stack[top + 3])
            {
                case Register: registers[a] = stack[top + 1]; break;
                case Captured:
                    captured = LastCapture[a];
                    LastCapture[a] = captures[captured * 3 + 2];
                    break;
                case Uncaptured: LastCapture[a] = stack[top + 1]; break;
            }
        }

        /* Forgets the choices since then, but not what to restore. */
        private void Cut(int height)
        {
            int to = height;
            for (int i = height; i < top; i += 4)
            {
                int kind = stack[i + 3];
                if (kind != Register && kind != Captured && kind != Uncaptured)
                    continue;
                stack[to] = stack[i];
                stack[to + 1] = stack[i + 1];
                stack[to + 3] = kind;
                to += 4;
            }
            top = to;
        }

        private bool Test(int op, int operand, int c)
        {
            switch ((Op)(op & 0xFF))
            {
                case Op.Char: return c == operand;
                case Op.CharIgnoreCase: return Unicode.ToLower(c) == operand;
                case Op.Any: return c != '\n';
                case Op.All: return true;
                default: return program.Sets[operand].Contains(c);
            }
        }

        private bool IsText(string part, ref int at, bool backwards)
        {
            int start = backwards ? at - part.Length : at;
            if (start < low || start + part.Length > high)
                return false;
            for (int i = 0; i < part.Length; i++)
                if (text[start + i] != part[i])
                    return false;
            at = backwards ? start : start + part.Length;
            return true;
        }

        private bool IsReference(int op, int group, ref int at)
        {
            int c = LastCapture[group];
            if (c < 0)
                return (op & Program.Ecma) != 0;
            bool backwards = (op & Program.Backwards) != 0, ignore = (op & Program.IgnoreCase) != 0;
            int from = CaptureStart(c), to = CaptureEnd(c), p = at, limit = backwards ? low : high;
            while (from < to)
            {
                if (p == limit)
                    return false;
                int a = backwards ? Read(ref to, true) : Read(ref from, false), b = Read(ref p, backwards);
                if (a != b && !(ignore && Unicode.ToLower(a) == Unicode.ToLower(b)))
                    return false;
            }
            at = p;
            return true;
        }

        private bool IsWordAt(int at, bool backwards, bool ecma)
        {
            if (at == (backwards ? low : high))
                return false;
            int c = Read(ref at, backwards);
            return CharSet.IsWord(c, ecma) || (!ecma && (c == 0x200C || c == 0x200D));
        }

        /* The removed capture ends where the new one begins, as in .NET. */
        private void Balance(int group, int other, int start, int stop)
        {
            int c = LastCapture[other], from = CaptureStart(c), to = CaptureEnd(c);
            Push(other, c, 0, Uncaptured);
            LastCapture[other] = CaptureBefore(c);
            if (group < 0)
                return;
            if (start >= to)
            {
                stop = start;
                start = to;
            }
            else if (stop <= from)
            {
                start = from;
            }
            else
            {
                if (stop > to)
                    stop = to;
                if (from > start)
                    start = from;
            }
            Capture(group, start, stop);
        }

        private bool Match(int at)
        {
            int pc = 0;
            top = captured = 0;
            for (int i = 0; i < LastCapture.Length; i++)
                LastCapture[i] = -1;
            while (true)
            {
                int op = code[pc], r;
                bool ok = true, backwards = (op & Program.Backwards) != 0;
                switch ((Op)(op & 0xFF))
                {
                    case Op.Match: return true;
                    case Op.Text:
                        ok = IsText(program.Texts[code[pc + 1]], ref at, backwards);
                        pc += 2;
                        break;
                    case Op.Char:
                    case Op.CharIgnoreCase:
                    case Op.Any:
                    case Op.All:
                    case Op.Set:
                        int limit = backwards ? low : high;
                        if ((op & (Program.Greedy | Program.Lazy)) == 0)
                        {
                            ok = at != limit && Test(op, code[pc + 1], Read(ref at, backwards));
                            pc += 2;
                            break;
                        }
                        int min = code[pc + 2], left = code[pc + 3], n = 0, first = at;
                        if ((op & Program.Lazy) != 0)
                            left = min;
                        while (n < left && at != limit)
                        {
                            int p = at;
                            if (!Test(op, code[pc + 1], Read(ref p, backwards)))
                                break;
                            at = p;
                            if (++n == min)
                                first = at;
                        }
                        ok = n >= min;
                        if (ok && (op & Program.Lazy) != 0)
                        {
                            if (code[pc + 3] > min)
                                Push(pc, code[pc + 3] - min, at, More);
                        }
                        else if (ok && at != first)
                        {
                            Push(pc, first, at, Fewer);
                        }
                        pc += 4;
                        break;
                    case Op.Jump:
                        pc = code[pc + 1];
                        break;
                    case Op.Split:
                        Push(code[pc + 1], at, 0, Choice);
                        pc += 2;
                        break;
                    case Op.SplitLater:
                        Push(pc + 2, at, 0, Choice);
                        pc = code[pc + 1];
                        break;
                    case Op.CountStart:
                        r = code[pc + 1];
                        Set(r, 0);
                        Set(r + 1, -1);
                        pc += 2;
                        break;
                    case Op.Loop:
                        r = code[pc + 1];
                        n = registers[r];
                        if (n >= code[pc + 2])
                        {
                            if (at == registers[r + 1] || n >= code[pc + 3])
                            {
                                pc = code[pc + 4];
                                break;
                            }
                            Push(code[pc + 4], at, 0, Choice);
                        }
                        Set(r, n + 1);
                        Set(r + 1, at);
                        pc += 5;
                        break;
                    case Op.LazyLoop:
                        r = code[pc + 1];
                        n = registers[r];
                        if (n >= code[pc + 2])
                        {
                            if (at != registers[r + 1] && n < code[pc + 3])
                                Push(pc + 5, at, 0, Choice);
                            pc = code[pc + 4];
                            break;
                        }
                        pc += 5;
                        break;
                    case Op.LazyEnter:
                        r = code[pc + 1];
                        Set(r, registers[r] + 1);
                        Set(r + 1, at);
                        pc += 2;
                        break;
                    case Op.Save:
                        Set(code[pc + 1], at);
                        pc += 2;
                        break;
                    case Op.Capture:
                        r = registers[code[pc + 1]];
                        int start = r < at ? r : at, stop = r < at ? at : r, group = code[pc + 2], other = code[pc + 3];
                        if (other < 0)
                            Capture(group, start, stop);
                        else if (LastCapture[other] >= 0)
                            Balance(group, other, start, stop);
                        else
                            ok = false;
                        pc += 4;
                        break;
                    case Op.Mark:
                        /* The height is the one before the two values are saved, so that they are restored too. */
                        r = top;
                        Set(code[pc + 1], r);
                        Set(code[pc + 1] + 1, at);
                        pc += 2;
                        break;
                    case Op.Cut:
                        Cut(registers[code[pc + 1]]);
                        pc += 2;
                        break;
                    case Op.CutBack:
                        at = registers[code[pc + 1] + 1];
                        Cut(registers[code[pc + 1]]);
                        pc += 2;
                        break;
                    case Op.Unwind:
                        r = registers[code[pc + 1]];
                        while (top > r)
                        {
                            top -= 4;
                            Undo();
                        }
                        ok = false;
                        break;
                    case Op.Reference:
                        ok = IsReference(op, code[pc + 1], ref at);
                        pc += 2;
                        break;
                    case Op.IfGroup:
                        pc = LastCapture[code[pc + 1]] >= 0 ? pc + 3 : code[pc + 2];
                        break;
                    case Op.Start: ok = at == low; pc++; break;
                    case Op.End: ok = at == high; pc++; break;
                    case Op.EndOrNewLine: ok = at == high || (at == high - 1 && text[at] == '\n'); pc++; break;
                    case Op.LineStart: ok = at == low || text[at - 1] == '\n'; pc++; break;
                    case Op.LineEnd: ok = at == high || text[at] == '\n'; pc++; break;
                    case Op.Last: ok = at == last; pc++; break;
                    case Op.Boundary:
                    case Op.NotBoundary:
                        bool ecma = (op & Program.Ecma) != 0;
                        ok = (IsWordAt(at, true, ecma) != IsWordAt(at, false, ecma)) == ((Op)(op & 0xFF) == Op.Boundary);
                        pc++;
                        break;
                    default:
                        ok = false;
                        break;
                }
                if (end != 0 && (++steps & 0x3FF) == 0 && Clock.Now() > end)
                    throw new RegexMatchTimeoutException();
                if (ok)
                    continue;

                /* back to the last choice */
                while (true)
                {
                    if (top == 0)
                        return false;
                    top -= 4;
                    int kind = stack[top + 3];
                    if (kind == Choice)
                    {
                        pc = stack[top];
                        at = stack[top + 1];
                        break;
                    }
                    if (kind == Fewer)
                    {
                        pc = stack[top];
                        at = stack[top + 2];
                        int first = stack[top + 1];
                        bool forward = (code[pc] & Program.Backwards) == 0;
                        Read(ref at, forward);
                        if (forward && code[pc + 4] == (int)Op.Text)
                        {
                            /* only where the next text can begin */
                            char next = program.Texts[code[pc + 5]][0];
                            while (at > first && text[at] != next)
                                Read(ref at, true);
                        }
                        if (at != first)
                        {
                            stack[top + 2] = at;
                            top += 4;
                        }
                        pc += 4;
                        break;
                    }
                    if (kind == More)
                    {
                        pc = stack[top];
                        at = stack[top + 2];
                        backwards = (code[pc] & Program.Backwards) != 0;
                        if (at == (backwards ? low : high) || !Test(code[pc], code[pc + 1], Read(ref at, backwards)))
                            continue;
                        if (--stack[top + 1] > 0)
                        {
                            stack[top + 2] = at;
                            top += 4;
                        }
                        pc += 4;
                        break;
                    }
                    Undo();
                }
            }
        }
    }
}
