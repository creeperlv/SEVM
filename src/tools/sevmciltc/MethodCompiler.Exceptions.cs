using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>
/// `try`, `catch`, `when`, `finally` and `throw`, see docs/Tools/Exceptions.md. The VM knows one handler for each frame, so the
/// code changes it at the borders of every `try`. A handler continues at code behind the method, which looks for the
/// `catch` that wants the exception.
/// </summary>
public sealed partial class MethodCompiler
{
    /// <summary>A `try` with all its `catch` blocks, or with its `finally` or `fault` block.</summary>
    private sealed class Try
    {
        public required List<ExceptionHandler> Clauses { get; init; }
        /// <summary>Where the VM continues.</summary>
        public int Landing { get; set; }
        /// <summary>Keeps the exception for `throw;` and after a filter. -1: nothing needs it.
        /// With `finally`: where to go on after the block, either a number for one of the targets, or the exception.</summary>
        public int Register { get; set; }
        /// <summary>For each clause: where the search goes on if its filter says no or throws.</summary>
        public int[] No { get; set; } = [];
        public int[] Failed { get; set; } = [];
        public ExceptionHandlerType Kind => Clauses[0].HandlerType;
        public bool Catches => Kind is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter;
        /// <summary>Where `leave` instructions go through this `finally`. Their numbers begin with 1.</summary>
        public List<Mono.Cecil.Cil.Instruction> Targets { get; } = [];
        /// <summary>The code that `endfinally` jumps to.</summary>
        public int End { get; init; }
    }

    /// <summary>Instructions with the same handler.</summary>
    private readonly record struct Region(int Start, int End, int Label);

    private readonly List<Try> tries = [];
    private readonly List<Region> regions = [];
    private readonly Dictionary<Mono.Cecil.Cil.Instruction, int> positions = [];
    private readonly HashSet<int> tryStarts = [];

    private int Position(Mono.Cecil.Cil.Instruction? i) => i == null ? method.Body.Instructions.Count : positions[i];

    /// <summary>Finds the `try` blocks. The ones inside of others come first.</summary>
    private void FindTries()
    {
        tries.Clear();
        regions.Clear();
        tryStarts.Clear();
        if (method.Body.HasExceptionHandlers && positions.Count == 0)
            for (int i = 0; i < method.Body.Instructions.Count; i++)
                positions[method.Body.Instructions[i]] = i;
        foreach (var group in method.Body.ExceptionHandlers.GroupBy(h => (h.TryStart, h.TryEnd)))
        {
            var t = new Try { Clauses = [.. group], Landing = code.NewLabel(), End = code.NewLabel(), Register = -1 };
            if (!t.Catches && t.Clauses.Count > 1)
                throw new CilException(Codes.Unsupported, "a finally block shares its try block with another handler");
            tries.Add(t);
            regions.Add(new Region(Position(group.Key.TryStart), Position(group.Key.TryEnd), t.Landing));
            tryStarts.Add(Position(group.Key.TryStart));
            t.No = [.. t.Clauses.Select(_ => code.NewLabel())];
            t.Failed = [.. t.Clauses.Select(_ => code.NewLabel())];
            for (int i = 0; i < t.Clauses.Count; i++)
            {
                ExceptionHandler h = t.Clauses[i];
                Label(h.HandlerStart);
                if (h.FilterStart == null)
                    continue;
                Label(h.FilterStart);
                /* An exception in a filter means no. */
                regions.Add(new Region(Position(h.FilterStart), Position(h.HandlerStart), t.Failed[i]));
            }
        }
    }

    /// <summary>After the variables have their registers.</summary>
    private void PrepareTries(Func<int, int> place)
    {
        foreach (Try t in tries)
        {
            if (!t.Catches || t.Clauses.Any(h => h.FilterStart != null || method.Body.Instructions.Skip(Position(h.HandlerStart))
                    .Take(Position(h.HandlerEnd) - Position(h.HandlerStart)).Any(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Rethrow)))
                t.Register = place(1);
        }
    }

    /// <summary>The evaluation stack at a handler has the exception and nothing else. In `finally`, it is empty.</summary>
    private void PrepareHandlers()
    {
        if (tries.Count == 0)
            return;
        if (stackBase >= Limit)
            throw TooManyRegisters();
        foreach (Try t in tries.Where(t => !t.Catches))
            states[t.Clauses[0].HandlerStart] = [];
        foreach (ExceptionHandler h in tries.Where(t => t.Catches).SelectMany(t => t.Clauses))
        {
            states[h.HandlerStart] = [Exception(h.CatchType ?? module.Core("System.Object"))];
            if (h.FilterStart != null)
                states[h.FilterStart] = [Exception(module.Core("System.Object"))];
        }
        Val Exception(TypeReference type) => new() { Kind = Kind.Ref, Home = stackBase, Reg = stackBase, Repr = DType.MemPtr, Type = type };
    }

    /// <summary>The label of the handler for an instruction, or -1.</summary>
    private int HandlerAt(int position)
    {
        Region best = new(0, int.MaxValue, -1);
        foreach (Region r in regions)
            if (r.Start <= position && position < r.End && r.End - r.Start < best.End - best.Start)
                best = r;
        return best.Label;
    }

    private void SetHandler(int label)
    {
        if (label < 0)
            code.Emit(Ins.NoHandler());
        else
            code.Handler(stackBase, label);
    }

    /// <summary>At the first instruction of a `try`.</summary>
    private void EnterTry(Mono.Cecil.Cil.Instruction i)
    {
        if (tries.Count > 0 && tryStarts.Contains(Position(i)))
            SetHandler(HandlerAt(Position(i)));
    }

    private void Leave(Mono.Cecil.Cil.Instruction from)
    {
        var target = (Mono.Cecil.Cil.Instruction)from.Operand;
        stack.Clear();
        Record(target);
        Go(Position(from), target);
    }

    /// <summary>Jumps to `target`, through the next `finally` block on the way there. EmitLandings continues after it.</summary>
    private void Go(int from, Mono.Cecil.Cil.Instruction target)
    {
        int to = Position(target), size = int.MaxValue;
        Try? next = null;
        foreach (Try t in tries.Where(t => t.Kind == ExceptionHandlerType.Finally))
        {
            int start = Position(t.Clauses[0].TryStart), end = Position(t.Clauses[0].TryEnd);
            if (start <= from && from < end && !(start <= to && to < end) && end - start < size)
                (next, size) = (t, end - start);
        }
        Mono.Cecil.Cil.Instruction first = next == null ? target : next.Clauses[0].HandlerStart;
        if (next != null)
        {
            if (!next.Targets.Contains(target))
                next.Targets.Add(target);
            code.Emit(Ins.Set((byte)next.Register, (ulong)next.Targets.IndexOf(target) + 1));
        }
        int handler = HandlerAt(Position(first));
        if (handler != HandlerAt(from))
            SetHandler(handler);
        code.Jump(labels[first]);
    }

    /// <summary>The end of a `finally` or `fault` block.</summary>
    private void EndFinally(Mono.Cecil.Cil.Instruction i)
    {
        stack.Clear();
        code.Jump((FindHandler(i, false) ?? throw new CilException(Codes.Unsupported, "endfinally is used outside of a finally block")).End);
    }

    /// <summary>The `try` whose handler contains an instruction.</summary>
    private Try? FindHandler(Mono.Cecil.Cil.Instruction i, bool catches)
    {
        int at = Position(i), size = int.MaxValue;
        Try? inner = null;
        foreach (Try t in tries.Where(t => t.Catches == catches))
            foreach (ExceptionHandler h in t.Clauses)
            {
                int start = Position(h.HandlerStart), end = Position(h.HandlerEnd);
                if (start <= at && at < end && end - start < size)
                    (inner, size) = (t, end - start);
            }
        return inner;
    }

    /* ---- throw --------------------------------------------------------------- */

    private void Throw()
    {
        Val v = Pop();
        if (v.Kind != Kind.Ref)
            throw new CilException(Codes.Unsupported, $"{Describe(v)} is thrown");
        if (method == module.Runtime("Raise"))
        {
            code.Emit(Ins.Throw((byte)v.Reg));
            CallWithException("Unhandled", v.Reg, S0);
        }
        else
            CallWithException("Throw", v.Reg, S0);
    }

    private void CallWithException(string name, int register, int target)
    {
        Move(register, 0);
        code.Emit(Ins.CallSym(1, (byte)target, (uint)RuntimeFunction(name)));
    }

    /// <summary>`throw;`</summary>
    private void Rethrow(Mono.Cecil.Cil.Instruction i)
    {
        Try inner = FindHandler(i, true) ?? throw new CilException(Codes.Unsupported, "rethrow is used outside of a catch block");
        CallWithException("Rethrow", inner.Register, S0);
    }

    /* ---- Filters ------------------------------------------------------------- */

    private void EndFilter(Mono.Cecil.Cil.Instruction i)
    {
        Val v = Pop();
        if (v.Kind != Kind.I4)
            throw new CilException(Codes.Unsupported, $"a filter returns {Describe(v)}");
        int at = Position(i);
        foreach (Try t in tries)
            for (int k = 0; k < t.Clauses.Count; k++)
            {
                ExceptionHandler h = t.Clauses[k];
                if (h.FilterStart == null || at < Position(h.FilterStart) || at >= Position(h.HandlerStart))
                    continue;
                SetHandler(HandlerAt(Position(h.HandlerStart)));
                code.JumpIf(v.Reg, true, t.No[k]);
                Move(t.Register, stackBase);
                code.Jump(labels[h.HandlerStart]);
                return;
            }
        throw new CilException(Codes.Unsupported, "endfilter is used outside of a filter");
    }

    /* ---- Search for a catch block -------------------------------------------- */

    private void EmitLandings(SequencePoint[] points)
    {
        foreach (Try t in tries)
        {
            code.Point = SourceLines.At(points, t.Clauses[0].HandlerStart.Offset);
            int outer = HandlerAt(Position(t.Clauses[0].HandlerStart));
            Land(t.Landing, outer);
            CallWithException("Caught", stackBase, stackBase);
            if (t.Register >= 0)
                Move(stackBase, t.Register);
            if (!t.Catches)
            {
                code.Jump(labels[t.Clauses[0].HandlerStart]);
                EmitEnd(t);
                continue;
            }
            bool open = true;
            for (int k = 0; k < t.Clauses.Count && open; k++)
            {
                ExceptionHandler h = t.Clauses[k];
                if (h.FilterStart != null)
                {
                    SetHandler(t.Failed[k]);
                    code.Jump(labels[h.FilterStart]);
                    Land(t.Failed[k], outer);
                    code.Mark(t.No[k]);
                    Move(t.Register, stackBase);
                }
                else if (h.CatchType.Is("System.Object") || h.CatchType.Is("System.Exception"))
                {
                    code.Jump(labels[h.HandlerStart]);
                    open = false;
                }
                else
                {
                    Move(stackBase, 0);
                    code.Emit(Ins.LoadSym(1, (uint)module.Describe(h.CatchType).Symbol));
                    code.Emit(Ins.CallSym(2, S0, (uint)RuntimeFunction("IsClass")));
                    code.JumpIf(S0, false, labels[h.HandlerStart]);
                }
            }
            if (open)
                CallWithException("Rethrow", stackBase, S0);
        }
    }

    /// <summary>Goes on after a `finally` block. The `try` blocks inside of others come first, so all targets are known.</summary>
    private void EmitEnd(Try t)
    {
        code.Mark(t.End);
        int from = Position(t.Clauses[0].HandlerStart);
        List<int> found = [.. t.Targets.Select(_ => code.NewLabel())];
        for (int k = 0; k < found.Count; k++)
        {
            code.Emit(Ins.Set(S1, (ulong)k + 1));
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)t.Register, S1, S0));
            code.JumpIf(S0, false, found[k]);
        }
        CallWithException("Rethrow", t.Register, S0);
        for (int k = 0; k < found.Count; k++)
        {
            code.Mark(found[k]);
            Go(from, t.Targets[k]);
        }
    }

    /// <summary>The VM continues here, in this frame and without a handler.</summary>
    private void Land(int label, int outer)
    {
        code.Mark(label);
        if (Collected)
            code.ResetFrame();
        if (outer >= 0)
            SetHandler(outer);
    }
}
