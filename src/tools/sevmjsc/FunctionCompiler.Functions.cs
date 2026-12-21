using Acornima;
using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

public sealed partial class FunctionCompiler
{
    /* Types of functions, as in jsrt */
    private const int TypeConstructor = 1, TypeClass = 2, TypeDerived = 4, TypeGenerator = 8, TypeAsync = 16;

    /* ---- Creation ------------------------------------------------------------- */

    private void Closure(Node node, int t, string? name)
    {
        FunctionInfo f = scopes.Functions[node];
        string own = node switch
        {
            FunctionExpression { Id: { } id } => id.Name,
            FunctionDeclaration { Id: { } id } => id.Name,
            _ => name ?? ""
        };
        Scope? self = node is FunctionExpression { Id: { } i } ? scopes.Scopes[i] : null;
        if (self != null)
            EnterScope(self);
        NewClosure(f, t, own.Length > 0 ? own : 0UL);
        if (self == null)
            return;
        /* The function can see its own name. */
        Initialise(self.Variables.Values.First(), t);
        LeaveScope(self);
    }

    private void NewClosure(FunctionInfo f, int t, Arg name)
    {
        int type = f.Kind switch
        {
            FunctionKind.Constructor => TypeConstructor | TypeClass,
            FunctionKind.DerivedConstructor => TypeConstructor | TypeClass | TypeDerived,
            FunctionKind.Normal when !f.IsAsync && !f.IsGenerator => TypeConstructor,
            _ => 0
        };
        type |= (f.IsGenerator ? TypeGenerator : 0) | (f.IsAsync ? TypeAsync : 0);
        int expected = 0;
        foreach (Node p in Parameters(f))
        {
            if (p is AssignmentPattern or RestElement)
                break;
            expected++;
        }
        Call("js_closure", t, Arg.Symbol(module.Function(f)), BlockArgument(f.Outer), name, (ulong)expected, (ulong)type);
    }

    private static NodeList<Node> Parameters(FunctionInfo f) => f.Node switch
    {
        FunctionDeclaration d => d.Params,
        FunctionExpression e => e.Params,
        ArrowFunctionExpression a => a.Params,
        _ => default
    };

    private static Node? BodyOf(FunctionInfo f) => f.Node switch
    {
        FunctionDeclaration d => d.Body,
        FunctionExpression e => e.Body,
        ArrowFunctionExpression a => a.Body,
        _ => null
    };

    /* ---- A whole function -------------------------------------------------------- */

    private void Run()
    {
        if (function.Kind == FunctionKind.Module)
        {
            RunModule();
            return;
        }
        NodeList<Node> parameters = Parameters(function);
        Scope scope = function.Scope;
        bool suspends = function.IsGenerator || function.IsAsync, isDefault = function.Node == null && function.Kind != FunctionKind.Fields;
        int count = Math.Min(parameters.Count, 12);

        /* Missing arguments become undefined. With `new`, the count is negative. */
        if (count > 0)
        {
            code.Emit(Ins.Cmp(CmpOp.Gte, DType.Int32, 2, (byte)Const((ulong)count), S));
            SlowIf(S, false, () =>
            {
                code.Emit(Ins.Math2(Math2Op.And, DType.UInt64, 2, (byte)Const(~(ulong)IsNew), S));
                for (int i = 0; i < count; i++)
                {
                    int given = code.NewLabel();
                    code.Emit(Ins.Cmp(CmpOp.Gt, DType.UInt64, S, (byte)Const((ulong)i), S2));
                    code.JumpIf(S2, given);
                    Set(3 + i, Undefined);
                    code.Mark(given);
                }
            });
        }

        /* All that is in the registers of the call goes to a place where the next call does not overwrite it. */
        List<Action> later = [];
        int self = -1, start = suspends ? code.NewLabel() : -1;
        if (function.Kind is FunctionKind.Constructor or FunctionKind.DerivedConstructor)
        {
            code.Emit(Ins.Cmp(CmpOp.Lt, DType.Int32, 2, (byte)Const(0UL), S));
            string name = (function.Class!.Node as ClassDeclaration)?.Id?.Name ?? (function.Class.Node as ClassExpression)?.Id?.Name ?? "";
            SlowIf(S, false, () => Error(ErrorClassCall, name));
        }
        bool needsSelf = suspends || isDefault || (function.Kind == FunctionKind.Constructor && function.Class!.Fields != null);
        if (needsSelf)
            Move(0, self = Temp());
        int argument = -1;
        List<(Node Pattern, int Register)> patterns = [];
        Variable? This = function.This;
        int receiver = -1;
        if (This != null || (function.Kind == FunctionKind.Constructor && function.Class!.Fields != null))
            Move(1, receiver = Temp());
        int target = -1, function0 = -1;
        if (function.NewTarget != null || (isDefault && function.Kind == FunctionKind.DerivedConstructor))
        {
            target = Temp();
            int plain = code.NewLabel();
            Set(target, Undefined);
            code.Emit(Ins.Cmp(CmpOp.Lt, DType.Int32, 2, (byte)Const(0UL), S));
            code.JumpIfNot(S, plain);
            code.Emit(Ins.Load(DType.UInt64, (byte)Symbol(module.RuntimeGlobal("js_new_target")), (byte)target));
            code.Mark(plain);
        }
        if (function.Self != null && !needsSelf)
            Move(0, function0 = Temp());
        else if (function.Self != null)
            function0 = self;
        for (int i = 0; i < count; i++)
            if (parameters[i] is not RestElement)
            {
                argument = Temp();
                Move(3 + i, argument);
                patterns.Add((parameters[i], argument));
            }
        int rest = -1, all = -1;
        bool shifted = false;
        if (function.Arguments != null)
        {
            RestOf(0, all = Temp());
            Call("js_arguments", all, all);
        }
        if (isDefault && function.Kind == FunctionKind.DerivedConstructor)
            RestOf(0, rest = Temp());
        else if (parameters.Count > 0 && parameters[^1] is RestElement)
            RestOf(parameters.Count - 1, rest = Temp());
        int more = -1;
        if (parameters.Count > 12 && !(parameters.Count == 13 && rest >= 0))
            RestOf(12, more = Temp());

        void RestOf(int from, int to)
        {
            /* js_rest(start, count, arguments…): the arguments move down by one register, once. */
            if (!shifted)
            {
                Move(2, 1);
                for (int r = 3; r <= 15; r++)
                    Move(r, r - 1);
            }
            shifted = true;
            Set(0, (ulong)from);
            code.Emit(Ins.CallSym(15, (byte)to, (uint)module.RuntimeFunction("js_rest")));
        }

        /* Errors in the parameters of an asynchronous function reject its promise. */
        TryFrame? starting = null;
        if (function.IsAsync && !function.IsGenerator)
            frames.Add(starting = new TryFrame { Catch = start });

        EnterScope(scope);
        if (This != null)
            Initialise(This, receiver);
        if (function.NewTarget != null)
            Initialise(function.NewTarget, target);
        if (function.Self != null)
            Initialise(function.Self, function0);
        if (function.Arguments != null)
            Initialise(function.Arguments, all);
        if (function.Kind == FunctionKind.Constructor && function.Class!.Fields != null)
            CallChecked("js_fields", S, self, receiver);
        foreach (var (pattern, register) in patterns)
        {
            Bind(pattern, register, true);
            Free(register);
        }
        for (int i = 12; i < parameters.Count; i++)
            if (parameters[i] is not RestElement)
            {
                int value = Temp();
                CallChecked("js_get", value, more, BitConverter.DoubleToUInt64Bits(i - 12));
                Bind(parameters[i], value, true);
                Free(value);
            }
        if (rest >= 0 && !isDefault)
            Bind(((RestElement)parameters[^1]).Argument, rest, true);
        foreach (int r in (int[])[all, more, isDefault ? -1 : rest, isDefault ? -1 : target, function0 == self ? -1 : function0, receiver, isDefault || suspends ? -1 : self])
            if (r >= 0)
                Free(r);

        if (function.Kind == FunctionKind.Fields)
            Fields();
        else if (isDefault)
        {
            if (function.Kind == FunctionKind.DerivedConstructor)
            {
                int parent = Temp();
                CallChecked("js_super_constructor", parent, self);
                CallChecked("js_new_array", parent, parent, target, rest);
                if (function.Class!.Fields != null)
                    CallChecked("js_fields", S, self, parent);
                code.Emit(Ins.Ret((byte)parent));
                Free(parent);
            }
        }
        else
        {
            if (suspends)
                Suspendable(self, starting);
            Node body = BodyOf(function)!;
            if (body is BlockStatement b)
            {
                CreateFunctions(b.Body);
                Statements(b.Body);
            }
            else
            {
                int value = Temp();
                Into((Expression)body, value);
                Leave(new Exit(null, false), value);
                Free(value);
            }
        }
        if (code.Falls)
        {
            Set(S3, Undefined);
            Return(S3);
        }
        LeaveScope(scope);
        if (suspends)
            FinishResume();
        else
            Finish(function.Symbol);
    }

    private void RunModule()
    {
        EnterScope(function.Scope);
        var body = ((Acornima.Ast.Program)function.Node!).Body;
        CreateFunctions(body);
        Statements(body);
        Set(S, Undefined);
        code.Emit(Ins.Ret(S));
        LeaveScope(function.Scope);
        Finish(function.Symbol);
    }

    private void ReturnStatement(ReturnStatement r)
    {
        int value = Temp();
        if (r.Argument == null)
            Set(value, Undefined);
        else
        {
            Into(r.Argument, value);
            if (function is { IsAsync: true, IsGenerator: true })
                Await(value, value);
        }
        Leave(new Exit(null, false), value);
        Free(value);
    }

    /// <summary>The end of the function, outside of all statements.</summary>
    private void Return(int value)
    {
        if (inResume)
        {
            code.Emit(Ins.Store(DType.UInt64, (byte)state, (byte)Const(2UL), StateKind));
            code.Emit(Ins.Ret((byte)value));
            return;
        }
        if (function.Kind != FunctionKind.DerivedConstructor)
        {
            code.Emit(Ins.Ret((byte)value));
            return;
        }
        /* An object, or `this` for undefined */
        int isObject = code.NewLabel(), isUndefined = code.NewLabel();
        code.Emit(Ins.Math2(Math2Op.Shr, DType.UInt64, (byte)value, (byte)Const(32UL), S));
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(0xFFFD0000UL), S));
        code.JumpIf(S, isObject);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)value, (byte)Const(Undefined), S));
        code.JumpIf(S, isUndefined);
        Error(ErrorDerivedResult, 0UL);
        code.Mark(isUndefined);
        if (function.This == null)
            Error(ErrorNoSuper, 0UL);
        else
        {
            This(function.This, S3);
            code.Emit(Ins.Ret(S3));
        }
        code.Mark(isObject);
        code.Emit(Ins.Ret((byte)value));
    }

    /* ---- Classes ------------------------------------------------------------------- */

    private void Class(Node node, Identifier? id, Expression? parent, ClassBody body, int t, string? name)
    {
        ClassInfo c = scopes.Classes[node];
        EnterScope(c.Scope);
        int constructor = Temp(), prototype = Temp();
        int super = -1;
        if (parent != null)
            Into(parent, super = Temp());
        var own = body.Body.OfType<MethodDefinition>().FirstOrDefault(m => m.Kind == PropertyKind.Constructor);
        FunctionInfo f = own != null ? scopes.Functions[own.Value] : c.Default ??= new FunctionInfo(function, null,
            parent == null ? FunctionKind.Constructor : FunctionKind.DerivedConstructor, function.Module)
        {
            Outer = c.Scope, CreatedAt = node.Start, Class = c
        };
        if (own == null && f.Scope == null)
            f.Scope = new Scope(c.Scope, f);
        foreach (var (hidden, v) in c.PrivateNames)
        {
            int symbol = Temp();
            Call("js_private_name", symbol, "#" + hidden);
            Initialise(v, symbol);
            Free(symbol);
        }
        string? given = id?.Name ?? name;
        NewClosure(f, constructor, string.IsNullOrEmpty(given) ? 0UL : given);
        CallChecked("js_class", constructor, constructor, super >= 0 ? super : Hole);
        Call("js_prototype", prototype, constructor);
        if (super >= 0)
            Free(super);

        foreach (Node n in body.Body)
        {
            if (n is MethodDefinition { Kind: not PropertyKind.Constructor } m)
            {
                int kind = m.Kind == PropertyKind.Get ? 1 : m.Kind == PropertyKind.Set ? 2 : 0;
                int method = Temp();
                if (m.Key is PrivateIdentifier p)
                {
                    string text = "#" + p.Name;
                    NewClosure(scopes.Functions[m.Value], method, kind == 1 ? "get " + text : kind == 2 ? "set " + text : text);
                    Call("js_set_home", S, method, m.Static ? constructor : prototype);
                    if (m.Static)
                    {
                        ReadTo(c.PrivateNames[p.Name], null, S);
                        CallChecked("js_private_add", S, constructor, S, method, (ulong)kind);
                    }
                    else
                        Initialise(c.PrivateMethods[m], method);
                }
                else
                {
                    int key = Key(m.Key, m.Computed);
                    NewClosure(scopes.Functions[m.Value], method, 0UL);
                    CallChecked("js_method", S, m.Static ? constructor : prototype, key, method, (ulong)kind);
                    Free(key);
                }
                Free(method);
            }
            else if (n is PropertyDefinition { Computed: true } field)
            {
                int key = Key(field.Key, true);
                Initialise(c.ComputedKeys[field], key);
                Free(key);
            }
        }
        if (c.Inner != null)
            Initialise(c.Inner, constructor);
        if (c.Fields != null)
        {
            int fields = Temp();
            NewClosure(c.Fields, fields, 0UL);
            Call("js_set_fields", S, constructor, fields);
            Free(fields);
        }
        if (c.Statics != null)
        {
            int statics = Temp();
            NewClosure(c.Statics, statics, 0UL);
            CallChecked("js_static_fields", S, constructor, statics);
            Free(statics);
        }
        Move(constructor, t);
        Free(prototype);
        Free(constructor);
        LeaveScope(c.Scope);
    }

    /* The body of a function that gives an object, or the class, its fields. */
    private void Fields()
    {
        ClassInfo c = function.Class!;
        int self = Temp();
        ReadTo(function.This!, null, self);
        /* Methods first, because the initialisers can use them. */
        foreach (Node n in function.Members)
            if (n is MethodDefinition m)
            {
                ReadTo(c.PrivateNames[((PrivateIdentifier)m.Key).Name], null, S);
                ReadTo(c.PrivateMethods[m], null, S2);
                CallChecked("js_private_add", S, self, S, S2, m.Kind == PropertyKind.Get ? 1UL : m.Kind == PropertyKind.Set ? 2UL : 0);
            }
        foreach (Node n in function.Members)
        {
            if (n is StaticBlock b)
                InScope(b, b.Body, () => Statements(b.Body));
            if (n is not PropertyDefinition p)
                continue;
            int value = Temp();
            string? name = p.Key is PrivateIdentifier hidden ? "#" + hidden.Name : NameOf(p.Key, p.Computed);
            if (p.Value != null)
                Into(p.Value, value, name);
            else
                Set(value, Undefined);
            if (p.Key is PrivateIdentifier k)
            {
                ReadTo(c.PrivateNames[k.Name], null, S);
                CallChecked("js_private_add", S, self, S, value, 3UL);
            }
            else if (name != null)
                CallChecked("js_define", S, self, name, value);
            else
            {
                int key = Temp();
                if (p.Computed)
                    ReadTo(c.ComputedKeys[p], null, key);
                else
                    Into(p.Key, key);
                if (IsAnonymousFunction(p.Value))
                    Call("js_name_function", S, value, key);
                CallChecked("js_define", S, self, key, value);
                Free(key);
            }
            Free(value);
        }
        Free(self);
    }

    /* ---- Generators and asynchronous functions ---------------------------------------- */

    /* A function that can wait has two parts: one that binds the parameters, and one that goes on after each wait. Its
     * variables are in a block then: the place where it goes on, why it waits, the scope of the closure, the registers. */
    private const short StateKind = 8, StateScope = 16, StateRegisters = 24;
    private const int KindYield = 0, KindAwait = 1, KindResult = 3;

    private bool inResume;
    private int state = -1, resumeSymbol;
    private readonly List<int> resumePoints = [];
    private Emitter? startCode;
    private int startSize;

    private void Suspendable(int self, TryFrame? starting)
    {
        int r = Temp(true);
        /* The size is known when all is done. */
        code.Emit(Ins.LoadSym(0, (uint)module.StateLayout));
        startSize = code.Count;
        code.Emit(Ins.Set(1, 0));
        code.Emit(Ins.Syscall(2, (byte)r, 0x00F0, 0x01));
        SlowIf(r, false, () => Call("js_out_of_memory", S));
        code.Emit(Ins.Math2(Math2Op.Shl, DType.UInt64, (byte)self, (byte)Const(32UL), S));
        code.Emit(Ins.Load(DType.UInt64, S, S, FnScope));
        StorePointer(S, r, StateScope);
        state = r;
        Free(self);

        SaveRegisters();
        resumeSymbol = module.ResumeOf(function);
        code.Emit(Ins.Mov((byte)self, S));
        if (function.IsGenerator)
            Call("js_generator", S, S, Arg.Symbol(resumeSymbol), r);
        else
            Call("js_async", S, Arg.Symbol(resumeSymbol), r);
        code.Emit(Ins.Ret(S));
        if (starting != null)
        {
            code.Mark(starting.Catch);
            Call("js_async_failed", S);
            code.Emit(Ins.Ret(S));
            frames.Remove(starting);
        }
        FinishSlowCode();
        code.Mark(throwLabel ??= code.NewLabel());
        code.Emit(Ins.Set(S, ExceptionMark));
        code.Emit(Ins.Ret(S));
        throwLabel = null;
        WriteKept();
        startCode = code;

        code = new Emitter();
        inResume = true;
        code.Emit(Ins.Mov(0, (byte)state));
        code.Emit(Ins.Load(DType.UInt64, 0, S, 0));
        dispatch = code.NewLabel();
        code.JumpIf(S, dispatch);
        LoadRegisters();

    }

    private int dispatch;

    private void FinishResume()
    {
        /* The places to go on, after the code because only now all are known. */
        code.Mark(dispatch);
        for (int i = 0; i < resumePoints.Count; i++)
        {
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const((ulong)i + 1), S2));
            code.JumpIf(S2, resumePoints[i]);
        }
        Finish(resumeSymbol);
        int start = module.Code.Count;
        startCode!.Replace(startSize, Ins.Set(1, (ulong)(StateRegisters + (highest - First + 1) * 8)));
        startCode.AppendTo(module.Code);
        module.Define(function.Symbol, start);
        Free(state);
    }

    private void StorePointer(int pointer, int block, short offset)
    {
        code.Emit(Ins.Math2(Math2Op.Shr, DType.UInt64, (byte)pointer, (byte)Const(32UL), S2));
        code.Emit(Ins.Math2(Math2Op.Or, DType.UInt64, S2, (byte)Const(0xFFFFUL << 48), S2));
        code.Emit(Ins.Store(DType.UInt64, (byte)block, S2, offset));
    }

    private void SaveRegisters()
    {
        for (int r = First; r <= highest; r++)
            if (used[r] && r != state)
            {
                short at = (short)(StateRegisters + (r - First) * 8);
                if (isPointer[r])
                    StorePointer(r, state, at);
                else
                    code.Emit(Ins.Store(DType.UInt64, (byte)state, (byte)r, at));
            }
    }

    private void LoadRegisters()
    {
        for (int r = First; r <= highest; r++)
            if (used[r] && r != state)
            {
                code.Emit(Ins.Load(DType.UInt64, (byte)state, (byte)r, (short)(StateRegisters + (r - First) * 8)));
                if (isPointer[r])
                    code.Emit(Ins.Math2(Math2Op.Shl, DType.UInt64, (byte)r, (byte)Const(32UL), (byte)r));
            }
    }

    /// <summary>Returns a value to the caller and goes on when it comes back, with the mode in r1 and a value in r2.</summary>
    private void Wait(int value, ulong kind)
    {
        SaveRegisters();
        int here = code.NewLabel();
        resumePoints.Add(here);
        Move(value, S);
        code.Emit(Ins.Store(DType.UInt64, (byte)state, (byte)Const((ulong)resumePoints.Count), 0));
        code.Emit(Ins.Store(DType.UInt64, (byte)state, (byte)Const(kind), StateKind));
        code.Emit(Ins.Ret(S));
        code.Mark(here);
        LoadRegisters();
    }

    private void ThrowIfAsked()
    {
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, 1, (byte)Const(1UL), S));
        SlowIf(S, true, () =>
        {
            Call("js_throw", S, 2);
            code.Jump(Handler);
        });
    }

    private void Await(int value, int t)
    {
        Wait(value, KindAwait);
        ThrowIfAsked();
        Move(2, t);
    }

    /* After a `yield`: the value, an exception, or a return. */
    private void Resumed(int t)
    {
        ThrowIfAsked();
        int normal = code.NewLabel();
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, 1, (byte)Const(2UL), S));
        code.JumpIfNot(S, normal);
        int value = Temp();
        Move(2, value);
        if (function.IsAsync)
            Await(value, value);
        Leave(new Exit(null, false), value);
        Free(value);
        code.Mark(normal);
        Move(2, t);
    }

    private void Yield(YieldExpression y, int t)
    {
        int value = Temp();
        if (y.Argument == null)
            Set(value, Undefined);
        else
            Into(y.Argument, value);
        if (y.Delegate)
            Delegate(value, t);
        else
        {
            if (function.IsAsync)
                Await(value, value);
            Wait(value, KindYield);
            Resumed(t);
        }
        Free(value);
    }

    /* yield*: passes all calls on until the inner iterator ends. */
    private void Delegate(int value, int t)
    {
        int it = Temp(), mode = Temp(), result = Temp();
        CallChecked(function.IsAsync ? "js_async_iterate" : "js_iterate", it, value);
        Set(mode, 0);
        Set(value, Undefined);
        int again = code.NewLabel(), ended = code.NewLabel(), leave = code.NewLabel();
        loops++;
        code.Mark(again);
        CallChecked("js_delegate", result, it, mode, value);
        /* The inner iterator has no `return`. */
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)result, (byte)Const(Hole), S));
        code.JumpIf(S, leave);
        if (function.IsAsync)
            Await(result, result);
        CallChecked("js_delegate_result", result, result, function.IsAsync ? 1UL : 0);
        Call("js_delegate_done", S);
        code.JumpIf(S, ended);
        Wait(result, (ulong)(function.IsAsync ? KindYield : KindResult));
        Move(1, mode);
        Move(2, value);
        code.Jump(again);
        loops--;
        code.Mark(ended);
        Move(result, value);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)mode, (byte)Const(2UL), S));
        int normal = code.NewLabel();
        code.JumpIfNot(S, normal);
        code.Mark(leave);
        if (function.IsAsync)
            Await(value, value);
        Leave(new Exit(null, false), value);
        code.Mark(normal);
        Move(result, t);
        Free(result);
        Free(mode);
        Free(it);
    }

    private void ImportLater(ImportExpression i, int t)
    {
        IModule m = function.Module.Sources[i];
        Call("js_import", t, Arg.Symbol(module.LoaderOf((SourceModule)m)));
    }
}
