using Acornima;
using Acornima.Ast;

namespace Sevm.Js;

public enum VarKind { Var, Let, Const, Function, Class, Parameter, Catch, Import, Special }

public sealed class Variable(string name, VarKind kind, Scope scope, Node? declaration)
{
    public string Name { get; } = name;
    public VarKind Kind { get; } = kind;
    public Scope Scope { get; } = scope;
    public Node? Declaration { get; } = declaration;

    /// <summary>Position after which the variable has its value, for code of the same function.</summary>
    public int ReadyAt = int.MaxValue;
    /// <summary>In a switch, code after the declaration can run without it.</summary>
    public bool Uncertain;
    public bool Captured, Exported;
    /// <summary>Some code tests whether it has its value.</summary>
    public bool IsChecked;
    public int Assignments;
    /// <summary>Expressions that give the variable its values, for the inference of types. Null: not known.</summary>
    public List<Node?> Sources { get; } = [];
    public JsType Type = JsType.Any;

    /* Where it is: one of these. */
    public int Register = -1, Slot = -1;
    public Cell? Cell;
    /// <summary>Of an import.</summary>
    public ImportTarget? Target;

    /// <summary>Reading it too early is an error.</summary>
    public bool HasDeadZone => Kind is VarKind.Let or VarKind.Const or VarKind.Class;
    public bool IsConstant => Kind is VarKind.Const or VarKind.Import;
}

/// <summary>What an imported name stands for.</summary>
public sealed class ImportTarget
{
    /// <summary>A variable of a file in the same bundle.</summary>
    public Variable? Variable;
    /// <summary>All exports of a file or library.</summary>
    public IModule? Namespace;
    /// <summary>A variable of a separate module.</summary>
    public Library? Library;
    public string Name = "";
}

public sealed class Scope(Scope? parent, FunctionInfo function)
{
    public Scope? Parent { get; } = parent;
    public FunctionInfo Function { get; } = function;
    public Dictionary<string, Variable> Variables { get; } = [];
    public bool IsSwitch;

    /// <summary>Captured variables, in a block of memory that exists since the scope started.</summary>
    public List<Variable> Block { get; } = [];
    public bool HasBlock => Block.Count > 0;
    /// <summary>Of the module itself: its captured variables are static data.</summary>
    public bool IsStatic => Function.Kind == FunctionKind.Module && Parent == null;

    public Variable Declare(string name, VarKind kind, Node? node)
    {
        var v = new Variable(name, kind, this, node);
        Variables[name] = v;
        return v;
    }
}

public enum FunctionKind { Module, Normal, Arrow, Method, Constructor, DerivedConstructor, Fields }

public sealed class FunctionInfo(FunctionInfo? parent, Node? node, FunctionKind kind, SourceModule module)
{
    public FunctionInfo? Parent { get; } = parent;
    public Node? Node { get; } = node;
    public FunctionKind Kind { get; } = kind;
    public SourceModule Module { get; } = module;
    public bool IsGenerator, IsAsync;
    public Scope Scope = null!;
    /// <summary>Where the function is. Its closure gets the block of this scope or of the next outer one.</summary>
    public Scope? Outer;
    /// <summary>Where its closure is made: for a declaration, the start of the block.</summary>
    public int CreatedAt;
    public ClassInfo? Class;
    /// <summary>Of a function with the initialisers of a class.</summary>
    public List<Node> Members { get; } = [];
    /// <summary>`this`, new.target and the function itself, if something uses them.</summary>
    public Variable? This, NewTarget, Self, Arguments;
    public int Symbol = -1;
    /// <summary>Of a function that can wait: the part that goes on.</summary>
    public int Resume = -1;

    /// <summary>Has its own `this`.</summary>
    public bool OwnsThis => Kind != FunctionKind.Arrow;
}

public sealed class ClassInfo(ClassInfo? parent, Node node)
{
    public ClassInfo? Parent { get; } = parent;
    public Node Node { get; } = node;
    public Scope Scope = null!;
    public Variable? Inner;
    public Dictionary<string, Variable> PrivateNames { get; } = [];
    public Dictionary<Node, Variable> ComputedKeys { get; } = [];
    /// <summary>Private methods of objects, which each new object gets.</summary>
    public Dictionary<Node, Variable> PrivateMethods { get; } = [];
    /// <summary>Functions that the compiler adds, to initialise objects and the class.</summary>
    public FunctionInfo? Fields, Statics;
    /// <summary>The constructor of a class that has none.</summary>
    public FunctionInfo? Default;
}

/// <summary>Finds the variables of a file, and the scope of each name in it.</summary>
public sealed class ScopeAnalysis(SourceModule module, Diagnostics diagnostics) : AstVisitor
{
    private Scope scope = null!;
    private FunctionInfo function = null!;
    private ClassInfo? @class;
    private int blockStart;
    private readonly HashSet<FunctionExpression> methods = [];

    /// <summary>The variable that a name stands for; null for a property of the global object.</summary>
    public Dictionary<Node, Variable?> References { get; } = [];
    public Dictionary<Node, Scope> Scopes { get; } = [];
    public Dictionary<Node, FunctionInfo> Functions { get; } = [];
    public Dictionary<Node, ClassInfo> Classes { get; } = [];
    public Dictionary<Node, Variable> Declarations { get; } = [];
    /// <summary>Variables with their names in the dead zone of `export default` and others that programs cannot name.</summary>
    public List<Variable> All { get; } = [];
    /// <summary>Uses of a variable that must test whether it has its value.</summary>
    public HashSet<Node> Checked { get; } = [];
    public List<ImportExpression> Imports { get; } = [];
    public Variable? Default;

    public FunctionInfo Run(Acornima.Ast.Program program)
    {
        function = new FunctionInfo(null, program, FunctionKind.Module, module);
        scope = function.Scope = new Scope(null, function);
        Scopes[program] = scope;
        foreach (Statement s in program.Body)
        {
            if (s is ImportDeclaration import)
                foreach (ImportDeclarationSpecifier spec in import.Specifiers)
                    Declarations[spec] = Declare(spec.Local.Name, VarKind.Import, spec);
            else if (s is ExportDefaultDeclaration d && Unnamed(d.Declaration))
            {
                bool hoisted = d.Declaration is FunctionDeclaration;
                Default = Declare("default", hoisted ? VarKind.Function : VarKind.Let, d);
                Default.ReadyAt = hoisted ? 0 : d.End;
                Default.Sources.Add(d.Declaration as Expression);
                if (hoisted)
                    Declarations[d.Declaration] = Default;
            }
        }
        HoistVars(program.Body);
        HoistLexical(program.Body);
        foreach (Statement s in program.Body)
            Visit(s);
        return function;
    }

    private static bool Unnamed(Node n) => n is not (FunctionDeclaration { Id: not null } or ClassDeclaration { Id: not null });

    private void Unsupported(string what, Node at) =>
        diagnostics.Add(Codes.Unsupported, $"{what} is not supported", module.File, at.Location.Start);

    private Variable Declare(string name, VarKind kind, Node? node)
    {
        Variable v = scope.Declare(name, kind, node);
        All.Add(v);
        return v;
    }

    /* ---- Declarations ------------------------------------------------------ */

    private void HoistVars(IEnumerable<Node?> nodes)
    {
        foreach (Node? n in nodes)
            HoistVars(n);
    }

    private void HoistVars(Node? n)
    {
        switch (n)
        {
            case null or Expression or FunctionDeclaration or ClassDeclaration:
                return;
            case VariableDeclaration { Kind: VariableDeclarationKind.Var } d:
                foreach (VariableDeclarator v in d.Declarations)
                    foreach (Identifier id in Names(v.Id))
                        if (!function.Scope.Variables.ContainsKey(id.Name))
                        {
                            Variable x = function.Scope.Declare(id.Name, VarKind.Var, id);
                            All.Add(x);
                            x.Sources.Add(null); /* undefined at first */
                        }
                return;
            case VariableDeclaration:
                return;
            case ExportNamedDeclaration { Declaration: { } inner }:
                HoistVars(inner);
                return;
            case Statement or SwitchCase or CatchClause:
                HoistVars(n.ChildNodes);
                return;
        }
    }

    private void HoistLexical(IEnumerable<Node> body)
    {
        foreach (Node s in body)
        {
            Node? n = s is ExportNamedDeclaration e ? e.Declaration : s is ExportDefaultDeclaration d ? d.Declaration : s;
            while (n is LabeledStatement l)
                n = l.Body;
            switch (n)
            {
                case VariableDeclaration { Kind: not VariableDeclarationKind.Var } v:
                    DeclareLexical(v);
                    break;
                case FunctionDeclaration { Id: { } id } f:
                    if (!scope.Variables.TryGetValue(id.Name, out Variable? known) || known.Kind is VarKind.Import)
                        known = Declare(id.Name, VarKind.Function, f);
                    known.Sources.Add(null);
                    known.ReadyAt = 0;
                    Declarations[f] = known;
                    break;
                case ClassDeclaration { Id: { } id } c:
                    Variable k = Declarations[c] = Declare(id.Name, VarKind.Class, c);
                    k.ReadyAt = c.End;
                    k.Uncertain = scope.IsSwitch;
                    k.Sources.Add(null);
                    break;
            }
        }
    }

    private void DeclareLexical(VariableDeclaration d)
    {
        if (d.Kind is not (VariableDeclarationKind.Let or VariableDeclarationKind.Const))
        {
            Unsupported("the using declaration", d);
            return;
        }
        foreach (VariableDeclarator v in d.Declarations)
            foreach (Identifier id in Names(v.Id))
            {
                Variable x = Declare(id.Name, d.Kind == VariableDeclarationKind.Const ? VarKind.Const : VarKind.Let, id);
                x.ReadyAt = v.End;
                x.Uncertain = scope.IsSwitch;
            }
    }

    /// <summary>The names in a pattern.</summary>
    public static IEnumerable<Identifier> Names(Node? pattern) => pattern switch
    {
        Identifier id => [id],
        ArrayPattern a => a.Elements.SelectMany(e => Names(e)),
        ObjectPattern o => o.Properties.SelectMany(p => Names(p is Property x ? x.Value : p)),
        AssignmentPattern a => Names(a.Left),
        RestElement r => Names(r.Argument),
        _ => []
    };

    /* ---- Uses -------------------------------------------------------------- */

    private Variable? Find(string name)
    {
        for (Scope? s = scope; s != null; s = s.Parent)
        {
            if (s.Variables.TryGetValue(name, out Variable? v))
                return Use(v);
            /* `arguments` belongs to the nearest function that is not an arrow. */
            if (name == "arguments" && s == s.Function.Scope && s.Function.Kind is not (FunctionKind.Arrow or FunctionKind.Module or FunctionKind.Fields))
                return Use(s.Function.Arguments ??= Special(s.Function, "arguments"));
        }
        return null;
    }

    private Variable Special(FunctionInfo f, string name)
    {
        Variable v = f.Scope.Declare(name, VarKind.Special, null);
        v.Sources.Add(null);
        All.Add(v);
        return v;
    }

    private Variable Use(Variable v)
    {
        if (v.Scope.Function != function)
            v.Captured = true;
        return v;
    }

    private FunctionInfo ThisOwner()
    {
        FunctionInfo f = function;
        while (!f.OwnsThis)
            f = f.Parent!;
        return f;
    }

    private Variable UseThis()
    {
        FunctionInfo f = ThisOwner();
        return Use(f.This ??= Special(f, "%this"));
    }

    private Variable? Reference(Identifier id, bool declares = false)
    {
        Variable? v = Find(id.Name);
        References[id] = v;
        if (v != null && !declares && CanBeEarly(v, id.Start))
        {
            v.IsChecked = true;
            Checked.Add(id);
        }
        return v;
    }

    /* Whether code at this position can run before the declaration. */
    private bool CanBeEarly(Variable v, int position)
    {
        if (!v.HasDeadZone)
            return false;
        for (FunctionInfo f = function; f != v.Scope.Function; f = f.Parent!)
        {
            if (f.Class != null && f.Class.Inner == v)
                return false;
            position = f.CreatedAt;
        }
        return v.Uncertain || position < v.ReadyAt;
    }

    private void Assign(Node target, Node? source)
    {
        if (target is Identifier id)
        {
            Variable? v = Reference(id);
            if (v == null)
                return;
            v.Assignments++;
            v.Sources.Add(source);
        }
        else if (target is MemberExpression)
            Visit(target);
        else
            VisitPattern(target, false);
    }

    /* A pattern that declares names, or assigns to them. */
    private void VisitPattern(Node? pattern, bool declares)
    {
        switch (pattern)
        {
            case null:
                break;
            case Identifier id:
                if (declares)
                    Reference(id, true)?.Sources.Add(null);
                else
                    Assign(id, null);
                break;
            case ArrayPattern a:
                foreach (Node? e in a.Elements)
                    VisitPattern(e, declares);
                break;
            case ObjectPattern o:
                foreach (Node p in o.Properties)
                {
                    if (p is not Property x)
                    {
                        VisitPattern(p, declares);
                        continue;
                    }
                    if (x.Computed)
                        Visit(x.Key);
                    VisitPattern(x.Value, declares);
                }
                break;
            case AssignmentPattern a:
                Visit(a.Right);
                VisitPattern(a.Left, declares);
                break;
            case RestElement r:
                VisitPattern(r.Argument, declares);
                break;
            default:
                Visit(pattern);
                break;
        }
    }

    public override object? Visit(Node node)
    {
        switch (node)
        {
            case ObjectExpression o:
                foreach (Node p in o.Properties)
                    if (p is Property { Value: FunctionExpression m } x && (x is ObjectProperty { Method: true } || x.Kind is PropertyKind.Get or PropertyKind.Set))
                        methods.Add(m);
                break;
            case RegExpLiteral:
                Unsupported("a regular expression", node);
                return node;
            case BigIntLiteral:
                Unsupported("a BigInt", node);
                return node;
        }
        return base.Visit(node);
    }

    protected override object? VisitIdentifier(Identifier node)
    {
        Reference(node);
        return node;
    }

    protected override object? VisitThisExpression(ThisExpression node)
    {
        References[node] = UseThis();
        return node;
    }

    protected override object? VisitSuper(Super node)
    {
        FunctionInfo f = ThisOwner();
        References[node] = Use(f.Self ??= Special(f, "%self"));
        return node;
    }

    protected override object? VisitMetaProperty(MetaProperty node)
    {
        if (node.Meta.Name == "import")
        {
            Unsupported("import.meta", node);
            return node;
        }
        FunctionInfo f = ThisOwner();
        References[node] = Use(f.NewTarget ??= Special(f, "%target"));
        return node;
    }

    protected override object? VisitCallExpression(CallExpression node)
    {
        Visit(node.Callee);
        if (node.Callee is Super)
        {
            /* Needs the constructor, `this` and new.target. */
            References[node] = UseThis();
            FunctionInfo f = ThisOwner();
            Use(f.NewTarget ??= Special(f, "%target"));
        }
        foreach (Expression a in node.Arguments)
            Visit(a);
        return node;
    }

    protected override object? VisitMemberExpression(MemberExpression node)
    {
        Visit(node.Object);
        if (node.Object is Super)
            References[node] = UseThis();
        if (node.Property is PrivateIdentifier p)
            UsePrivate(p);
        else if (node.Computed)
            Visit(node.Property);
        return node;
    }

    private void UsePrivate(PrivateIdentifier p)
    {
        for (ClassInfo? c = @class; c != null; c = c.Parent)
            if (c.PrivateNames.TryGetValue(p.Name, out Variable? v))
            {
                References[p] = Use(v);
                return;
            }
    }

    protected override object? VisitBinaryExpression(BinaryExpression node)
    {
        if (node.Left is PrivateIdentifier p)
            UsePrivate(p);
        else
            Visit(node.Left);
        Visit(node.Right);
        return node;
    }

    protected override object? VisitAssignmentExpression(AssignmentExpression node)
    {
        Assign(node.Left, node.Operator == Operator.Assignment ? node.Right : node);
        Visit(node.Right);
        return node;
    }

    protected override object? VisitUnaryExpression(UnaryExpression node)
    {
        if (node is UpdateExpression)
            Assign(node.Argument, node);
        else
            Visit(node.Argument);
        return node;
    }

    protected override object? VisitObjectExpression(ObjectExpression node)
    {
        foreach (Node p in node.Properties)
        {
            if (p is not Property x)
            {
                Visit(p);
                continue;
            }
            if (x.Computed)
                Visit(x.Key);
            Visit(x.Value);
        }
        return node;
    }

    /* ---- Statements -------------------------------------------------------- */

    protected override object? VisitVariableDeclaration(VariableDeclaration node)
    {
        foreach (VariableDeclarator v in node.Declarations)
        {
            if (v.Id is Identifier id)
            {
                Variable? x = Reference(id, true);
                if (x != null && (v.Init != null || x.Kind != VarKind.Var))
                    x.Sources.Add(v.Init);
            }
            else
                VisitPattern(v.Id, true);
            if (v.Init != null)
                Visit(v.Init);
        }
        return node;
    }

    private void Block(Node node, IEnumerable<Node> body, Action visit, bool isSwitch = false)
    {
        Scope outer = scope;
        int outerStart = blockStart;
        blockStart = node.Start;
        scope = new Scope(outer, function) { IsSwitch = isSwitch };
        Scopes[node] = scope;
        HoistLexical(body);
        visit();
        scope = outer;
        blockStart = outerStart;
    }

    private void VisitAll(IEnumerable<Node> nodes)
    {
        foreach (Node n in nodes)
            Visit(n);
    }

    protected override object? VisitBlockStatement(BlockStatement node)
    {
        Block(node, node.Body, () => VisitAll(node.Body));
        return node;
    }

    protected override object? VisitSwitchStatement(SwitchStatement node)
    {
        Visit(node.Discriminant);
        Block(node, node.Cases.SelectMany(c => c.Consequent), () =>
        {
            foreach (SwitchCase c in node.Cases)
            {
                if (c.Test != null)
                    Visit(c.Test);
                VisitAll(c.Consequent);
            }
        }, true);
        return node;
    }

    protected override object? VisitForStatement(ForStatement node)
    {
        Block(node, node.Init is VariableDeclaration d ? [d] : [], () =>
        {
            if (node.Init != null)
                Visit(node.Init);
            if (node.Test != null)
                Visit(node.Test);
            if (node.Update != null)
                Visit(node.Update);
            Visit(node.Body);
        });
        return node;
    }

    private void ForEach(Node node, Node left, Expression right, Statement body)
    {
        /* The names exist, but have no value, while the right side runs. */
        Block(node, left is VariableDeclaration d ? [d] : [], () =>
        {
            if (left is VariableDeclaration { Kind: not VariableDeclarationKind.Var } names)
                foreach (Identifier id in Names(names.Declarations[0].Id))
                    if (scope.Variables.TryGetValue(id.Name, out Variable? x))
                        x.ReadyAt = right.End;
            Visit(right);
            if (left is VariableDeclaration v)
            {
                VisitPattern(v.Declarations[0].Id, true);
            }
            else
                Assign(left, null);
            Visit(body);
        });
    }

    protected override object? VisitForOfStatement(ForOfStatement node)
    {
        if (node.Await && function.Kind == FunctionKind.Module)
            Unsupported("await outside of an async function", node);
        ForEach(node, node.Left, node.Right, node.Body);
        return node;
    }

    protected override object? VisitForInStatement(ForInStatement node)
    {
        ForEach(node, node.Left, node.Right, node.Body);
        return node;
    }

    protected override object? VisitCatchClause(CatchClause node)
    {
        Block(node, [], () =>
        {
            foreach (Identifier id in Names(node.Param))
                Declare(id.Name, VarKind.Catch, id);
            VisitPattern(node.Param, true);
            Visit(node.Body);
        });
        return node;
    }

    protected override object? VisitLabeledStatement(LabeledStatement node)
    {
        Visit(node.Body);
        return node;
    }

    protected override object? VisitBreakStatement(BreakStatement node) => node;
    protected override object? VisitContinueStatement(ContinueStatement node) => node;

    /* ---- Functions --------------------------------------------------------- */

    private void Function(Node node, in NodeList<Node> parameters, Node body, FunctionKind kind, bool isAsync, bool isGenerator, Identifier? ownName, int createdAt)
    {
        Scope outer = scope;
        FunctionInfo outerFunction = function;
        int outerStart = blockStart;
        if (ownName != null)
        {
            /* The name of a function expression is visible only inside. */
            scope = new Scope(outer, function);
            Scopes[ownName] = scope;
            Variable self = Declare(ownName.Name, VarKind.Const, ownName);
            self.ReadyAt = 0;
            self.Sources.Add(null);
        }
        function = new FunctionInfo(outerFunction, node, kind, module)
        {
            IsAsync = isAsync, IsGenerator = isGenerator, Outer = scope, CreatedAt = createdAt, Class = @class
        };
        Functions[node] = function;
        blockStart = node.Start;
        scope = function.Scope = new Scope(scope, function);
        foreach (Node p in parameters)
            foreach (Identifier id in Names(p))
                Declare(id.Name, VarKind.Parameter, id).Sources.Add(null);
        if (body is BlockStatement b)
        {
            HoistVars(b.Body);
            HoistLexical(b.Body);
        }
        foreach (Node p in parameters)
            VisitPattern(p, true);
        if (body is BlockStatement block)
            VisitAll(block.Body);
        else
            Visit(body);
        function = outerFunction;
        scope = outer;
        blockStart = outerStart;
    }

    protected override object? VisitFunctionDeclaration(FunctionDeclaration node)
    {
        Function(node, node.Params, node.Body, FunctionKind.Normal, node.Async, node.Generator, null, blockStart);
        return node;
    }

    protected override object? VisitFunctionExpression(FunctionExpression node)
    {
        Function(node, node.Params, node.Body, methods.Contains(node) ? FunctionKind.Method : FunctionKind.Normal, node.Async, node.Generator, node.Id, node.Start);
        return node;
    }

    protected override object? VisitArrowFunctionExpression(ArrowFunctionExpression node)
    {
        Function(node, node.Params, node.Body, FunctionKind.Arrow, node.Async, false, null, node.Start);
        return node;
    }

    /* ---- Classes ----------------------------------------------------------- */

    private void Class(Node node, Identifier? id, Expression? parent, ClassBody body)
    {
        Scope outer = scope;
        ClassInfo? outerClass = @class;
        var c = new ClassInfo(outerClass, node);
        Classes[node] = c;
        scope = c.Scope = new Scope(outer, function);
        if (id != null)
        {
            c.Inner = Declare(id.Name, VarKind.Const, id);
            c.Inner.ReadyAt = node.End;
            c.Inner.Sources.Add(null);
        }
        if (parent != null)
            Visit(parent);
        @class = c;
        foreach (Node m in body.Body)
            if (m is ClassProperty { Key: PrivateIdentifier p } && !c.PrivateNames.ContainsKey(p.Name))
                c.PrivateNames[p.Name] = Hidden("#" + p.Name);
        foreach (Node m in body.Body)
        {
            if (m is AccessorProperty)
                Unsupported("the accessor keyword", m);
            if (m is MethodDefinition { Decorators.Count: > 0 } or PropertyDefinition { Decorators.Count: > 0 })
                Unsupported("a decorator", m);
            if (m is ClassProperty { Computed: true } p)
            {
                Visit(p.Key);
                if (p is PropertyDefinition)
                    c.ComputedKeys[p] = Hidden("%key" + p.Start);
            }
            else if (m is ClassProperty { Key: PrivateIdentifier k })
                References[k] = c.PrivateNames[k.Name];
            if (m is MethodDefinition { Static: false, Key: PrivateIdentifier })
                c.PrivateMethods[m] = Hidden("%method" + m.Start);
            if (m is MethodDefinition d)
                Function(d.Value, d.Value.Params, d.Value.Body, d.Kind != PropertyKind.Constructor ? FunctionKind.Method
                    : parent == null ? FunctionKind.Constructor : FunctionKind.DerivedConstructor, d.Value.Async, d.Value.Generator, null, d.Start);
        }
        c.Fields = Initialiser(body.Body.Where(m => m is PropertyDefinition { Static: false } || c.PrivateMethods.ContainsKey(m)));
        c.Statics = Initialiser(body.Body.Where(m => m is PropertyDefinition { Static: true } or StaticBlock));
        scope = outer;
        @class = outerClass;
    }

    private Variable Hidden(string name)
    {
        Variable v = Declare(name, VarKind.Special, null);
        v.Sources.Add(null);
        return v;
    }

    /* A method that programs cannot see and that gives an object or the class its fields. */
    private FunctionInfo? Initialiser(IEnumerable<Node> members)
    {
        FunctionInfo outerFunction = function;
        Scope outer = scope;
        var f = new FunctionInfo(outerFunction, null, FunctionKind.Fields, module) { Outer = scope, CreatedAt = @class!.Node.End, Class = @class };
        f.Members.AddRange(members);
        if (f.Members.Count == 0)
            return null;
        function = f;
        scope = f.Scope = new Scope(scope, f);
        f.This = Special(f, "%this");
        foreach (Node m in f.Members)
        {
            if (@class.ComputedKeys.TryGetValue(m, out Variable? key))
                Use(key);
            if (@class.PrivateMethods.TryGetValue(m, out Variable? method))
                Use(method);
            if (m is ClassProperty { Key: PrivateIdentifier k })
                Use(@class.PrivateNames[k.Name]);
            if (m is PropertyDefinition { Value: { } value })
                Visit(value);
            else if (m is StaticBlock s)
            {
                /* Its `var` declarations are its own. */
                Block(s, s.Body, () =>
                {
                    Scope functionScope = f.Scope;
                    f.Scope = scope;
                    HoistVars(s.Body);
                    f.Scope = functionScope;
                    VisitAll(s.Body);
                });
            }
        }
        function = outerFunction;
        scope = outer;
        return f;
    }

    protected override object? VisitClassDeclaration(ClassDeclaration node)
    {
        if (node.Decorators.Count > 0)
            Unsupported("a decorator", node);
        Class(node, node.Id, node.SuperClass, node.Body);
        return node;
    }

    protected override object? VisitClassExpression(ClassExpression node)
    {
        if (node.Decorators.Count > 0)
            Unsupported("a decorator", node);
        Class(node, node.Id, node.SuperClass, node.Body);
        return node;
    }

    /* ---- Modules ----------------------------------------------------------- */

    protected override object? VisitImportDeclaration(ImportDeclaration node)
    {
        if (node.Attributes.Count > 0)
            Unsupported("an import attribute", node.Attributes[0]);
        return node;
    }

    protected override object? VisitExportNamedDeclaration(ExportNamedDeclaration node)
    {
        if (node.Declaration != null)
            Visit(node.Declaration);
        return node;
    }

    protected override object? VisitExportAllDeclaration(ExportAllDeclaration node) => node;

    protected override object? VisitExportDefaultDeclaration(ExportDefaultDeclaration node)
    {
        Visit(node.Declaration);
        return node;
    }

    protected override object? VisitImportExpression(ImportExpression node)
    {
        if (node.Options != null)
            Unsupported("the second argument of import()", node.Options);
        if (node.Source is not StringLiteral)
            Unsupported("import() of a name that is not a constant string", node);
        Imports.Add(node);
        return node;
    }

    protected override object? VisitAwaitExpression(AwaitExpression node)
    {
        if (function.Kind == FunctionKind.Module)
            Unsupported("await outside of an async function", node);
        Visit(node.Argument);
        return node;
    }
}
