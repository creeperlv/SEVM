using Acornima;
using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

public sealed partial class FunctionCompiler
{
    /* ---- Values ------------------------------------------------------------- */

    private static Expression Bare(Expression e)
    {
        while (e is ParenthesizedExpression p)
            e = p.Expression;
        return e;
    }

    /// <summary>The value of an expression that is constant.</summary>
    private ulong? ConstantOf(Node node) => node switch
    {
        NumericLiteral n => BitConverter.DoubleToUInt64Bits(n.Value),
        BooleanLiteral b => b.Value ? True : False,
        NullLiteral => Null,
        ParenthesizedExpression p => ConstantOf(p.Expression),
        UnaryExpression { Operator: Operator.UnaryNegation, Argument: NumericLiteral n } => BitConverter.DoubleToUInt64Bits(-n.Value),
        UnaryExpression { Operator: Operator.Void, Argument: Literal } => Undefined,
        Identifier id when scopes.References.TryGetValue(id, out Variable? v) && v == null => id.Name switch
        {
            "undefined" => Undefined,
            "NaN" => 0x7FF8000000000000,
            "Infinity" => BitConverter.DoubleToUInt64Bits(double.PositiveInfinity),
            _ => null
        },
        _ => null
    };

    /// <summary>The value in a register that must not be changed.</summary>
    private Val Value(Expression e, string? name = null)
    {
        e = Bare(e);
        if (ConstantOf(e) is { } c && kept.TryGetValue((ConstantKind.Value, c), out int k))
            return new Val(k, false);
        if (e is Identifier id && scopes.References[id] is { } v)
            return Read(v, id);
        if (e is ThisExpression && IsPlainThis(e, out int self))
            return new Val(self, false);
        int t = Temp();
        Into(e, t, name);
        return new Val(t, true);
    }

    private bool IsPlainThis(Node e, out int register)
    {
        Variable v = scopes.References[e]!;
        register = v.Register;
        return v.Register >= 0 && v.Slot < 0 && v.Scope.Function == function && v.Scope.Function.Kind != FunctionKind.DerivedConstructor;
    }

    /// <summary>The same if other expressions run before the value is used.</summary>
    private Val Stable(Expression e, params Node?[] later)
    {
        Val v = Value(e);
        if (v.Owned || Bare(e) is not Identifier id || scopes.References[id] is not { Assignments: > 0 } x || !later.Any(n => n != null && Changes(n, x)))
            return v;
        int t = Temp();
        Move(v.R, t);
        return new Val(t, true);
    }

    private bool Changes(Node n, Variable v)
    {
        if (n is AssignmentExpression or UpdateExpression or Identifier)
        {
            Node target = n is AssignmentExpression a ? a.Left : n is UpdateExpression u ? u.Argument : n;
            if (n is not Identifier && target is Identifier id && scopes.References.TryGetValue(id, out Variable? x) && x == v)
                return true;
            if (target is DestructuringPattern && Mentions(target, v))
                return true;
        }
        foreach (Node c in n.ChildNodes)
            if (c is not (FunctionExpression or ArrowFunctionExpression) && Changes(c, v))
                return true;
        return false;
    }

    private bool Mentions(Node n, Variable v) =>
        n is Identifier id ? scopes.References.TryGetValue(id, out Variable? x) && x == v : n.ChildNodes.Any(c => Mentions(c, v));

    /// <summary>An expression whose value nobody uses.</summary>
    private void Effect(Expression e)
    {
        e = Bare(e);
        switch (e)
        {
            case UpdateExpression u:
                Update(u, -1);
                return;
            case AssignmentExpression a:
                Assign(a, -1);
                return;
            case SequenceExpression s:
                foreach (Expression x in s.Expressions)
                    Effect(x);
                return;
            case UnaryExpression { Operator: Operator.Void } u:
                Effect(u.Argument);
                return;
            case LogicalExpression { Operator: not Operator.NullishCoalescing } l:
                int end = code.NewLabel();
                Branch(l.Left, end, l.Operator == Operator.LogicalOr);
                Effect(l.Right);
                code.Mark(end);
                return;
            case Literal:
                return;
        }
        Free(Value(e));
    }

    /// <summary>
    /// The value of an expression in a register that nothing else uses yet. For the expressions of
    /// <see cref="WritesLast"/>, it can also be that of a variable: they write it at the very end.
    /// </summary>
    private void Into(Expression e, int t, string? name = null)
    {
        e = Bare(e);
        if (ConstantOf(e) is { } c)
        {
            Set(t, c);
            return;
        }
        switch (e)
        {
            case StringLiteral s:
                Text(s.Value, t);
                break;
            case Identifier id:
                if (scopes.References[id] is { } v)
                    ReadTo(v, id, t);
                else
                    Global(id, t);
                break;
            case ThisExpression:
                This(scopes.References[e]!, t);
                break;
            case LogicalExpression l:
                Logical(l, t);
                break;
            case BinaryExpression b:
                Binary(b, t);
                break;
            case UpdateExpression u:
                Update(u, t);
                break;
            case UnaryExpression u:
                Unary(u, t);
                break;
            case AssignmentExpression a:
                Assign(a, t);
                break;
            case ConditionalExpression x:
                int otherwise = code.NewLabel(), end = code.NewLabel();
                Branch(x.Test, otherwise, false);
                Into(x.Consequent, t, name);
                code.Jump(end);
                code.Mark(otherwise);
                Into(x.Alternate, t, name);
                code.Mark(end);
                break;
            case SequenceExpression s:
                for (int i = 0; i < s.Expressions.Count - 1; i++)
                    Effect(s.Expressions[i]);
                Into(s.Expressions[^1], t);
                break;
            case MemberExpression m:
                Member(m, t);
                break;
            case ChainExpression x:
                Chain(x, t);
                break;
            case CallExpression x:
                CallOf(x, t);
                break;
            case NewExpression x:
                New(x, t);
                break;
            case FunctionExpression or ArrowFunctionExpression:
                Closure(e, t, name);
                break;
            case ClassExpression x:
                Class(x, x.Id, x.SuperClass, x.Body, t, name);
                break;
            case ArrayExpression a:
                ArrayLiteral(a.Elements, t);
                break;
            case ObjectExpression o:
                ObjectLiteral(o, t);
                break;
            case TemplateLiteral x:
                Template(x, t);
                break;
            case TaggedTemplateExpression x:
                Tagged(x, t);
                break;
            case MetaProperty:
                ReadTo(scopes.References[e]!, null, t);
                break;
            case YieldExpression y:
                Yield(y, t);
                break;
            case AwaitExpression a:
                Into(a.Argument, t);
                Await(t, t);
                break;
            case ImportExpression i:
                ImportLater(i, t);
                break;
            default:
                throw new JsException(Codes.Unsupported, $"{e.TypeText} is not supported", e);
        }
    }

    /// <summary>`Into` writes the register only when it does not read anything else after that.</summary>
    private static bool WritesLast(Expression e) => Bare(e) is Literal or Identifier or ThisExpression or CallExpression or NewExpression or MemberExpression
        or FunctionExpression or ArrowFunctionExpression or AwaitExpression
        || Bare(e) is BinaryExpression and not LogicalExpression || Bare(e) is UnaryExpression and not UpdateExpression;

    /// <summary>Assigns an expression to a variable that is in a register.</summary>
    private void IntoVariable(Variable v, Expression e, string? name)
    {
        /* If something here can still read the variable after an exception, it must keep its value until all went well. */
        if (WritesLast(e) && (!HasHandler || Inference.IsNumber(types.Of(e)) && Bare(e) is BinaryExpression))
        {
            Into(e, v.Register, name);
            return;
        }
        Val x = Value(e, name);
        Move(x.R, v.Register);
        Free(x);
    }

    private static readonly HashSet<string> knownGlobals =
    [
        "Object", "Function", "Array", "String", "Number", "Boolean", "Symbol", "Math", "JSON", "Map", "Set", "Promise", "Error", "TypeError", "RangeError",
        "SyntaxError", "ReferenceError", "EvalError", "URIError", "AggregateError", "globalThis", "parseInt", "parseFloat", "isNaN", "isFinite", "queueMicrotask"
    ];
    private static readonly HashSet<string> urtGlobals = ["console", "performance", "setTimeout", "clearTimeout", "setInterval", "clearInterval", "setImmediate", "clearImmediate"];

    private void WarnAbout(Identifier id)
    {
        if (draft == null && !knownGlobals.Contains(id.Name) && !(module.Options.Urt && urtGlobals.Contains(id.Name)))
            module.Warn(Codes.UndefinedName, $"'{id.Name}' is not defined" + (urtGlobals.Contains(id.Name) ? "; it needs the option --urt" : ""), function.Module.File, id);
    }

    private void Global(Identifier id, int t)
    {
        WarnAbout(id);
        GetGlobal(id.Name, t);
    }

    private void This(Variable v, int t)
    {
        ReadTo(v, null, t);
        if (v.Scope.Function.Kind != FunctionKind.DerivedConstructor)
            return;
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)t, (byte)Const(Uninit), S));
        SlowIf(S, true, () => Error(ErrorNoSuper, 0UL));
    }

    /* ---- Operators ----------------------------------------------------------- */

    private void Binary(BinaryExpression b, int t)
    {
        if (b.Operator is Operator.In && b.Left is PrivateIdentifier p)
        {
            Val target = Value(b.Right);
            ReadTo(scopes.References[p]!, null, S);
            CallChecked("js_private_has", t, target, S);
            Free(target);
            return;
        }
        if (Comparison(b.Operator) != null)
        {
            BooleanInto(b, t);
            return;
        }
        Val l = Stable(b.Left, b.Right), r = Value(b.Right);
        Operate(b.Operator, l, types.Of(b.Left), r, types.Of(b.Right), t);
        Free(r);
        Free(l);
    }

    private void Operate(Operator op, Val a, JsType x, Val b, JsType y, int t)
    {
        if (op is Operator.In or Operator.InstanceOf)
        {
            CallChecked(op == Operator.In ? "js_in" : "js_instanceof", t, a, b);
            return;
        }
        Math2Op? simple = op switch
        {
            Operator.Addition => Math2Op.Add,
            Operator.Subtraction => Math2Op.Sub,
            Operator.Multiplication => Math2Op.Mul,
            Operator.Division => Math2Op.Div,
            Operator.Remainder => Math2Op.Mod,
            _ => null
        };
        void SlowPath()
        {
            if (op == Operator.Addition)
                CallChecked("js_add", t, a, b);
            else
                CallChecked("js_arithmetic", t, a, b, (ulong)NumberOf(op));
        }
        if (op == Operator.Exponentiation || (simple == Math2Op.Add && (x == JsType.String || y == JsType.String)) || (!module.Options.Optimize && simple == null))
            SlowPath();
        else if (simple is { } s)
        {
            if (Inference.IsNumber(x) && Inference.IsNumber(y))
            {
                code.Emit(Ins.Math2(s, DType.Double, (byte)a.R, (byte)b.R, (byte)t));
                return;
            }
            /* The marks of all other types are NaN for this instruction, and the result is one too. */
            int r = isVariable[t] || t == a.R || t == b.R ? S : t;
            int slow = code.NewLabel(), done = code.NewLabel();
            code.Emit(Ins.Math2(s, DType.Double, (byte)a.R, (byte)b.R, (byte)r));
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.Double, (byte)r, (byte)r, S2));
            code.JumpIfNot(S2, slow);
            Move(r, t);
            code.Mark(done);
            Slow(() =>
            {
                code.Mark(slow);
                SlowPath();
                code.Jump(done);
            });
        }
        else
        {
            int slow = code.NewLabel(), done = code.NewLabel();
            bool canFail = ToInt32(a.R, x, S, slow) | ToInt32(b.R, y, S3, slow);
            (Math2Op bit, DType type) = op switch
            {
                Operator.BitwiseAnd => (Math2Op.And, DType.Int32),
                Operator.BitwiseOr => (Math2Op.Or, DType.Int32),
                Operator.BitwiseXor => (Math2Op.Xor, DType.Int32),
                Operator.LeftShift => (Math2Op.Shl, DType.Int32),
                Operator.RightShift => (Math2Op.Shr, DType.Int32),
                _ => (Math2Op.Shr, DType.UInt32)
            };
            code.Emit(Ins.Math2(bit, type, S, S3, S));
            code.Emit(Ins.Cvt(type, DType.Double, S, (byte)t));
            code.Mark(done);
            if (canFail)
                Slow(() =>
                {
                    code.Mark(slow);
                    SlowPath();
                    code.Jump(done);
                });
        }
    }

    private static int NumberOf(Operator op) => op switch
    {
        Operator.Subtraction => 1, Operator.Multiplication => 2, Operator.Division => 3, Operator.Remainder => 4, Operator.Exponentiation => 5,
        Operator.BitwiseAnd => 6, Operator.BitwiseOr => 7, Operator.BitwiseXor => 8, Operator.LeftShift => 9, Operator.RightShift => 10, _ => 11
    };

    /* An integer in the low 32 bits. Returns whether it can jump to the slow code. */
    private bool ToInt32(int r, JsType type, int to, int slow)
    {
        if (type != JsType.Int32)
        {
            /* Below 2^63 the conversion keeps the low bits. Other types are NaN and fail too. */
            code.Emit(Ins.Math1(Math1Op.Abs, DType.Double, (byte)r, S2));
            code.Emit(Ins.Cmp(CmpOp.Lt, DType.Double, S2, (byte)Const(9223372036854775808.0), S2));
            code.JumpIfNot(S2, slow);
        }
        code.Emit(Ins.Cvt(DType.Double, DType.Int64, (byte)r, (byte)to));
        return type != JsType.Int32;
    }

    private void Unary(UnaryExpression u, int t)
    {
        switch (u.Operator)
        {
            case Operator.LogicalNot:
                BooleanInto(u, t);
                return;
            case Operator.TypeOf:
                if (Bare(u.Argument) is Identifier id && scopes.References[id] == null && ConstantOf(id) == null)
                {
                    CallChecked("js_typeof_global", t, id.Name);
                    return;
                }
                Val v = Value(u.Argument);
                Call("js_typeof", t, v);
                Free(v);
                return;
            case Operator.Void:
                Effect(u.Argument);
                Set(t, Undefined);
                return;
            case Operator.Delete:
                Delete(Bare(u.Argument), t);
                return;
            case Operator.BitwiseNot:
                Val x = Value(u.Argument);
                Operate(Operator.BitwiseXor, x, types.Of(u.Argument), new Val(Const(-1.0), false), JsType.Int32, t);
                Free(x);
                return;
            case Operator.UnaryNegation or Operator.UnaryPlus:
                Val n = Value(u.Argument);
                int number = Number(n, types.Of(u.Argument), t);
                if (u.Operator == Operator.UnaryNegation)
                    code.Emit(Ins.Math1(Math1Op.Neg, DType.Double, (byte)number, (byte)t));
                else
                    Move(number, t);
                Free(n);
                return;
        }
        throw new JsException(Codes.Unsupported, $"the operator {u.Operator} is not supported", u);
    }

    /// <summary>A register with the number of a value: its own, or S.</summary>
    private int Number(Val v, JsType type, int t)
    {
        if (Inference.IsNumber(type))
            return v.R;
        Move(v.R, S3);
        code.Emit(Ins.Cmp(CmpOp.Gte, DType.UInt64, S3, (byte)Const(Undefined), S2));
        SlowIf(S2, true, () => CallChecked("js_to_number", S3, S3));
        return S3;
    }

    private void Logical(LogicalExpression l, int t)
    {
        int end = code.NewLabel();
        Into(l.Left, t);
        AfterLeft(l.Operator, types.Of(l.Left), t, end);
        Into(l.Right, t);
        code.Mark(end);
    }

    /* Jumps if the left value is the result. */
    private void AfterLeft(Operator op, JsType type, int t, int end)
    {
        if (op is Operator.NullishCoalescing or Operator.NullishCoalescingAssignment)
        {
            IsNullish(t, S);
            code.JumpIfNot(S, end);
        }
        else
            Truthy(t, type, end, op is Operator.LogicalOr or Operator.LogicalOrAssignment);
    }

    private void IsNullish(int r, int to)
    {
        code.Emit(Ins.Math2(Math2Op.And, DType.UInt64, (byte)r, (byte)Const(~1UL), (byte)to));
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)to, (byte)Const(Undefined), (byte)to));
    }

    /* ---- Conditions ----------------------------------------------------------- */

    private void BooleanInto(Expression e, int t)
    {
        if (e is BinaryExpression b && Inference.IsNumber(types.Of(b.Left)) && Inference.IsNumber(types.Of(b.Right)) && Comparison(b.Operator) is { } op)
        {
            Val l = Stable(b.Left, b.Right), r = Value(b.Right);
            code.Emit(Ins.Cmp(op, DType.Double, (byte)l.R, (byte)r.R, S));
            code.Emit(Ins.Math2(Math2Op.Or, DType.UInt64, S, (byte)Const(False), (byte)t));
            Free(r);
            Free(l);
            return;
        }
        int yes = code.NewLabel(), end = code.NewLabel();
        Branch(e, yes, true);
        Set(t, False);
        code.Jump(end);
        code.Mark(yes);
        Set(t, True);
        code.Mark(end);
    }

    private static CmpOp? Comparison(Operator op) => op switch
    {
        Operator.LessThan => CmpOp.Lt,
        Operator.LessThanOrEqual => CmpOp.Lte,
        Operator.GreaterThan => CmpOp.Gt,
        Operator.GreaterThanOrEqual => CmpOp.Gte,
        Operator.Equality or Operator.StrictEquality => CmpOp.Eq,
        Operator.Inequality or Operator.StrictInequality => CmpOp.Neq,
        _ => null
    };

    private void JumpWhen(int register, bool when, int target)
    {
        if (when)
            code.JumpIf(register, target);
        else
            code.JumpIfNot(register, target);
    }

    /// <summary>Jumps if the condition is true, or false. Else the code goes on.</summary>
    private void Branch(Expression e, int target, bool when)
    {
        e = Bare(e);
        switch (e)
        {
            case BooleanLiteral b:
                if (b.Value == when)
                    code.Jump(target);
                return;
            case UnaryExpression { Operator: Operator.LogicalNot } n:
                Branch(n.Argument, target, !when);
                return;
            case LogicalExpression { Operator: Operator.LogicalAnd or Operator.LogicalOr } l:
                if (l.Operator == Operator.LogicalOr == when)
                {
                    Branch(l.Left, target, when);
                    Branch(l.Right, target, when);
                }
                else
                {
                    int skip = code.NewLabel();
                    Branch(l.Left, skip, !when);
                    Branch(l.Right, target, when);
                    code.Mark(skip);
                }
                return;
            case BinaryExpression b when Comparison(b.Operator) is { } op:
                Compare(b, op, target, when);
                return;
        }
        Val v = Value(e);
        Truthy(v.R, types.Of(e), target, when);
        Free(v);
    }

    private void Compare(BinaryExpression b, CmpOp op, int target, bool when)
    {
        JsType x = types.Of(b.Left), y = types.Of(b.Right);
        bool isStrict = b.Operator is Operator.StrictEquality or Operator.StrictInequality;
        bool isEquality = op is CmpOp.Eq or CmpOp.Neq;
        if (isEquality && op == CmpOp.Neq)
            when = !when;

        /* With undefined, null, true and false, the bits decide. */
        if (isEquality)
            for (int side = 0; side < 2; side++)
                if (ConstantOf(side == 0 ? b.Right : b.Left) is { } c && c >= Undefined)
                {
                    if (!isStrict && c > Null)
                        continue;
                    Val v = Value(side == 0 ? b.Left : b.Right);
                    if (isStrict)
                        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)v.R, (byte)Const(c), S));
                    else
                        IsNullish(v.R, S);
                    JumpWhen(S, when, target);
                    Free(v);
                    return;
                }

        Val l = Stable(b.Left, b.Right), r = Value(b.Right);
        if (isEquality)
            CompareEqual(l, x, r, y, isStrict, target, when);
        else if (Inference.IsNumber(x) && Inference.IsNumber(y))
        {
            code.Emit(Ins.Cmp(op, DType.Double, (byte)l.R, (byte)r.R, S));
            JumpWhen(S, when, target);
        }
        else
        {
            /* If the opposite holds, both are numbers. Else one is NaN or no number. */
            CmpOp opposite = op switch { CmpOp.Lt => CmpOp.Gte, CmpOp.Lte => CmpOp.Gt, CmpOp.Gt => CmpOp.Lte, _ => CmpOp.Lt };
            int no = code.NewLabel(), slow = code.NewLabel(), done = code.NewLabel();
            code.Emit(Ins.Cmp(op, DType.Double, (byte)l.R, (byte)r.R, S));
            code.JumpIf(S, when ? target : done);
            code.Emit(Ins.Cmp(opposite, DType.Double, (byte)l.R, (byte)r.R, S));
            if (when)
                code.JumpIfNot(S, slow);
            else
            {
                code.JumpIf(S, target);
                code.Jump(slow);
            }
            code.Mark(done);
            Slow(() =>
            {
                /* 0 less, 1 equal, 2 greater, 3 not comparable, 4 exception */
                code.Mark(slow);
                Call("js_compare", S, l.R, r.R);
                code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(4UL), S2));
                code.JumpIf(S2, Handler);
                if (op == CmpOp.Gte)
                    code.Emit(Ins.Math2(Math2Op.Sub, DType.UInt64, S, (byte)Const(1UL), S));
                code.Emit(op switch
                {
                    CmpOp.Lt => Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(0UL), S),
                    CmpOp.Gt => Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(2UL), S),
                    _ => Ins.Cmp(CmpOp.Lt, DType.UInt64, S, (byte)Const(2UL), S)
                });
                JumpWhen(S, when, target);
                code.Jump(done);
            });
        }
        Free(r);
        Free(l);
    }

    private void CompareEqual(Val l, JsType x, Val r, JsType y, bool isStrict, int target, bool when)
    {
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.Double, (byte)l.R, (byte)r.R, S));
        if (Inference.IsNumber(x) && Inference.IsNumber(y) || (isStrict && (Inference.IsNumber(x) || Inference.IsNumber(y))))
        {
            JumpWhen(S, when, target);
            return;
        }
        int done = code.NewLabel(), slow = code.NewLabel();
        int yes = when ? target : done, no = when ? done : target;
        if (isStrict)
        {
            if (x != JsType.String && y != JsType.String)
                code.JumpIf(S, yes);
            /* The same bits are equal, except for NaN, which is below undefined. */
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)l.R, (byte)r.R, S));
            int other = code.NewLabel();
            code.JumpIfNot(S, other);
            code.Emit(Ins.Cmp(CmpOp.Gte, DType.UInt64, (byte)l.R, (byte)Const(Undefined), S));
            JumpWhen(S, when, target);
            code.Jump(done);
            code.Mark(other);
            /* Different bits can only be equal strings. */
            code.Emit(Ins.Math2(Math2Op.Shr, DType.UInt64, (byte)l.R, (byte)Const(48UL), S));
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(0xFFFCUL), S));
            code.JumpIf(S, slow);
            if (!when)
                code.Jump(target);
        }
        else
        {
            code.JumpIf(S, yes);
            code.Jump(slow);
        }
        code.Mark(done);
        Slow(() =>
        {
            code.Mark(slow);
            Call(isStrict ? "js_strict_equals" : "js_equals", S, l.R, r.R);
            if (!isStrict)
            {
                code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(2UL), S2));
                code.JumpIf(S2, Handler);
            }
            code.JumpIf(S, yes);
            code.Jump(no);
        });
    }

    private void Truthy(int r, JsType type, int target, bool when)
    {
        if (type == JsType.Boolean)
        {
            code.Emit(Ins.Math2(Math2Op.And, DType.UInt64, (byte)r, (byte)Const(1UL), S));
            JumpWhen(S, when, target);
            return;
        }
        int done = code.NewLabel(), yes = when ? target : done, no = when ? done : target;
        if (Inference.IsNumber(type))
        {
            /* NaN is neither below nor above 0. */
            code.Emit(Ins.Cmp(CmpOp.Lt, DType.Double, (byte)r, (byte)Const(0UL), S));
            code.JumpIf(S, yes);
            code.Emit(Ins.Cmp(CmpOp.Gt, DType.Double, (byte)r, (byte)Const(0UL), S));
            JumpWhen(S, when, target);
            code.Mark(done);
            return;
        }
        int slow = code.NewLabel();
        if (type != JsType.String)
        {
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)r, (byte)Const(True), S));
            code.JumpIf(S, yes);
            code.Emit(Ins.Cmp(CmpOp.Gte, DType.UInt64, (byte)r, (byte)Const(FirstObject), S));
            code.JumpIf(S, yes);
        }
        code.Jump(slow);
        code.Mark(done);
        Slow(() =>
        {
            code.Mark(slow);
            if (type != JsType.String)
            {
                /* undefined, null and false are between the numbers and the strings. */
                int call = code.NewLabel();
                code.Emit(Ins.Cmp(CmpOp.Lt, DType.UInt64, (byte)r, (byte)Const(Undefined), S));
                code.JumpIf(S, call);
                code.Emit(Ins.Cmp(CmpOp.Lt, DType.UInt64, (byte)r, (byte)Const(FirstReference), S));
                code.JumpIf(S, no);
                code.Mark(call);
            }
            Call("js_truthy", S, r);
            code.JumpIf(S, yes);
            code.Jump(no);
        });
    }

    /* ---- Properties ------------------------------------------------------------ */

    /// <summary>The atom of a key that is known, or null. Indices of elements are numbers.</summary>
    private static string? NameOf(Node key, bool computed)
    {
        string? name = key switch
        {
            Identifier id when !computed => id.Name,
            StringLiteral s => s.Value,
            _ => null
        };
        return name != null && !IsIndex(name) ? name : null;
    }

    private static bool IsIndex(string s) => uint.TryParse(s, System.Globalization.NumberStyles.None, null, out uint i) && i != uint.MaxValue && i.ToString() == s;

    private void Member(MemberExpression m, int t)
    {
        if (m.Object is Super)
        {
            SuperGet(m, t);
            return;
        }
        Val o = Stable(m.Object, m.Computed ? m.Property : null);
        StopAtNullish(m.Optional, o.R);
        MemberOf(m, o.R, t);
        Free(o);
    }

    /* The property of an object that has been evaluated. */
    private void MemberOf(MemberExpression m, int o, int t)
    {
        if (m.Property is PrivateIdentifier p)
        {
            ReadTo(scopes.References[p]!, null, S);
            CallChecked("js_private_get", t, o, S);
        }
        else if (NameOf(m.Property, m.Computed) is { } name)
            GetName(o, name, t);
        else
        {
            Val k = Value(m.Property);
            GetElement(o, k.R, types.Of(m.Property), t);
            Free(k);
        }
    }

    private void SuperGet(MemberExpression m, int t)
    {
        Variable self = scopes.References[m.Object]!;
        int key = Temp(), receiver = Temp();
        This(scopes.References[m]!, receiver);
        if (NameOf(m.Property, m.Computed) is { } name)
            Text(name, key);
        else
            Into(m.Property, key);
        ReadTo(self, null, S);
        CallChecked("js_super_get", t, S, key, receiver);
        Free(receiver);
        Free(key);
    }

    private void Delete(Expression e, int t)
    {
        if (e is ChainExpression c)
        {
            int outer = chainEnd, end = code.NewLabel();
            chainEnd = code.NewLabel();
            Delete(Bare(c.Expression), t);
            code.Jump(end);
            code.Mark(chainEnd);
            Set(t, True);
            code.Mark(end);
            chainEnd = outer;
            return;
        }
        if (e is not MemberExpression m)
        {
            Effect(e);
            Set(t, True);
            return;
        }
        if (m.Object is Super)
        {
            Error(ErrorDeleteSuper, 0UL);
            return;
        }
        Val o = Stable(m.Object, m.Computed ? m.Property : null);
        StopAtNullish(m.Optional, o.R);
        if (NameOf(m.Property, m.Computed) is { } name)
            CallChecked("js_delete", t, o, name);
        else
        {
            Val k = Value(m.Property);
            CallChecked("js_delete", t, o, k);
            Free(k);
        }
        Free(o);
    }

    /* ---- Optional chains --------------------------------------------------------- */

    private int chainEnd = -1;

    private void Chain(ChainExpression x, int t)
    {
        int outer = chainEnd, end = code.NewLabel();
        chainEnd = code.NewLabel();
        Into(x.Expression, t);
        code.Jump(end);
        code.Mark(chainEnd);
        Set(t, Undefined);
        code.Mark(end);
        chainEnd = outer;
    }

    private void StopAtNullish(bool isOptional, int r)
    {
        if (!isOptional)
            return;
        IsNullish(r, S);
        code.JumpIf(S, chainEnd);
    }

    /* ---- Calls --------------------------------------------------------------------- */

    /// <summary>The text of a callee in messages.</summary>
    private static string Describe(Node e) => e switch
    {
        Identifier id => id.Name,
        ThisExpression => "this",
        Super => "(intermediate value)",
        ParenthesizedExpression p => Describe(p.Expression),
        ChainExpression c => Describe(c.Expression),
        CallExpression c => Describe(c.Callee) + "(...)",
        MemberExpression { Property: PrivateIdentifier p } m => Describe(m.Object) + ".#" + p.Name,
        MemberExpression { Computed: false } m => Describe(m.Object) + "." + ((Identifier)m.Property).Name,
        MemberExpression m => Describe(m.Object) + "[" + (m.Property is StringLiteral s ? "\"" + s.Value + "\"" : m.Property is Literal l ? l.Raw : Describe(m.Property)) + "]",
        Literal l => l.Raw,
        _ => "(intermediate value)"
    };

    private void CallOf(CallExpression x, int t)
    {
        Expression callee = Bare(x.Callee);
        if (callee is Super)
        {
            SuperCall(x, t);
            return;
        }
        Node[] arguments = [.. x.Arguments];
        Val f, self = new(-1, false);
        if (callee is MemberExpression m)
        {
            int r = Temp();
            if (m.Object is Super)
            {
                int receiver = Temp();
                This(scopes.References[m]!, receiver);
                self = new Val(receiver, true);
                SuperGet(m, r);
            }
            else
            {
                self = Stable(m.Object, [m.Computed ? m.Property : null, .. arguments]);
                StopAtNullish(m.Optional, self.R);
                MemberOf(m, self.R, r);
            }
            f = new Val(r, true);
        }
        else
            f = Stable(callee, arguments);
        StopAtNullish(x.Optional, f.R);
        CallWith(f, self, x.Arguments, Describe(x.Callee), t);
        Free(f);
        Free(self);
    }

    /// <summary>A call of a value with arguments from the program.</summary>
    private void CallWith(Val f, Val self, in NodeList<Expression> arguments, string text, int t)
    {
        if (arguments.Count > 12 || arguments.Any(a => a is SpreadElement))
        {
            int array = Temp();
            ArrayLiteral(arguments, array);
            CheckCallable(f.R, text, false);
            CallChecked("js_call_array", t, f, self.R >= 0 ? self.R : Undefined, array);
            Free(array);
            return;
        }
        List<Val> values = Arguments(arguments, 3);
        CheckCallable(f.R, text, true);
        for (int i = 0; i < values.Count; i++)
            if (values[i].R >= 0)
                Move(values[i].R, 3 + i);
        Move(f.R, 0);
        if (self.R >= 0)
            Move(self.R, 1);
        else
            Set(1, Undefined);
        Set(2, (ulong)arguments.Count);
        code.Emit(Ins.CallPtr((byte)(3 + arguments.Count), (byte)t, S3));
        Check(t);
        foreach (Val v in values.AsEnumerable().Reverse())
            Free(v);
    }

    /* Evaluates arguments. Those at the end that need no call go to their register at once, and have -1 here. */
    private List<Val> Arguments(in NodeList<Expression> arguments, int first)
    {
        int direct = arguments.Count;
        while (direct > 0 && IsSimple(arguments[direct - 1]))
            direct--;
        /* The one before them can use its register for the result. */
        List<Val> values = [];
        for (int i = 0; i < arguments.Count; i++)
        {
            Expression a = arguments[i];
            if (i >= direct || (i == direct - 1 && WritesLast(a) && !Bare(a).ChildNodes.Any(c => c is SpreadElement)))
            {
                Into(a, first + i);
                values.Add(new Val(-1, false));
            }
            else
                values.Add(Stable(a, [.. arguments.Skip(i + 1)]));
        }
        return values;
    }

    /// <summary>Has a value that needs no call and cannot fail.</summary>
    private bool IsSimple(Expression e)
    {
        e = Bare(e);
        return e is StringLiteral || ConstantOf(e) != null || (e is ThisExpression && IsPlainThis(e, out _))
            || (e is Identifier id && scopes.References[id] is { } v && !scopes.Checked.Contains(id) && v.Kind != VarKind.Import);
    }

    /* The address of the code goes to S3. */
    private void CheckCallable(int f, string text, bool wantsCode)
    {
        int slow = code.NewLabel(), back = code.NewLabel();
        code.Emit(Ins.Math2(Math2Op.Shr, DType.UInt64, (byte)f, (byte)Const(32UL), S));
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(0xFFFD0000UL), S));
        code.JumpIfNot(S, slow);
        code.Emit(Ins.Math2(Math2Op.Shl, DType.UInt64, (byte)f, (byte)Const(32UL), S));
        code.Emit(Ins.Load(DType.MemPtr, S, S3, ObjCode));
        code.JumpIfNot(S3, slow);
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(slow);
            Error(ErrorNotCallable, text);
        });
    }

    private void New(NewExpression x, int t)
    {
        Node[] arguments = [.. x.Arguments];
        Val f = Stable(x.Callee, arguments);
        NewWith(f, f, x.Arguments, t);
        Free(f);
    }

    private void NewWith(Val f, Val target, in NodeList<Expression> arguments, int t)
    {
        if (arguments.Count > 12 || arguments.Any(a => a is SpreadElement))
        {
            int array = Temp();
            ArrayLiteral(arguments, array);
            CallChecked("js_new_array", t, f, target, array);
            Free(array);
            return;
        }
        List<Val> values = Arguments(arguments, 3);
        for (int i = 0; i < values.Count; i++)
            if (values[i].R >= 0)
                Move(values[i].R, 3 + i);
        /* An object, or nothing if the constructor creates it itself */
        int self = Temp(), done = code.NewLabel();
        CallChecked("js_new_object", self, f, target);
        Move(f.R, 0);
        Move(self, 1);
        Set(2, (ulong)arguments.Count | IsNew);
        code.Emit(Ins.Math2(Math2Op.Shl, DType.UInt64, (byte)f.R, (byte)Const(32UL), S));
        code.Emit(Ins.Load(DType.MemPtr, S, S, ObjCode));
        code.Emit(Ins.CallPtr((byte)(3 + arguments.Count), (byte)t, S));
        Check(t);
        code.Emit(Ins.Math2(Math2Op.Shr, DType.UInt64, (byte)t, (byte)Const(48UL), S));
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(FirstObject >> 48), S));
        code.JumpIf(S, done);
        Move(self, t);
        code.Mark(done);
        Free(self);
        foreach (Val v in values.AsEnumerable().Reverse())
            Free(v);
    }

    private void SuperCall(CallExpression x, int t)
    {
        Variable self = scopes.References[x.Callee]!, receiver = scopes.References[x]!;
        FunctionInfo constructor = receiver.Scope.Function;
        int parent = Temp(), target = Temp(), result = Temp();
        ReadTo(self, null, S);
        CallChecked("js_super_constructor", parent, S);
        ReadTo(constructor.NewTarget!, null, target);
        NewWith(new Val(parent, false), new Val(target, false), x.Arguments, result);
        AfterSuper(constructor, result);
        Move(result, t);
        Free(result);
        Free(target);
        Free(parent);
    }

    /* `this` gets its value, and the object its fields. */
    private void AfterSuper(FunctionInfo constructor, int result)
    {
        ReadTo(constructor.This!, null, S);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S, (byte)Const(Uninit), S));
        SlowIf(S, false, () => Error(ErrorSuperTwice, 0UL));
        Initialise(constructor.This!, result);
        if (constructor.Class!.Fields != null)
        {
            ReadTo(constructor.Self!, null, S);
            CallChecked("js_fields", S, S, result);
        }
    }

    /* ---- Literals ------------------------------------------------------------------- */

    private void ArrayLiteral<T>(in NodeList<T> elements, int t) where T : Node?
    {
        Call("js_array", t, (ulong)elements.Count);
        foreach (Node? e in elements)
        {
            if (e == null)
            {
                Call("js_push", S, t, Hole);
                continue;
            }
            Val v = Value(e is SpreadElement s ? s.Argument : (Expression)e);
            if (e is SpreadElement)
                CallChecked("js_push_all", S, t, v);
            else
                Call("js_push", S, t, v);
            Free(v);
        }
    }

    private static bool IsAnonymousFunction(Node? e) => e is Expression x &&
        Bare(x) is ArrowFunctionExpression or FunctionExpression { Id: null } or ClassExpression { Id: null };

    private void ObjectLiteral(ObjectExpression o, int t)
    {
        int first = LiteralStart(o, t);
        if (first == 0)
            Call("js_object", t);
        foreach (Node n in o.Properties.Skip(first))
        {
            if (n is SpreadElement s)
            {
                Val from = Value(s.Argument);
                CallChecked("js_copy_properties", S, t, from);
                Free(from);
                continue;
            }
            var p = (Property)n;
            string? name = NameOf(p.Key, p.Computed);
            bool isMethod = p.Method || p.Kind is PropertyKind.Get or PropertyKind.Set;
            if (isMethod)
            {
                int key = Key(p.Key, p.Computed);
                Val f = Value((Expression)p.Value);
                CallChecked("js_method", S, t, key, f, (ulong)(4 | (p.Kind == PropertyKind.Get ? 1 : p.Kind == PropertyKind.Set ? 2 : 0)));
                Free(f);
                Free(key);
            }
            else if (name != null)
            {
                Val v = Value((Expression)p.Value, name);
                if (name == "__proto__" && !p.Computed && !p.Shorthand)
                    Call("js_set_prototype", S, t, v);
                else
                    Call("js_define_name", S, t, name, v);
                Free(v);
            }
            else
            {
                int key = Key(p.Key, p.Computed);
                Val v = Value((Expression)p.Value);
                if (IsAnonymousFunction(p.Value))
                    Call("js_name_function", S, v, key);
                CallChecked("js_define", S, t, key, v);
                Free(v);
                Free(key);
            }
        }
    }

    /// <summary>A new register with the key of a member, converted already.</summary>
    private int Key(Node key, bool computed)
    {
        int k = Temp();
        if (NameOf(key, computed) is { } name)
        {
            Text(name, k);
            return k;
        }
        if (!computed && key is Identifier id)
            Text(id.Name, k);
        else
            Into((Expression)key, k);
        CallChecked("js_to_key", k, k);
        return k;
    }

    private void Template(TemplateLiteral x, int t)
    {
        /* Each value becomes a string before the next is evaluated. */
        int result = -1;
        for (int i = 0; i < x.Quasis.Count; i++)
        {
            string text = x.Quasis[i].Value.Cooked!;
            if (text.Length > 0 || (i == 0 && x.Expressions.Count == 0))
                Append(() => Text(text, S3), S3);
            if (i == x.Expressions.Count)
                break;
            Val v = Value(x.Expressions[i]);
            if (types.Of(x.Expressions[i]) == JsType.String)
                Append(null, v.R);
            else
            {
                int s = Temp();
                CallChecked("js_to_string", s, v);
                Append(null, s);
                Free(s);
            }
            Free(v);
        }

        void Append(Action? load, int part)
        {
            load?.Invoke();
            if (result < 0)
                Move(part, t);
            else
                CallChecked("js_add", t, t, part);
            result = t;
        }
    }

    private void Tagged(TaggedTemplateExpression x, int t)
    {
        Cell cell = module.NewCell();
        /* One object for each place in the program */
        int texts = Temp(), made = code.NewLabel();
        LoadCell(cell, texts);
        code.JumpIf(texts, made);
        int raw = Temp();
        Call("js_array", texts, (ulong)x.Quasi.Quasis.Count);
        Call("js_array", raw, (ulong)x.Quasi.Quasis.Count);
        foreach (TemplateElement q in x.Quasi.Quasis)
        {
            if (q.Value.Cooked == null)
                Call("js_push", S, texts, Undefined);
            else
                Call("js_push", S, texts, q.Value.Cooked);
            Call("js_push", S, raw, q.Value.Raw);
        }
        Call("js_template", texts, texts, raw);
        StoreCell(cell, texts);
        Free(raw);
        code.Mark(made);

        Expression callee = Bare(x.Tag);
        Val f, self = new(-1, false);
        if (callee is MemberExpression m)
        {
            int r = Temp();
            self = m.Object is Super ? new Val(Temp(), true) : Stable(m.Object, [m.Computed ? m.Property : null, .. x.Quasi.Expressions]);
            if (m.Object is Super)
            {
                This(scopes.References[m]!, self.R);
                SuperGet(m, r);
            }
            else
                MemberOf(m, self.R, r);
            f = new Val(r, true);
        }
        else
            f = Stable(callee, [.. x.Quasi.Expressions]);
        int array = Temp();
        Call("js_array", array, (ulong)x.Quasi.Quasis.Count);
        Call("js_push", S, array, texts);
        foreach (Expression e in x.Quasi.Expressions)
        {
            Val v = Value(e);
            Call("js_push", S, array, v);
            Free(v);
        }
        CheckCallable(f.R, Describe(x.Tag), false);
        CallChecked("js_call_array", t, f, self.R >= 0 ? self.R : Undefined, array);
        Free(array);
        Free(f);
        Free(self);
        Free(texts);
    }

    /* ---- Assignment -------------------------------------------------------------------- */

    private enum PlaceKind { Name, Member, Element, Private, Super }

    /// <summary>Something that can be assigned to, after its parts were evaluated.</summary>
    private readonly record struct Place(PlaceKind Kind, Node Node, Val Object, Val Key, string? Name);

    private Place PlaceOf(Node node, Node? later)
    {
        if (node is ParenthesizedExpression p)
            return PlaceOf(p.Expression, later);
        var none = new Val(-1, false);
        if (node is Identifier)
            return new Place(PlaceKind.Name, node, none, none, null);
        if (node is not MemberExpression m)
            throw new JsException(Codes.Unsupported, "this target of an assignment is not supported", node);
        string? name = NameOf(m.Property, m.Computed);
        if (m.Object is Super)
        {
            int receiver = Temp(), key = Temp();
            This(scopes.References[m]!, receiver);
            if (name != null)
                Text(name, key);
            else
                Into(m.Property, key);
            return new Place(PlaceKind.Super, node, new Val(receiver, true), new Val(key, true), null);
        }
        Val o = Stable(m.Object, m.Computed ? m.Property : null, later);
        if (m.Property is PrivateIdentifier)
            return new Place(PlaceKind.Private, node, o, none, null);
        return name != null ? new Place(PlaceKind.Member, node, o, none, name) : new Place(PlaceKind.Element, node, o, Stable(m.Property, later), null);
    }

    private void Free(Place p)
    {
        Free(p.Key);
        Free(p.Object);
    }

    private void Load(Place p, int t)
    {
        var m = p.Node as MemberExpression;
        switch (p.Kind)
        {
            case PlaceKind.Name:
                Into((Expression)p.Node, t);
                break;
            case PlaceKind.Member:
                GetName(p.Object.R, p.Name!, t);
                break;
            case PlaceKind.Element:
                GetElement(p.Object.R, p.Key.R, types.Of(m!.Property), t);
                break;
            case PlaceKind.Private:
                ReadTo(scopes.References[m!.Property]!, null, S);
                CallChecked("js_private_get", t, p.Object, S);
                break;
            case PlaceKind.Super:
                ReadTo(scopes.References[m!.Object]!, null, S);
                CallChecked("js_super_get", t, S, p.Key, p.Object);
                break;
        }
    }

    private void Store(Place p, int value)
    {
        var m = p.Node as MemberExpression;
        switch (p.Kind)
        {
            case PlaceKind.Name:
                Write((Identifier)p.Node, value);
                break;
            case PlaceKind.Member:
                SetName(p.Object.R, p.Name!, value);
                break;
            case PlaceKind.Element:
                SetElement(p.Object.R, p.Key.R, types.Of(m!.Property), value);
                break;
            case PlaceKind.Private:
                ReadTo(scopes.References[m!.Property]!, null, S);
                CallChecked("js_private_set", S, p.Object, S, value);
                break;
            case PlaceKind.Super:
                ReadTo(scopes.References[m!.Object]!, null, S);
                CallChecked("js_super_set", S, S, p.Key, p.Object, value);
                break;
        }
    }

    /// <summary>A variable that is in a register and can be written without any test, or null.</summary>
    private Variable? Direct(Node node) =>
        node is Identifier id && scopes.References[id] is { Register: >= 0, Slot: < 0, IsConstant: false } v && v.Scope.Function == function && !scopes.Checked.Contains(id) ? v : null;

    /* `t` is -1 if nobody needs the value. */
    private void Assign(AssignmentExpression a, int t)
    {
        string? name = a.Left is Identifier id ? id.Name : null;
        if (a.Operator == Operator.Assignment)
        {
            if (Direct(a.Left) is { } v)
            {
                IntoVariable(v, a.Right, name);
                if (t >= 0)
                    Move(v.Register, t);
                return;
            }
            if (a.Left is DestructuringPattern)
            {
                Val from = Value(a.Right);
                Bind(a.Left, from.R, false);
                if (t >= 0)
                    Move(from.R, t);
                Free(from);
                return;
            }
            Place p = PlaceOf(a.Left, a.Right);
            Val x = Value(a.Right, name);
            Store(p, x.R);
            if (t >= 0)
                Move(x.R, t);
            Free(x);
            Free(p);
            return;
        }

        if (a.Operator is Operator.LogicalAndAssignment or Operator.LogicalOrAssignment or Operator.NullishCoalescingAssignment)
        {
            Place p = PlaceOf(a.Left, a.Right);
            int r = Temp(), end = code.NewLabel();
            Load(p, r);
            AfterLeft(a.Operator, types.Of(a.Left), r, end);
            Into(a.Right, r, name);
            Store(p, r);
            code.Mark(end);
            if (t >= 0)
                Move(r, t);
            Free(r);
            Free(p);
            return;
        }

        Operator op = Inference.Plain(a.Operator);
        JsType left = types.Of(a.Left), right = types.Of(a.Right);
        if (Direct(a.Left) is { } known)
        {
            Val old = Stable((Expression)a.Left, a.Right), y = Value(a.Right);
            if (HasHandler && !(Inference.IsNumber(left) && Inference.IsNumber(right)))
            {
                int r = Temp();
                Operate(op, old, left, y, right, r);
                Move(r, known.Register);
                Free(r);
            }
            else
                Operate(op, old, left, y, right, known.Register);
            Free(y);
            Free(old);
            if (t >= 0)
                Move(known.Register, t);
            return;
        }
        Place place = PlaceOf(a.Left, a.Right);
        int value = Temp();
        Load(place, value);
        Val z = Value(a.Right);
        int result = Temp();
        Operate(op, new Val(value, false), left, z, right, result);
        Store(place, result);
        if (t >= 0)
            Move(result, t);
        Free(result);
        Free(z);
        Free(value);
        Free(place);
    }

    private void Update(UpdateExpression u, int t)
    {
        Math2Op op = u.Operator == Operator.Increment ? Math2Op.Add : Math2Op.Sub;
        JsType type = types.Of(u.Argument);
        if (Direct(u.Argument) is { } v && Inference.IsNumber(type))
        {
            if (t >= 0 && !u.Prefix)
                Move(v.Register, t);
            code.Emit(Ins.Math2(op, DType.Double, (byte)v.Register, (byte)Const(1.0), (byte)v.Register));
            if (t >= 0 && u.Prefix)
                Move(v.Register, t);
            return;
        }
        Place p = PlaceOf(u.Argument, null);
        int old = Temp(), result = Temp();
        Load(p, old);
        if (!Inference.IsNumber(type))
        {
            code.Emit(Ins.Cmp(CmpOp.Gte, DType.UInt64, (byte)old, (byte)Const(Undefined), S));
            SlowIf(S, true, () => CallChecked("js_to_number", old, old));
        }
        code.Emit(Ins.Math2(op, DType.Double, (byte)old, (byte)Const(1.0), (byte)result));
        Store(p, result);
        if (t >= 0)
            Move(u.Prefix ? result : old, t);
        Free(result);
        Free(old);
        Free(p);
    }

    /* ---- Destructuring ------------------------------------------------------------------ */

    /// <summary>Gives the names of a pattern their values. A declaration also makes them ready.</summary>
    private void Bind(Node pattern, int value, bool declares)
    {
        switch (pattern)
        {
            case Identifier id when declares && scopes.References[id] is { } v:
                Initialise(v, value);
                break;
            case Identifier or MemberExpression or ParenthesizedExpression:
                Place p = PlaceOf(pattern, null);
                Store(p, value);
                Free(p);
                break;
            case AssignmentPattern a:
                int r = Temp();
                Move(value, r);
                Default(a, r);
                Bind(a.Left, r, declares);
                Free(r);
                break;
            case ArrayPattern a:
                BindArray(a, value, declares);
                break;
            case ObjectPattern o:
                BindObject(o, value, declares);
                break;
            default:
                throw new JsException(Codes.Unsupported, $"{pattern.TypeText} is not supported here", pattern);
        }
    }

    private void Default(AssignmentPattern a, int r)
    {
        int given = code.NewLabel();
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)r, (byte)Const(Undefined), S));
        code.JumpIfNot(S, given);
        Into(a.Right, r, a.Left is Identifier id ? id.Name : null);
        code.Mark(given);
    }

    /* The target is evaluated before its value, if it has parts. */
    private void BindElement(Node target, bool declares, Action<int> read)
    {
        Node inner = target is AssignmentPattern a ? a.Left : target;
        while (inner is ParenthesizedExpression q)
            inner = q.Expression;
        int r = Temp();
        if (inner is MemberExpression)
        {
            Place p = PlaceOf(inner, null);
            read(r);
            if (target is AssignmentPattern d)
                Default(d, r);
            Store(p, r);
            Free(p);
        }
        else
        {
            read(r);
            Bind(target, r, declares);
        }
        Free(r);
    }

    private void BindArray(ArrayPattern a, int value, bool declares)
    {
        int it = Temp();
        CallChecked("js_iterate", it, value);
        var frame = new IterationFrame { Iteration = it, Catch = code.NewLabel() };
        frames.Add(frame);
        foreach (Node? e in a.Elements)
        {
            if (e == null)
                CallChecked("js_next_or_undefined", S, it);
            else if (e is RestElement rest)
                BindElement(rest.Argument, declares, r => CallChecked("js_rest_values", r, it));
            else
                BindElement(e, declares, r => CallChecked("js_next_or_undefined", r, it));
        }
        frames.RemoveAt(frames.Count - 1);
        CallChecked("js_close", S, it);
        CatchOfIteration(frame);
        Free(it);
    }

    /* An exception inside closes the iterator and goes on. */
    private void CatchOfIteration(IterationFrame frame) => Slow(() =>
    {
        code.Mark(frame.Catch);
        Call("js_close_after_error", S, frame.Iteration);
        code.Jump(Handler);
    });

    private void BindObject(ObjectPattern o, int value, bool declares)
    {
        if (o.Properties.Count == 0 || o.Properties[0] is RestElement || ((Property)o.Properties[0]).Computed)
            CallChecked("js_require_object", S, value);
        int keys = -1;
        if (o.Properties.Count > 0 && o.Properties[^1] is RestElement)
        {
            keys = Temp();
            Call("js_array", keys, (ulong)o.Properties.Count);
        }
        foreach (Node n in o.Properties)
        {
            if (n is RestElement rest)
            {
                BindElement(rest.Argument, declares, r => CallChecked("js_object_rest", r, value, keys));
                continue;
            }
            var p = (Property)n;
            if (NameOf(p.Key, p.Computed) is { } name)
            {
                if (keys >= 0)
                    Call("js_push", S, keys, name);
                BindElement(p.Value, declares, r => GetName(value, name, r));
            }
            else
            {
                int key = Key(p.Key, p.Computed);
                if (keys >= 0)
                    Call("js_push", S, keys, key);
                BindElement(p.Value, declares, r => GetElement(value, key, JsType.Any, r));
                Free(key);
            }
        }
        if (keys >= 0)
            Free(keys);
    }
}
