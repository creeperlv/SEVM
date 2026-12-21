using Acornima;
using Acornima.Ast;

namespace Sevm.Js;

/// <summary>What the compiler knows about a value. Int32 is a number too.</summary>
public enum JsType { None, Int32, Number, Boolean, String, Any }

/// <summary>Finds variables and expressions that have only one type. Everything that is not sure is Any.</summary>
public sealed class Inference(ScopeAnalysis scopes, bool enabled)
{
    public static JsType Join(JsType a, JsType b) =>
        a == b || b == JsType.None ? a : a == JsType.None ? b
        : a is JsType.Int32 or JsType.Number && b is JsType.Int32 or JsType.Number ? JsType.Number : JsType.Any;

    /// <summary>Starts with no type for each variable, and adds what its sources give until nothing changes.</summary>
    public void Run()
    {
        foreach (Variable v in scopes.All)
            v.Type = enabled && !v.Exported ? JsType.None : JsType.Any;
        if (!enabled)
            return;
        bool changed;
        do
        {
            changed = false;
            foreach (Variable v in scopes.All)
            {
                if (v.Type == JsType.Any)
                    continue;
                JsType t = v.Type;
                foreach (Node? s in v.Sources)
                    t = Join(t, s is Expression e ? Of(e) : JsType.Any);
                changed |= t != v.Type;
                v.Type = t;
            }
        }
        while (changed);
        foreach (Variable v in scopes.All)
            if (v.Type == JsType.None)
                v.Type = JsType.Any;
    }

    public JsType Of(Node node)
    {
        if (!enabled && node is not Literal)
            return JsType.Any;
        switch (node)
        {
            case NumericLiteral n:
                return n.Value == (int)n.Value && !(n.Value == 0 && double.IsNegative(n.Value)) ? JsType.Int32 : JsType.Number;
            case StringLiteral or TemplateLiteral:
                return JsType.String;
            case BooleanLiteral:
                return JsType.Boolean;
            case Identifier id:
                return scopes.References.TryGetValue(id, out Variable? v) && v != null ? v.Type : JsType.Any;
            case AssignmentExpression { Operator: Operator.Assignment } a:
                return Of(a.Right);
            case AssignmentExpression { Operator: Operator.LogicalAndAssignment or Operator.LogicalOrAssignment or Operator.NullishCoalescingAssignment } a:
                return Join(Of(a.Left), Of(a.Right));
            case AssignmentExpression a:
                return OfOperator(Plain(a.Operator), a.Left, a.Right);
            case UpdateExpression:
                return JsType.Number;
            case LogicalExpression l:
                return Join(Of(l.Left), Of(l.Right));
            case BinaryExpression b:
                return OfOperator(b.Operator, b.Left, b.Right);
            case UnaryExpression u:
                return u.Operator switch
                {
                    Operator.UnaryPlus or Operator.UnaryNegation => JsType.Number,
                    Operator.BitwiseNot => JsType.Int32,
                    Operator.LogicalNot or Operator.Delete => JsType.Boolean,
                    Operator.TypeOf => JsType.String,
                    _ => JsType.Any
                };
            case ConditionalExpression c:
                return Join(Of(c.Consequent), Of(c.Alternate));
            case SequenceExpression s:
                return Of(s.Expressions[^1]);
            case ParenthesizedExpression p:
                return Of(p.Expression);
            default:
                return JsType.Any;
        }
    }

    public static bool IsNumber(JsType t) => t is JsType.Int32 or JsType.Number;

    private JsType OfOperator(Operator op, Node left, Node right)
    {
        switch (op)
        {
            case Operator.Addition:
                JsType l = Of(left), r = Of(right);
                /* None: not known yet. The next turn decides. */
                return l == JsType.None || r == JsType.None ? JsType.None : IsNumber(l) && IsNumber(r) ? JsType.Number
                    : l == JsType.String || r == JsType.String ? JsType.String : JsType.Any;
            case Operator.Subtraction or Operator.Multiplication or Operator.Division or Operator.Remainder or Operator.Exponentiation or Operator.UnsignedRightShift:
                return JsType.Number;
            case Operator.BitwiseAnd or Operator.BitwiseOr or Operator.BitwiseXor or Operator.LeftShift or Operator.RightShift:
                return JsType.Int32;
            case Operator.Equality or Operator.Inequality or Operator.StrictEquality or Operator.StrictInequality or Operator.LessThan or Operator.LessThanOrEqual
                or Operator.GreaterThan or Operator.GreaterThanOrEqual or Operator.In or Operator.InstanceOf:
                return JsType.Boolean;
            default:
                return JsType.Any;
        }
    }

    /// <summary>The operator in `a op= b`.</summary>
    public static Operator Plain(Operator op) => op switch
    {
        Operator.AdditionAssignment => Operator.Addition,
        Operator.SubtractionAssignment => Operator.Subtraction,
        Operator.MultiplicationAssignment => Operator.Multiplication,
        Operator.DivisionAssignment => Operator.Division,
        Operator.RemainderAssignment => Operator.Remainder,
        Operator.ExponentiationAssignment => Operator.Exponentiation,
        Operator.BitwiseAndAssignment => Operator.BitwiseAnd,
        Operator.BitwiseOrAssignment => Operator.BitwiseOr,
        Operator.BitwiseXorAssignment => Operator.BitwiseXor,
        Operator.LeftShiftAssignment => Operator.LeftShift,
        Operator.RightShiftAssignment => Operator.RightShift,
        Operator.UnsignedRightShiftAssignment => Operator.UnsignedRightShift,
        _ => op
    };
}
