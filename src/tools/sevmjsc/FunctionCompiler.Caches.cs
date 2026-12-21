using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

/// <summary>
/// Properties without a call of the runtime, if they are where they were the last time. Caches.cs of jsrt describes the caches,
/// and fills them. The usual case is in the path of the function, everything else at its end.
/// </summary>
public sealed partial class FunctionCompiler
{
    /* Offsets in a string and in an object */
    private const short StrLength = 8, ObjFlags = 45;
    private const ulong FlagFrozenItems = 4;

    private bool HasCaches => module.Options.Optimize;

    private void Compute(Math2Op op, DType type, int a, int b, int to) => code.Emit(Ins.Math2(op, type, (byte)a, (byte)b, (byte)to));
    private void Compare(CmpOp op, DType type, int a, int b, int to) => code.Emit(Ins.Cmp(op, type, (byte)a, (byte)b, (byte)to));
    private void LoadWord(int from, int to, int offset, DType type = DType.UInt64) => code.Emit(Ins.Load(type, (byte)from, (byte)to, (short)offset));
    private void LoadCache(Cell c, int word, int to) => LoadWord(Symbol(module.Page(c)), to, OffsetOf(c) + word * 8);
    private void LoadEpoch(int to) => LoadWord(Symbol(module.RuntimeGlobal("js_epoch")), to, 0, DType.UInt32);

    /// <summary>The address of an object or symbol goes to S, unless it is another value.</summary>
    private void ObjectTo(int value, int otherwise)
    {
        Compare(CmpOp.Gte, DType.UInt64, value, Const(FirstObject), S);
        code.JumpIfNot(S, otherwise);
        Compute(Math2Op.Shl, DType.UInt64, value, Const(32UL), S);
    }

    private void JumpUnlessCached(int value, Cell c, int word, int otherwise)
    {
        LoadCache(c, word, S3);
        Compare(CmpOp.Eq, DType.UInt64, value, S3, S3);
        code.JumpIfNot(S3, otherwise);
    }

    /* A call whose last argument is the address of a cache. */
    private void CallWithCache(string name, int result, Cell c, params Arg[] arguments)
    {
        int n = arguments.Length;
        for (int i = 0; i < n; i++)
            PutArgument(arguments[i], i);
        code.Emit(Ins.LoadSym((byte)n, (uint)module.Page(c)));
        Set(n + 1, (ulong)OffsetOf(c));
        Compute(Math2Op.Add, DType.MemPtr, n, n + 1, n);
        code.Emit(Ins.CallSym((byte)(n + 1), (byte)result, (uint)module.RuntimeFunction(name)));
        Check(result);
    }

    /// <summary>A register that stays while constants are loaded.</summary>
    private Val Safe(int r)
    {
        if (r >= First)
            return new Val(r, false);
        int t = Temp();
        Move(r, t);
        return new Val(t, true);
    }

    private void GetName(int target, string name, int t)
    {
        if (!HasCaches)
        {
            CallChecked("js_get_name", t, target, name);
            return;
        }
        Val o = Safe(target);
        if (name == "length")
            GetLength(o.R, t);
        else
            GetCached(o.R, name, t);
        Free(o);
    }

    private void GetCached(int o, string name, int t)
    {
        Cell c = module.NewCache(7, 1, 4);
        int primitive = code.NewLabel(), inherited = code.NewLabel(), call = code.NewLabel(), back = code.NewLabel();
        ObjectTo(o, primitive);
        LoadWord(S, S2, ObjShape);
        JumpUnlessCached(S2, c, 0, inherited);
        LoadWord(S, S, ObjSlots);
        LoadCache(c, 2, S2);
        Compute(Math2Op.Add, DType.MemPtr, S, S2, S);
        LoadWord(S, t, 0);
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(primitive);
            Compute(Math2Op.Shr, DType.UInt64, o, Const(48UL), S2);
            code.Mark(inherited);
            JumpUnlessCached(S2, c, 3, call);
            LoadEpoch(S);
            JumpUnlessCached(S, c, 5, call);
            LoadCache(c, 6, S);
            LoadWord(S, t, 0);
            code.Jump(back);
            code.Mark(call);
            CallWithCache("js_get_cached", t, c, o, name);
            code.Jump(back);
        });
    }

    private void GetLength(int o, int t)
    {
        int other = code.NewLabel(), call = code.NewLabel(), back = code.NewLabel();
        ObjectTo(o, other);
        LoadWord(S, S2, ObjKind, DType.UInt8);
        Compare(CmpOp.Eq, DType.UInt64, S2, Const((ulong)KindArray), S2);
        code.JumpIfNot(S2, call);
        LoadWord(S, S, ObjLength, DType.UInt32);
        code.Emit(Ins.Cvt(DType.UInt32, DType.Double, S, (byte)t));
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(other);
            Compute(Math2Op.Shr, DType.UInt64, o, Const(48UL), S);
            Compare(CmpOp.Eq, DType.UInt64, S, Const(FirstReference >> 48), S);
            code.JumpIfNot(S, call);
            Compute(Math2Op.Shl, DType.UInt64, o, Const(32UL), S);
            LoadWord(S, S, StrLength, DType.UInt32);
            code.Emit(Ins.Cvt(DType.UInt32, DType.Double, S, (byte)t));
            code.Jump(back);
            code.Mark(call);
            CallChecked("js_get_name", t, o, "length");
            code.Jump(back);
        });
    }

    private void SetName(int target, string name, int value)
    {
        if (!HasCaches)
        {
            CallChecked("js_set_name", S, target, name, value);
            return;
        }
        Val o = Safe(target), v = Safe(value);
        Cell c = module.NewCache(10, 1, 4, 6);
        int added = code.NewLabel(), call = code.NewLabel(), back = code.NewLabel();
        ObjectTo(o.R, call);
        LoadWord(S, S2, ObjShape);
        JumpUnlessCached(S2, c, 0, added);
        LoadWord(S, S, ObjSlots);
        LoadCache(c, 2, S2);
        Compute(Math2Op.Add, DType.MemPtr, S, S2, S);
        code.Emit(Ins.Store(DType.UInt64, S, (byte)v.R));
        code.Mark(back);
        Slow(() =>
        {
            /* A property that the object gets now. r0 and r1 are free here. */
            code.Mark(added);
            JumpUnlessCached(S2, c, 3, call);
            LoadEpoch(S2);
            JumpUnlessCached(S2, c, 7, call);
            LoadWord(S, S2, ObjFlags, DType.UInt8);
            code.JumpIf(S2, call);
            LoadWord(S, S2, ObjSlots);
            code.JumpIfNot(S2, call);
            LoadWord(S2, S3, 0, DType.UInt32);
            LoadCache(c, 8, 1);
            Compare(CmpOp.Gt, DType.UInt64, S3, 1, S3);
            code.JumpIfNot(S3, call);
            LoadCache(c, 9, 1);
            Compute(Math2Op.Add, DType.MemPtr, S2, 1, S2);
            code.Emit(Ins.Store(DType.UInt64, S2, (byte)v.R));
            LoadCache(c, 5, S2);
            code.Emit(Ins.Store(DType.UInt64, S, S2, ObjShape));
            code.Jump(back);
            code.Mark(call);
            CallWithCache("js_set_cached", S, c, o, name, v);
            code.Jump(back);
        });
        Free(v);
        Free(o);
    }

    /* The address of an element goes to S and its value to S2, unless it does not exist. S - offset ArrayData - is the array and index. */
    private void ElementTo(int o, int key, int otherwise, bool forWriting)
    {
        ObjectTo(o, otherwise);
        if (forWriting)
        {
            LoadWord(S, S2, ObjFlags, DType.UInt8);
            Compute(Math2Op.And, DType.UInt64, S2, Const(FlagFrozenItems), S2);
            code.JumpIf(S2, otherwise);
        }
        code.Emit(Ins.Cvt(DType.Double, DType.UInt32, (byte)key, S2));
        code.Emit(Ins.Cvt(DType.UInt32, DType.Double, S2, S3));
        Compare(CmpOp.Eq, DType.Double, S3, key, S3);
        code.JumpIfNot(S3, otherwise);
        LoadWord(S, S, ObjItems);
        code.JumpIfNot(S, otherwise);
        LoadWord(S, S3, 0, DType.UInt32);
        Compare(CmpOp.Lt, DType.UInt64, S2, S3, S3);
        code.JumpIfNot(S3, otherwise);
        Compute(Math2Op.Shl, DType.UInt64, S2, Const(3UL), S2);
        Compute(Math2Op.Add, DType.MemPtr, S, S2, S);
        LoadWord(S, S2, ArrayData);
        Compare(CmpOp.Eq, DType.UInt64, S2, Const(Hole), S3);
        code.JumpIf(S3, otherwise);
    }

    private void GetElement(int target, int key, JsType keyType, int t)
    {
        if (!HasCaches || keyType is JsType.String or JsType.Boolean)
        {
            CallChecked("js_get", t, target, key);
            return;
        }
        Val o = Safe(target), k = Safe(key);
        int call = code.NewLabel(), back = code.NewLabel();
        ElementTo(o.R, k.R, call, false);
        Move(S2, t);
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(call);
            CallChecked("js_get", t, o, k);
            code.Jump(back);
        });
        Free(k);
        Free(o);
    }

    private void SetElement(int target, int key, JsType keyType, int value)
    {
        if (!HasCaches || keyType is JsType.String or JsType.Boolean)
        {
            CallChecked("js_set", S, target, key, value);
            return;
        }
        Val o = Safe(target), k = Safe(key), v = Safe(value);
        int call = code.NewLabel(), back = code.NewLabel();
        ElementTo(o.R, k.R, call, true);
        code.Emit(Ins.Store(DType.UInt64, S, (byte)v.R, ArrayData));
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(call);
            CallChecked("js_set", S, o, k, v);
            code.Jump(back);
        });
        Free(v);
        Free(k);
        Free(o);
    }

    private void GetGlobal(string name, int t)
    {
        if (!HasCaches)
        {
            CallChecked("js_get_global", t, name);
            return;
        }
        Cell c = module.NewCache(2);
        int call = code.NewLabel(), back = code.NewLabel();
        LoadEpoch(S);
        JumpUnlessCached(S, c, 0, call);
        LoadCache(c, 1, S);
        LoadWord(S, t, 0);
        code.Mark(back);
        Slow(() =>
        {
            code.Mark(call);
            CallWithCache("js_global_cached", t, c, name);
            code.Jump(back);
        });
    }

    /// <summary>
    /// The properties at the start of an object literal that have simple, different names. The object gets their shape at once,
    /// and then only their values. Returns how many these are. 0: there is no object yet.
    /// </summary>
    private int LiteralStart(ObjectExpression o, int t)
    {
        const int MaxNames = 32;
        List<(string Name, Expression Value)> list = [];
        foreach (Node n in o.Properties)
        {
            if (list.Count == MaxNames || n is not Property { Method: false, Kind: PropertyKind.Init } p || NameOf(p.Key, p.Computed) is not { } name
                || name == "__proto__" || list.Any(x => x.Name == name))
                break;
            list.Add((name, (Expression)p.Value));
        }
        if (!HasCaches || list.Count == 0)
            return 0;
        Cell shape = module.NewCell();
        int make = code.NewLabel(), back = code.NewLabel(), slots = Temp(true);
        LoadCell(shape, S);
        code.JumpIfNot(S, make);
        code.Mark(back);
        Call("js_literal", t, S, (ulong)list.Count);
        Compute(Math2Op.Shl, DType.UInt64, t, Const(32UL), slots);
        LoadWord(slots, slots, ObjSlots);
        for (int i = 0; i < list.Count; i++)
        {
            Val v = Value(list[i].Value, list[i].Name);
            code.Emit(Ins.Store(DType.UInt64, (byte)slots, (byte)v.R, (short)(ArrayData + i * 8)));
            Free(v);
        }
        Free(slots);
        Slow(() =>
        {
            code.Mark(make);
            for (int i = 0; i < list.Count; i++)
                Call("js_literal_shape", S, i == 0 ? (Arg)0UL : S, list[i].Name);
            StoreCell(shape, S);
            code.Jump(back);
        });
        return list.Count;
    }
}
