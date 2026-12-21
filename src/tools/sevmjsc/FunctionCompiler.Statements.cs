using Acornima;
using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

public sealed partial class FunctionCompiler
{
    private void Statements(in NodeList<Statement> body)
    {
        foreach (Statement s in body)
            Statement(s);
    }

    /// <summary>A block with its own variables, or none.</summary>
    private void InScope(Node node, IEnumerable<Node> functions, Action body)
    {
        Scope s = scopes.Scopes[node];
        EnterScope(s);
        CreateFunctions(functions);
        body();
        LeaveScope(s);
    }

    /// <summary>Function declarations have their value from the start of the block.</summary>
    private void CreateFunctions(IEnumerable<Node> body)
    {
        foreach (Node s in body)
        {
            Node? n = s is ExportNamedDeclaration e ? e.Declaration : s is ExportDefaultDeclaration d ? d.Declaration : s;
            while (n is LabeledStatement l)
                n = l.Body;
            if (n is not FunctionDeclaration f)
                continue;
            Variable v = scopes.Declarations[f];
            /* Those of a file are static data and exist before any code runs, except for the ones that only its own code uses. */
            if (function.Kind == FunctionKind.Module && v.Scope.IsStatic && (v.Cell != null) != isHoisting)
                continue;
            int t = Temp();
            Closure(f, t, f.Id?.Name ?? "default");
            Initialise(v, t);
            Free(t);
        }
    }

    private bool isHoisting;

    private void Statement(Statement s)
    {
        switch (s)
        {
            case EmptyStatement or DebuggerStatement or FunctionDeclaration or ImportDeclaration or ExportAllDeclaration:
                break;
            case ExpressionStatement e:
                Effect(e.Expression);
                break;
            case VariableDeclaration d:
                Declare(d);
                break;
            case BlockStatement b:
                InScope(b, b.Body, () => Statements(b.Body));
                break;
            case IfStatement i:
                If(i);
                break;
            case ReturnStatement r:
                ReturnStatement(r);
                break;
            case ForStatement f:
                For(f, null);
                break;
            case WhileStatement w:
                While(w, null);
                break;
            case DoWhileStatement w:
                DoWhile(w, null);
                break;
            case ForOfStatement f:
                ForEach(f, f.Left, f.Right, f.Body, f.Await ? "js_async_iterate" : "js_iterate", f.Await, null);
                break;
            case ForInStatement f:
                ForEach(f, f.Left, f.Right, f.Body, "js_for_in", false, null);
                break;
            case BreakStatement b:
                Leave(new Exit(FindLoop(b.Label, false), false), -1);
                break;
            case ContinueStatement c:
                Leave(new Exit(FindLoop(c.Label, true), true), -1);
                break;
            case SwitchStatement x:
                Switch(x);
                break;
            case ThrowStatement t:
                Val error = Value(t.Argument);
                Call("js_throw", S, error);
                Free(error);
                code.Jump(Handler);
                break;
            case TryStatement t:
                Try(t);
                break;
            case LabeledStatement l:
                Labeled(l);
                break;
            case ClassDeclaration c:
                int k = Temp();
                Class(c, c.Id, c.SuperClass, c.Body, k, c.Id!.Name);
                Initialise(scopes.Declarations[c], k);
                Free(k);
                break;
            case ExportNamedDeclaration e:
                if (e.Declaration != null)
                    Statement(e.Declaration);
                break;
            case ExportDefaultDeclaration e:
                if (e.Declaration is ClassDeclaration { Id: not null } named)
                    Statement(named);
                else if (e.Declaration is ClassDeclaration c)
                {
                    int v = Temp();
                    Class(c, null, c.SuperClass, c.Body, v, "default");
                    Initialise(scopes.Default!, v);
                    Free(v);
                }
                else if (e.Declaration is Expression x)
                {
                    Val v = Value(x, "default");
                    Initialise(scopes.Default!, v.R);
                    Free(v);
                }
                break;
            default:
                throw new JsException(Codes.Unsupported, $"{s.TypeText} is not supported", s);
        }
    }

    private void Declare(VariableDeclaration d)
    {
        foreach (VariableDeclarator v in d.Declarations)
        {
            if (v.Id is not Identifier id)
            {
                Val from = Value(v.Init!);
                Bind(v.Id, from.R, true);
                Free(from);
                continue;
            }
            Variable x = scopes.References[id]!;
            if (v.Init == null)
            {
                if (d.Kind == VariableDeclarationKind.Var)
                    continue;
                if (x.Register >= 0 && x.Slot < 0)
                    Set(x.Register, Undefined);
                else
                    Initialise(x, Const(Undefined));
            }
            else if (x.Register >= 0 && x.Slot < 0)
                IntoVariable(x, v.Init, id.Name);
            else
            {
                Val from = Value(v.Init, id.Name);
                Initialise(x, from.R);
                Free(from);
            }
        }
    }

    private void If(IfStatement i)
    {
        int otherwise = code.NewLabel();
        Branch(i.Test, otherwise, false);
        Statement(i.Consequent);
        if (i.Alternate == null)
        {
            code.Mark(otherwise);
            return;
        }
        int end = code.NewLabel();
        if (code.Falls)
            code.Jump(end);
        code.Mark(otherwise);
        Statement(i.Alternate);
        code.Mark(end);
    }

    /* ---- Loops --------------------------------------------------------------- */

    private LoopFrame FindLoop(Identifier? label, bool isContinue)
    {
        for (int i = frames.Count - 1; i >= 0; i--)
            if (frames[i] is LoopFrame l && (isContinue ? l.Continue >= 0 && (label == null || (l.NextLabels ?? l.Labels).Contains(label.Name)) : label != null ? l.Labels.Contains(label.Name) : l.IsPlain))
                return l;
        throw new JsException(Codes.Unsupported, "this target of a jump is not supported", label);
    }

    private LoopFrame Loop(HashSet<string>? labels, int next)
    {
        var l = new LoopFrame { Break = code.NewLabel(), Continue = next, Labels = labels ?? [], IsPlain = true };
        frames.Add(l);
        return l;
    }

    private void EndLoop(LoopFrame l)
    {
        frames.RemoveAt(frames.Count - 1);
        code.Mark(l.Break);
    }

    private void Labeled(LabeledStatement s)
    {
        HashSet<string> labels = [];
        Statement body = s;
        while (body is LabeledStatement l)
        {
            labels.Add(l.Label.Name);
            body = l.Body;
        }
        switch (body)
        {
            case ForStatement f:
                For(f, labels);
                break;
            case WhileStatement w:
                While(w, labels);
                break;
            case DoWhileStatement w:
                DoWhile(w, labels);
                break;
            case ForOfStatement f:
                ForEach(f, f.Left, f.Right, f.Body, f.Await ? "js_async_iterate" : "js_iterate", f.Await, labels);
                break;
            case ForInStatement f:
                ForEach(f, f.Left, f.Right, f.Body, "js_for_in", false, labels);
                break;
            default:
                var frame = new LoopFrame { Break = code.NewLabel(), Labels = labels };
                frames.Add(frame);
                Statement(body);
                EndLoop(frame);
                break;
        }
    }

    private void While(WhileStatement w, HashSet<string>? labels)
    {
        int start = code.NewLabel(), test = code.NewLabel();
        LoopFrame l = Loop(labels, test);
        loops++;
        /* The test is at the end, so that a turn has only one jump. */
        Branch(w.Test, l.Break, false);
        code.Mark(start);
        Statement(w.Body);
        code.Mark(test);
        Branch(w.Test, start, true);
        loops--;
        EndLoop(l);
    }

    private void DoWhile(DoWhileStatement w, HashSet<string>? labels)
    {
        int start = code.NewLabel(), test = code.NewLabel();
        LoopFrame l = Loop(labels, test);
        loops++;
        code.Mark(start);
        Statement(w.Body);
        code.Mark(test);
        Branch(w.Test, start, true);
        loops--;
        EndLoop(l);
    }

    private void For(ForStatement f, HashSet<string>? labels) => InScope(f, [], () =>
    {
        Scope scope = scopes.Scopes[f];
        if (f.Init is VariableDeclaration d)
            Declare(d);
        else if (f.Init is Expression e)
            Effect(e);
        int start = code.NewLabel(), next = code.NewLabel();
        LoopFrame l = Loop(labels, next);
        /* Each turn has its own variables, if closures can see them. */
        void NextTurn()
        {
            if (scope.HasBlock)
                Call("js_copy_scope", blocks[scope], blocks[scope], Arg.Symbol(module.ScopeLayout), (ulong)SizeOf(scope));
        }
        loops++;
        NextTurn();
        if (f.Test != null)
            Branch(f.Test, l.Break, false);
        code.Mark(start);
        Statement(f.Body);
        code.Mark(next);
        NextTurn();
        if (f.Update != null)
            Effect(f.Update);
        if (f.Test != null)
            Branch(f.Test, start, true);
        else
            code.Jump(start);
        loops--;
        EndLoop(l);
    });

    private void ForEach(Node node, Node left, Expression right, Statement body, string start, bool isAsync, HashSet<string>? labels)
    {
        Scope scope = scopes.Scopes[node];
        EnterScope(scope);
        int it = Temp(), value = Temp();
        Into(right, value);
        CallChecked(start, it, value);
        int next = code.NewLabel(), end = code.NewLabel();
        /* The loop is around the iteration: `continue` stays in it, `break` leaves it. */
        LoopFrame outer = Loop(labels, -1);
        var iteration = new IterationFrame { Iteration = it, IsAsync = isAsync, Catch = code.NewLabel() };
        loops++;
        code.Mark(next);
        if (isAsync)
        {
            CallChecked("js_async_next", value, it);
            Await(value, value);
            CallChecked("js_async_value", value, it, value);
        }
        else
            CallChecked("js_next", value, it);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)value, (byte)Const(Hole), S));
        code.JumpIf(S, end);
        frames.Add(iteration);
        LoopFrame inner = Loop(labels, code.NewLabel());
        /* Only `continue` ends here. */
        inner.IsPlain = false;
        inner.Break = outer.Break;
        inner.Labels = [];
        inner.NextLabels = labels ?? [];
        if (scope.HasBlock)
            NewBlock(scope);
        if (left is VariableDeclaration d)
            Bind(d.Declarations[0].Id, value, true);
        else
            Bind(left, value, false);
        Statement(body);
        code.Mark(inner.Continue);
        frames.RemoveAt(frames.Count - 1);
        frames.RemoveAt(frames.Count - 1);
        code.Jump(next);
        loops--;
        if (isAsync)
        {
            /* An exception in the body: the iterator closes, and its own errors do not count. */
            code.Mark(iteration.Catch);
            Call("js_catch", value);
            int closing = code.NewLabel(), closed = code.NewLabel();
            var guard = new TryFrame { Catch = closing };
            frames.Add(guard);
            CloseAsync(it, false);
            frames.RemoveAt(frames.Count - 1);
            code.Jump(closed);
            code.Mark(closing);
            Call("js_catch", S);
            code.Mark(closed);
            Call("js_throw", S, value);
            code.Jump(Handler);
        }
        else
            CatchOfIteration(iteration);
        code.Mark(end);
        EndLoop(outer);
        Free(value);
        Free(it);
        LeaveScope(scope);
    }

    /* `break` or `return` in a for…of loop. */
    private void CloseIteration(IterationFrame n)
    {
        if (n.IsAsync)
            CloseAsync(n.Iteration, true);
        else
            CallChecked("js_close", S, n.Iteration);
    }

    private void CloseAsync(int it, bool checksResult)
    {
        int r = Temp(), end = code.NewLabel();
        CallChecked("js_async_close", r, it);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)r, (byte)Const(Hole), S));
        code.JumpIf(S, end);
        Await(r, r);
        if (checksResult)
            CallChecked("js_check_object", S, r);
        code.Mark(end);
        Free(r);
    }

    /* ---- Switch --------------------------------------------------------------- */

    private void Switch(SwitchStatement x)
    {
        int value = Temp();
        Into(x.Discriminant, value);
        InScope(x, x.Cases.SelectMany(c => c.Consequent), () =>
        {
            var l = new LoopFrame { Break = code.NewLabel(), IsPlain = true };
            frames.Add(l);
            int[] labels = [.. x.Cases.Select(_ => code.NewLabel())];
            int fallback = l.Break;
            for (int i = 0; i < x.Cases.Count; i++)
            {
                if (x.Cases[i].Test is not { } test)
                {
                    fallback = labels[i];
                    continue;
                }
                if (ConstantOf(test) is { } c && c >= Undefined)
                {
                    code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)value, (byte)Const(c), S));
                    code.JumpIf(S, labels[i]);
                    continue;
                }
                Val v = Value(test);
                CompareEqual(new Val(value, false), types.Of(x.Discriminant), v, types.Of(test), true, labels[i], true);
                Free(v);
            }
            code.Jump(fallback);
            for (int i = 0; i < x.Cases.Count; i++)
            {
                code.Mark(labels[i]);
                Statements(x.Cases[i].Consequent);
            }
            EndLoop(l);
        });
        Free(value);
    }

    /* ---- Exceptions ------------------------------------------------------------ */

    private void Try(TryStatement t)
    {
        if (t.Finalizer == null)
        {
            TryCatch(t);
            return;
        }
        var f = new FinallyFrame { Catch = code.NewLabel(), Entry = code.NewLabel(), Completion = Temp(), Value = Temp() };
        frames.Add(f);
        if (t.Handler != null)
            TryCatch(t);
        else
            Statement(t.Block);
        frames.RemoveAt(frames.Count - 1);
        Set(f.Completion, 0);
        code.Jump(f.Entry);
        code.Mark(f.Catch);
        Call("js_catch", f.Value);
        Set(f.Completion, 1);
        code.Mark(f.Entry);
        Statement(t.Finalizer);

        /* Goes on as the block ended: 0 normally, 1 with an exception, 2 and more with a jump. */
        int done = code.NewLabel(), next = code.NewLabel();
        code.JumpIfNot(f.Completion, done);
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)f.Completion, (byte)Const(1UL), S));
        code.JumpIfNot(S, next);
        Call("js_throw", S, f.Value);
        code.Jump(Handler);
        code.Mark(next);
        for (int i = 0; i < f.Exits.Count; i++)
        {
            if (i < f.Exits.Count - 1)
            {
                next = code.NewLabel();
                code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, (byte)f.Completion, (byte)Const((ulong)i + 2), S));
                code.JumpIfNot(S, next);
                Leave(f.Exits[i], f.Value);
                code.Mark(next);
            }
            else
                Leave(f.Exits[i], f.Value);
        }
        code.Mark(done);
        Free(f.Value);
        Free(f.Completion);
    }

    private void TryCatch(TryStatement t)
    {
        var frame = new TryFrame { Catch = code.NewLabel() };
        frames.Add(frame);
        Statement(t.Block);
        frames.RemoveAt(frames.Count - 1);
        int end = code.NewLabel();
        if (code.Falls)
            code.Jump(end);
        code.Mark(frame.Catch);
        int error = Temp();
        Call("js_catch", error);
        CatchClause c = t.Handler!;
        InScope(c, [], () =>
        {
            if (c.Param != null)
                Bind(c.Param, error, true);
            Free(error);
            Statement(c.Body);
        });
        code.Mark(end);
    }
}
