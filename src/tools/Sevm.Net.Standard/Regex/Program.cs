using System.Collections.Generic;

namespace System.Text.RegularExpressions
{
    internal enum Op
    {
        Match, Fail, Text, Char, CharIgnoreCase, Any, All, Set,
        Jump, Split, SplitLater, /* target. SplitLater goes to the target first */
        CountStart, Loop, LazyLoop, LazyEnter, /* register; and min, max, end */
        Save, Capture, /* register; and group, group to remove */
        Mark, Cut, CutBack, Unwind, /* register: the height of the stack, and the position after it */
        Reference, IfGroup,
        Start, End, EndOrNewLine, LineStart, LineEnd, Last, Boundary, NotBoundary
    }

    /// <summary>The instructions for the matcher. Groups have numbers without gaps here.</summary>
    internal sealed class Program
    {
        internal const int Backwards = 0x100, Greedy = 0x200, Lazy = 0x400, Ecma = 0x800, IgnoreCase = 0x1000;

        private readonly List<int> code = new List<int>();
        private readonly List<string> texts = new List<string>();
        private readonly List<CharSet> sets = new List<CharSet>();
        private readonly int[] groups;

        internal readonly int[] Code;
        internal readonly string[] Texts;
        internal readonly CharSet[] Sets;
        internal int Registers;
        internal readonly bool AtStart; /* it can only match at the start of the text */
        internal readonly int FirstByte = -1; /* every match begins with it */

        internal Program(Node root, int[] groups)
        {
            this.groups = groups;
            Emit(root);
            Put((int)Op.Match);
            Code = code.ToArray();
            Texts = texts.ToArray();
            Sets = sets.ToArray();
            /* 0: save the start of the match */
            if (root.Backwards)
                return;
            Op first = (Op)(Code[2] & 0xFF);
            if (first == Op.Start)
                AtStart = true;
            else if (Code[2] == (int)Op.Text)
                FirstByte = Texts[Code[3]][0];
        }

        private void Put(int a) => code.Add(a);

        private void Put(int a, int b)
        {
            code.Add(a);
            code.Add(b);
        }

        private int Slot(int group) => Array.BinarySearch(groups, group);
        private void Here(int hole) => code[hole] = code.Count;

        private int Hole()
        {
            code.Add(0);
            return code.Count - 1;
        }

        /* The instruction for one character, and its operand */
        private int One(Node n, out int operand)
        {
            int flag = n.Backwards ? Backwards : 0;
            operand = n.Value;
            if (n.Kind == NodeKind.Char)
                return flag | (int)(HasCase(n) ? Op.CharIgnoreCase : Op.Char);
            if (n.Kind != NodeKind.Set)
                return flag | (int)(n.Kind == NodeKind.Any ? Op.Any : Op.All);
            operand = sets.Count;
            sets.Add(n.Set);
            return flag | (int)Op.Set;
        }

        private static bool HasCase(Node n) => n.IgnoreCase && (n.Value >= 0x80 || Unicode.IsLetter(n.Value));
        private static bool IsExact(Node n) => n.Kind == NodeKind.Char && !HasCase(n) && Rune.IsValid(n.Value);

        private void Emit(Node n)
        {
            switch (n.Kind)
            {
                case NodeKind.Empty: return;
                case NodeKind.Sequence:
                    if (n.Children != null)
                        EmitSequence(n);
                    return;
                case NodeKind.Choice: EmitChoice(n); return;
                case NodeKind.Loop: EmitLoop(n); return;
                case NodeKind.Capture:
                    int start = Registers++;
                    Put((int)Op.Save, start);
                    Emit(n.Children[0]);
                    Put((int)Op.Capture, start);
                    Put(n.Value < 0 ? -1 : Slot(n.Value), n.Other < 0 ? -1 : Slot(n.Other));
                    return;
                case NodeKind.Atomic:
                case NodeKind.Look:
                    int mark = Registers;
                    Registers += 2;
                    Put((int)Op.Mark, mark);
                    Emit(n.Children[0]);
                    Put((int)(n.Kind == NodeKind.Atomic ? Op.Cut : Op.CutBack), mark);
                    return;
                case NodeKind.NotLook:
                    mark = Registers;
                    Registers += 2;
                    Put((int)Op.Mark, mark);
                    Put((int)Op.Split);
                    int after = Hole();
                    Emit(n.Children[0]);
                    Put((int)Op.Unwind, mark);
                    Here(after);
                    return;
                case NodeKind.IfMatch:
                    mark = Registers;
                    Registers += 2;
                    Put((int)Op.Mark, mark);
                    Put((int)Op.Split);
                    int no = Hole();
                    Emit(n.Children[0]);
                    Put((int)Op.CutBack, mark);
                    Branches(n.Children[1], no, n.Children[2]);
                    return;
                case NodeKind.IfGroup:
                    Put((int)Op.IfGroup, Slot(n.Value));
                    no = Hole();
                    Branches(n.Children[0], no, n.Children[1]);
                    return;
                case NodeKind.Reference:
                    Put((int)Op.Reference | (n.Backwards ? Backwards : 0) | (n.IgnoreCase ? IgnoreCase : 0) | (n.Ecma ? Ecma : 0), Slot(n.Value));
                    return;
                case NodeKind.Start: Put((int)Op.Start); return;
                case NodeKind.End: Put((int)Op.End); return;
                case NodeKind.EndOrNewLine: Put((int)Op.EndOrNewLine); return;
                case NodeKind.LineStart: Put((int)Op.LineStart); return;
                case NodeKind.LineEnd: Put((int)Op.LineEnd); return;
                case NodeKind.Last: Put((int)Op.Last); return;
                case NodeKind.Boundary: Put((int)Op.Boundary | (n.Ecma ? Ecma : 0)); return;
                case NodeKind.NotBoundary: Put((int)Op.NotBoundary | (n.Ecma ? Ecma : 0)); return;
                default:
                    Put(One(n, out int operand));
                    Put(operand);
                    return;
            }
        }

        private void Branches(Node yes, int no, Node other)
        {
            Emit(yes);
            Put((int)Op.Jump);
            int end = Hole();
            Here(no);
            Emit(other);
            Here(end);
        }

        /* Characters in a row become one text. */
        private void EmitSequence(Node n)
        {
            List<Node> items = n.Children;
            for (int i = 0; i < items.Count;)
            {
                int end = i;
                while (end < items.Count && IsExact(items[end]))
                    end++;
                if (end == i)
                    end++;
                if (!n.Backwards)
                    Run(items, i, end);
                i = end;
            }
            if (!n.Backwards)
                return;
            for (int end = items.Count; end > 0;)
            {
                int i = end;
                while (i > 0 && IsExact(items[i - 1]))
                    i--;
                if (i == end)
                    i--;
                Run(items, i, end);
                end = i;
            }
        }

        private void Run(List<Node> items, int from, int to)
        {
            if (!IsExact(items[from]))
            {
                Emit(items[from]);
                return;
            }
            var b = new StringBuilder();
            for (int i = from; i < to; i++)
                b.Append(new Rune(items[i].Value));
            Put((int)Op.Text | (items[from].Backwards ? Backwards : 0), texts.Count);
            texts.Add(b.ToString());
        }

        private void EmitChoice(Node n)
        {
            var ends = new int[n.Children.Count - 1];
            for (int i = 0; i < ends.Length; i++)
            {
                Put((int)Op.Split);
                int next = Hole();
                Emit(n.Children[i]);
                Put((int)Op.Jump);
                ends[i] = Hole();
                Here(next);
            }
            Emit(n.Children[ends.Length]);
            foreach (int end in ends)
                Here(end);
        }

        private void EmitLoop(Node n)
        {
            Node body = n.Children[0];
            if (body.IsOneCharacter)
            {
                Put(One(body, out int operand) | (n.Lazy ? Lazy : Greedy));
                Put(operand);
                Put(n.Min, n.Max);
                return;
            }
            if (n.Min == 0 && n.Max == 1)
            {
                Put((int)(n.Lazy ? Op.SplitLater : Op.Split));
                int end = Hole();
                Emit(body);
                Here(end);
                return;
            }
            int register = Registers;
            Registers += 2; /* how many, and where the last one began */
            Put((int)Op.CountStart, register);
            int head = code.Count;
            Put((int)(n.Lazy ? Op.LazyLoop : Op.Loop), register);
            Put(n.Min, n.Max);
            int exit = Hole();
            if (n.Lazy)
                Put((int)Op.LazyEnter, register);
            Emit(body);
            Put((int)Op.Jump, head);
            Here(exit);
        }
    }
}
