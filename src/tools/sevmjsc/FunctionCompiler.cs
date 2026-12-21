using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

/// <summary>More registers are needed than there are.</summary>
public sealed class RegistersException : Exception;

/// <summary>
/// Generates the code of one function straight from the syntax tree. It runs twice: the first time counts how often
/// constants are used, so that the second time can keep the frequent ones in registers.
///
/// r0-r15 are for calls. r16-r22 are scratch registers of single operations. Variables and temporary values start at r23,
/// constants for the whole function are at the end of the registers.
/// </summary>
public sealed partial class FunctionCompiler
{
    public const ulong Undefined = 0xFFF9000000000000, Null = Undefined | 1, False = Undefined | 2, True = Undefined | 3;
    public const ulong ExceptionMark = 0xFFFA000000000000, Uninit = ExceptionMark | 1, Hole = ExceptionMark | 2;
    private const ulong FirstReference = 0xFFFCUL << 48, FirstObject = 0xFFFDUL << 48;

    /* Offsets in the objects of jsrt */
    private const short ObjShape = 8, ObjSlots = 16, ObjItems = 24, ObjCode = 32, ObjLength = 40, ObjKind = 44, FnScope = 48, ArrayData = 4;
    private const int KindArray = 1;

    /* Errors of js_error */
    private const int ErrorUninitialised = 0, ErrorConstant = 1, ErrorNotCallable = 2, ErrorNoSuper = 3, ErrorSuperTwice = 4, ErrorDerivedResult = 6,
        ErrorClassCall = 7, ErrorDeleteSuper = 8;

    private const int S = 16, S2 = 17, S3 = 18, Ring = 19, First = 23, Last = 255;
    private const uint IsNew = 0x80000000;

    private readonly ModuleWriter module;
    private readonly FunctionInfo function;
    private readonly ScopeAnalysis scopes;
    private readonly Inference types;
    private Emitter code = new();

    /* ---- Two attempts ------------------------------------------------------ */

    private enum ConstantKind { Value, Symbol }
    private readonly Dictionary<(ConstantKind, ulong), int> weights = [];
    private readonly HashSet<Scope> outerScopes = [];
    private readonly FunctionCompiler? draft;
    private readonly Dictionary<(ConstantKind, ulong), int> kept = [];
    private readonly Dictionary<Scope, int> keptScopes = [];
    private int loops, highest = First - 1, top = Last;
    private bool inSlowCode;

    private FunctionCompiler(ModuleWriter module, FunctionInfo function, FunctionCompiler? draft)
    {
        this.module = module;
        this.function = function;
        this.draft = draft;
        scopes = function.Module.Scopes;
        types = function.Module.Types;
        if (draft == null)
            return;
        foreach (Scope s in draft.outerScopes)
            keptScopes[s] = top--;
        int free = top - draft.highest - 2;
        foreach (var (c, _) in draft.weights.Where(w => w.Value >= 3).OrderByDescending(w => w.Value).ThenBy(w => w.Key.Item2).Take(Math.Min(free, 48)))
            kept[c] = top--;
    }

    public static void Compile(ModuleWriter module, FunctionInfo f)
    {
        Attempt(module, f, c => c.Run());
    }

    /// <summary>The function that creates the function declarations of a file.</summary>
    public static void Hoist(ModuleWriter module, SourceModule m)
    {
        Attempt(module, m.Main, c =>
        {
            c.isHoisting = true;
            c.CreateFunctions(m.Program.Body);
            c.Finish(m.HoistSymbol);
        });
    }

    private static void Attempt(ModuleWriter module, FunctionInfo f, Action<FunctionCompiler> run)
    {
        int cells = module.CellCount, start = module.Code.Count;
        var first = new FunctionCompiler(module, f, null);
        run(first);
        module.DropCells(cells);
        module.Code.RemoveRange(start, module.Code.Count - start);
        run(new FunctionCompiler(module, f, first));
    }

    /* Appends the code of the emitter as a function. */
    private int[] Finish(int symbol)
    {
        FinishSlowCode();
        code.Mark(throwLabel ??= code.NewLabel());
        code.Emit(Ins.Set(S, ExceptionMark));
        code.Emit(Ins.Ret(S));
        WriteKept();
        int start = module.Code.Count;
        int[] labels = code.AppendTo(module.Code);
        module.Define(symbol, start);
        return labels;
    }

    /* Constants that stay in registers, and the scopes around the function. */
    private void WriteKept()
    {
        List<Ins> p = [];
        if (keptScopes.Count > 0)
        {
            /* From the scope of the closure outwards */
            if (inResume)
                p.Add(Ins.Load(DType.UInt64, 0, S, StateScope));
            p.Add(Ins.Mov((byte)(inResume ? S : 0), S));
            p.Add(Ins.Set(S2, 32));
            p.Add(Ins.Math2(Math2Op.Shl, DType.UInt64, S, S2, S));
            if (!inResume)
                p.Add(Ins.Load(DType.MemPtr, S, S, FnScope));
            Scope? at = Holder(function.Outer);
            int left = keptScopes.Count;
            while (left > 0)
            {
                if (keptScopes.TryGetValue(at!, out int r))
                {
                    p.Add(Ins.Mov(S, (byte)r));
                    if (--left == 0)
                        break;
                }
                p.Add(Ins.Load(DType.MemPtr, S, S, 0));
                at = Holder(at!.Parent);
            }
        }
        foreach (var ((kind, value), r) in kept)
            p.Add(kind == ConstantKind.Value ? Ins.Set((byte)r, value) : Ins.LoadSym((byte)r, (uint)value));
        code.Prologue.AddRange(p);
    }

    /* ---- Registers --------------------------------------------------------- */

    private readonly bool[] used = new bool[256], isPointer = new bool[256], isVariable = new bool[256];

    private int Temp(bool pointer = false)
    {
        int limit = draft == null ? Last - 12 : top;
        for (int r = First; r <= limit; r++)
            if (!used[r])
            {
                used[r] = true;
                isPointer[r] = pointer;
                highest = Math.Max(highest, r);
                return r;
            }
        throw new RegistersException();
    }

    private void Free(int r)
    {
        if (r < First || r > Last || !used[r])
            throw new InvalidOperationException($"register {r} is free");
        used[r] = false;
        isVariable[r] = false;
    }

    /// <summary>A register with a value. Somebody else can own it, such as a variable.</summary>
    private readonly record struct Val(int R, bool Owned);

    private void Free(Val v)
    {
        if (v.Owned)
            Free(v.R);
    }

    /* ---- Constants --------------------------------------------------------- */

    private int ring;

    private int Constant(ConstantKind kind, ulong value)
    {
        var key = (kind, value);
        if (kept.TryGetValue(key, out int r))
            return r;
        if (draft == null && !inSlowCode)
            weights[key] = weights.GetValueOrDefault(key) + (loops == 0 ? 1 : 8);
        r = Ring + ring++ % 4;
        code.Emit(kind == ConstantKind.Value ? Ins.Set((byte)r, value) : Ins.LoadSym((byte)r, (uint)value));
        return r;
    }

    /// <summary>A register that has this constant for the next instructions.</summary>
    private int Const(ulong value) => Constant(ConstantKind.Value, value);
    private int Const(double value) => Const(BitConverter.DoubleToUInt64Bits(value));
    private int Symbol(int symbol) => Constant(ConstantKind.Symbol, (ulong)symbol);

    private void Set(int r, ulong value)
    {
        if (kept.TryGetValue((ConstantKind.Value, value), out int k))
            code.Emit(Ins.Mov((byte)k, (byte)r));
        else
        {
            if (draft == null && !inSlowCode)
                weights[(ConstantKind.Value, value)] = weights.GetValueOrDefault((ConstantKind.Value, value)) + (loops == 0 ? 1 : 8);
            code.Emit(Ins.Set((byte)r, value));
        }
    }

    private void Move(int from, int to)
    {
        if (from != to)
            code.Emit(Ins.Mov((byte)from, (byte)to));
    }

    /* ---- Static data ------------------------------------------------------- */

    private static short OffsetOf(Cell c) => (short)(c.Index % ModuleWriter.PageSize * 8);
    private void LoadCell(Cell c, int to) => code.Emit(Ins.Load(DType.UInt64, (byte)Symbol(module.Page(c)), (byte)to, OffsetOf(c)));
    private void StoreCell(Cell c, int from) => code.Emit(Ins.Store(DType.UInt64, (byte)Symbol(module.Page(c)), (byte)from, OffsetOf(c)));
    private void Text(string s, int to) => LoadCell(module.Literal(s), to);

    /* ---- Calls of the runtime ---------------------------------------------- */

    /// <summary>An argument: a register, a constant, the address of a symbol, or a string.</summary>
    private readonly record struct Arg(int Register, ulong Value, int Address, string? String)
    {
        public static implicit operator Arg(int r) => new(r, 0, -1, null);
        public static implicit operator Arg(Val v) => new(v.R, 0, -1, null);
        public static implicit operator Arg(ulong v) => new(-1, v, -1, null);
        public static implicit operator Arg(string s) => new(-1, 0, -1, s);
        public static Arg Symbol(int s) => new(-1, 0, s, null);
    }

    private void Call(string name, int result, params Arg[] arguments)
    {
        for (int i = 0; i < arguments.Length; i++)
            PutArgument(arguments[i], i);
        code.Emit(Ins.CallSym((byte)arguments.Length, (byte)result, (uint)module.RuntimeFunction(name)));
    }

    private void PutArgument(Arg a, int r)
    {
        if (a.String != null)
            Text(a.String, r);
        else if (a.Address >= 0)
            code.Emit(Ins.LoadSym((byte)r, (uint)a.Address));
        else if (a.Register >= 0)
            Move(a.Register, r);
        else
            Set(r, a.Value);
    }

    /// <summary>A call that can throw. The result goes to a register that keeps the mark then.</summary>
    private void CallChecked(string name, int result, params Arg[] arguments)
    {
        Call(name, result, arguments);
        Check(result);
    }

    private void Check(int result)
    {
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)result, (byte)Const(ExceptionMark), S));
        code.JumpIf(S, Handler);
    }

    private void Error(int what, Arg text)
    {
        Call("js_error", S, (ulong)what, text);
        code.Jump(Handler);
    }

    /* ---- Code outside of the usual path ------------------------------------- */

    private readonly List<(int Handler, Action Write)> slowCode = [];
    private int? slowHandler;

    /// <summary>Code that goes to the end of the function. It must not take registers.</summary>
    private void Slow(Action write) => slowCode.Add((Handler, write));

    /// <summary>Goes to code at the end, which comes back unless it jumps itself.</summary>
    private void SlowIf(int condition, bool when, Action write)
    {
        int there = code.NewLabel(), back = code.NewLabel();
        if (when)
            code.JumpIf(condition, there);
        else
            code.JumpIfNot(condition, there);
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(there);
            write();
            if (code.Falls)
                code.Jump(back);
        });
    }

    private void FinishSlowCode()
    {
        inSlowCode = true;
        for (int i = 0; i < slowCode.Count; i++)
        {
            slowHandler = slowCode[i].Handler;
            slowCode[i].Write();
        }
        slowCode.Clear();
        slowHandler = null;
        inSlowCode = false;
    }

    /* ---- Exceptions and jumps ----------------------------------------------- */

    private abstract class Frame
    {
        /// <summary>Where an exception goes, or -1.</summary>
        public int Catch = -1;
    }

    private sealed class TryFrame : Frame;

    private sealed class LoopFrame : Frame
    {
        public int Break, Continue = -1;
        public HashSet<string> Labels = [];
        /// <summary>For `continue`, if they are others.</summary>
        public HashSet<string>? NextLabels;
        /// <summary>A `break` without a label ends it.</summary>
        public bool IsPlain;
    }

    private sealed class FinallyFrame : Frame
    {
        public int Entry, Completion, Value;
        public List<Exit> Exits = [];
    }

    private sealed class IterationFrame : Frame
    {
        public int Iteration;
        public bool IsAsync;
    }

    /// <summary>A jump out of statements: to a loop, or out of the function.</summary>
    private sealed record Exit(LoopFrame? Loop, bool IsContinue);

    private List<Frame> frames = [];
    private int? throwLabel;

    private int Handler
    {
        get
        {
            if (slowHandler is { } h)
                return h;
            for (int i = frames.Count - 1; i >= 0; i--)
                if (frames[i].Catch >= 0)
                    return frames[i].Catch;
            return throwLabel ??= code.NewLabel();
        }
    }

    private bool HasHandler => frames.Any(f => f.Catch >= 0);

    /// <summary>Leaves all statements up to the target. For `return`, the value is in a register.</summary>
    private void Leave(Exit exit, int value)
    {
        List<Frame> outer = frames;
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            Frame f = frames[i];
            if (f == exit.Loop)
            {
                frames = outer;
                code.Jump(exit.IsContinue ? exit.Loop!.Continue : exit.Loop!.Break);
                return;
            }
            /* What follows is outside of this statement. */
            frames = outer[..i];
            if (f is FinallyFrame x)
            {
                int k = x.Exits.IndexOf(exit);
                if (k < 0)
                {
                    k = x.Exits.Count;
                    x.Exits.Add(exit);
                }
                Set(x.Completion, (ulong)k + 2);
                if (exit.Loop == null)
                    Move(value, x.Value);
                code.Jump(x.Entry);
                frames = outer;
                return;
            }
            if (f is IterationFrame n)
                CloseIteration(n);
        }
        frames = [];
        Return(value);
        frames = outer;
    }

    /* ---- Scopes ------------------------------------------------------------ */

    private readonly Dictionary<Scope, int> blocks = [];

    /// <summary>The next scope outwards that has a block, or null.</summary>
    private static Scope? Holder(Scope? s)
    {
        while (s != null && (s.IsStatic || !s.HasBlock))
            s = s.Parent;
        return s;
    }

    /// <summary>A register with the address of the block of a scope.</summary>
    private int BlockOf(Scope s)
    {
        if (blocks.TryGetValue(s, out int r))
            return r;
        if (keptScopes.TryGetValue(s, out r))
            return r;
        if (s.Function == function)
            throw new InvalidOperationException("a scope that has not started");
        outerScopes.Add(s);
        return S;
    }

    private Arg BlockArgument(Scope? s) => Holder(s) is { } h ? BlockOf(h) : 0UL;

    private void EnterScope(Scope s)
    {
        foreach (Variable v in s.Variables.Values)
        {
            v.Register = -1;
            if (v.Slot >= 0 || v.Cell != null || v.Kind == VarKind.Import)
                continue;
            v.Register = Temp();
            isVariable[v.Register] = true;
            if (v.HasDeadZone && v.IsChecked)
                Set(v.Register, Uninit);
            else if (v.Kind == VarKind.Var)
                Set(v.Register, Undefined);
        }
        if (!s.IsStatic && s.HasBlock)
        {
            blocks[s] = Temp(true);
            NewBlock(s);
        }
    }

    private static int SizeOf(Scope s) => 8 + s.Block.Count * 8;

    private void NewBlock(Scope s)
    {
        int r = blocks[s];
        code.Emit(Ins.LoadSym(0, (uint)module.ScopeLayout));
        code.Emit(Ins.Set(1, (ulong)SizeOf(s)));
        code.Emit(Ins.Syscall(2, (byte)r, 0x00F0, 0x01));
        SlowIf(r, false, () => Call("js_out_of_memory", S));
        if (Holder(s.Parent) is { } outer)
            code.Emit(Ins.Store(DType.MemPtr, (byte)r, (byte)BlockOf(outer)));
        foreach (Variable v in s.Block)
            if (v.HasDeadZone && v.IsChecked)
                code.Emit(Ins.Store(DType.UInt64, (byte)r, (byte)Const(Uninit), SlotOf(v)));
            else if (v.Kind == VarKind.Var)
                code.Emit(Ins.Store(DType.UInt64, (byte)r, (byte)Const(Undefined), SlotOf(v)));
    }

    private void LeaveScope(Scope s)
    {
        if (blocks.Remove(s, out int r))
            Free(r);
        foreach (Variable v in s.Variables.Values)
            if (v.Register >= 0)
                Free(v.Register);
    }

    private static short SlotOf(Variable v) => (short)(8 + v.Slot * 8);

    /* ---- Variables --------------------------------------------------------- */

    /// <summary>The value of a variable, for a name in the program or null for uses that the compiler adds.</summary>
    private Val Read(Variable v, Identifier? at)
    {
        if (v.Register >= 0 && v.Scope.Function == function && v.Slot < 0)
        {
            if (at != null && scopes.Checked.Contains(at))
                CheckReady(v.Register, v.Name);
            return new Val(v.Register, false);
        }
        int t = Temp();
        ReadTo(v, at, t);
        return new Val(t, true);
    }

    private void ReadTo(Variable v, Identifier? at, int t)
    {
        bool check = at != null && scopes.Checked.Contains(at);
        if (v.Kind == VarKind.Import)
        {
            ImportTarget target = v.Target!;
            if (target.Variable != null)
            {
                LoadCell(target.Variable.Cell!, t);
                /* Without a cycle, the other file has run already. */
                check = target.Variable.HasDeadZone && (function.Module.InCycle || target.Variable.Scope.Function.Module == function.Module);
            }
            else if (target.Library != null)
                code.Emit(Ins.Load(DType.UInt64, (byte)Symbol(module.LibraryCell(target)), (byte)t));
            else
                LoadCell(module.Namespace(target.Namespace!), t);
        }
        else if (v.Cell != null)
            LoadCell(v.Cell, t);
        else if (v.Slot >= 0)
            code.Emit(Ins.Load(DType.UInt64, (byte)BlockOf(v.Scope), (byte)t, SlotOf(v)));
        else
            Move(v.Register, t);
        if (check)
            CheckReady(t, v.Name);
    }

    private void CheckReady(int r, string name)
    {
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)r, (byte)Const(Uninit), S));
        SlowIf(S, true, () => Error(ErrorUninitialised, name));
    }

    /// <summary>Gives a variable its first value, without tests.</summary>
    private void Initialise(Variable v, int value)
    {
        if (v.Cell != null)
            StoreCell(v.Cell, value);
        else if (v.Slot >= 0)
            code.Emit(Ins.Store(DType.UInt64, (byte)BlockOf(v.Scope), (byte)value, SlotOf(v)));
        else
            Move(value, v.Register);
    }

    /// <summary>An assignment in the program.</summary>
    private void Write(Identifier at, int value)
    {
        Variable? v = scopes.References[at];
        if (v == null)
        {
            CallChecked("js_set_global", S, at.Name, value);
            return;
        }
        if (scopes.Checked.Contains(at))
        {
            if (v.Register >= 0 && v.Slot < 0)
                CheckReady(v.Register, v.Name);
            else
            {
                ReadTo(v, at, S2);
            }
        }
        if (v.IsConstant)
            Error(ErrorConstant, 0UL);
        else
            Initialise(v, value);
    }
}
