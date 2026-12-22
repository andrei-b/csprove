using Mono.Cecil;

namespace MiniRattle.Verification;

/// <summary>Partial map model. Null values indicate absent keys. Other keys are unspecified.</summary>
public sealed record DictionaryWitness(Dictionary<int,int?> SampledKeys, bool Truncated);

internal enum CollectionKind { Array, List, Stack, Queue, Dictionary }

internal sealed partial class Formula
{
    internal readonly Dictionary<string,CollectionKind> Kinds = [];
    internal string[] CollectionFrame { get; private set; } = [];
    internal string? Writable { get; private set; }

    internal static CollectionKind? Kind(TypeReference type)
    {
        if (type is ArrayType { IsVector:true, ElementType.MetadataType: MetadataType.Int32 })
            return CollectionKind.Array;
        if (type is not GenericInstanceType g || g.Namespace != "System.Collections.Generic" ||
            g.Scope is not AssemblyNameReference { Name: "System.Collections" or "System.Private.CoreLib" or "mscorlib" } ||
            g.GenericArguments.Any(a => a.MetadataType != MetadataType.Int32)) return null;
        return (g.Name, g.GenericArguments.Count) switch
        {
            ("List`1", 1) => CollectionKind.List,
            ("Stack`1", 1) => CollectionKind.Stack,
            ("Queue`1", 1) => CollectionKind.Queue,
            ("Dictionary`2", 2) => CollectionKind.Dictionary,
            _ => null
        };
    }

    internal void ConfigureCollections(MethodDefinition method, Dictionary<string,string> names)
    {
        foreach (var p in method.Parameters)
            if (Kind(p.ParameterType) is {} kind)
            {
                Kinds.Add(names[p.Name],kind);
                Arrays.Add(names[p.Name]);
            }
        foreach (var attr in method.CustomAttributes.Where(a => a.AttributeType.FullName == "MiniRattle.ModifiesAttribute"))
        {
            if (attr.ConstructorArguments.Single().Value is not CustomAttributeArgument[] fields)
                throw new BadContract("Expected collection parameter names");
            foreach (var field in fields)
            {
                if (field.Value is not string name || !names.TryGetValue(name,out var id) || !Kinds.ContainsKey(id))
                    throw new BadContract("Modifies must name a collection parameter");
                if (Kinds.Count != 1) throw new Unsupported("Mutable collections require a single collection parameter to avoid aliasing");
                Writable = id;
                CollectionFrame = [name];
            }
        }
    }

    internal Dictionary<string,Term> EntryTerms(Dictionary<string,string> names) =>
        names.ToDictionary(p => p.Key, p => new Term(p.Value, !Arrays.Contains(p.Value) ? -1 :
            Kinds.GetValueOrDefault(p.Value) switch
            {
                CollectionKind.Array => -2, CollectionKind.Dictionary => -5, _ => -4
            }));

    // Each update creates a new, immutable function. Branches retain their own current version.
    internal string Update(string length, string element, string? has = null)
    {
        string id = $"c{next++}";
        script.AppendLine($"(define-fun {id}len () Int {length})");
        script.AppendLine($"(define-fun {id}at ((j Int)) Int {element})");
        if (has != null) script.AppendLine($"(define-fun {id}has ((j Int)) Bool {has})");
        return id;
    }

    // At an induction head arbitrary contents replace the concrete prefix of writes.
    // Arrays retain their original length. Other sequences retain nullness only.
    internal string FreshContents(string root)
    {
        string id = $"c{next++}";
        script.AppendLine($"(declare-const {id}data (Array Int Int))");
        script.AppendLine($"(define-fun {id}at ((j Int)) Int (let ((x (select {id}data j))) (ite (and (<= (- 2147483648) x) (<= x 2147483647)) x 0)))");
        if (Kinds[root] is CollectionKind.Array or CollectionKind.Dictionary)
            script.AppendLine($"(define-fun {id}len () Int {root}len)");
        else
        {
            script.AppendLine($"(declare-const {id}len Int)");
            Assume($"(and (<= (- 1) {id}len) (<= {id}len 2147483647) (= (< {root}len 0) (< {id}len 0)))");
        }
        if (Kinds[root] == CollectionKind.Dictionary) script.AppendLine($"(declare-fun {id}has (Int) Bool)");
        return id;
    }
}

internal sealed partial class Interpreter
{
    Dictionary<string,Term> WithCollections(Dictionary<string,Term> env, State s)
    {
        if (formula.Arrays.Count == 0) return env;
        env["@#entry"] = new Term("true",0);
        foreach (var (name,term) in formula.EntryTerms(inputs))
        {
            env["@"+name] = term;
            if (formula.Arrays.Contains(term.Text))
                env[name] = term with { Text = s.Versions.GetValueOrDefault(term.Text,term.Text) };
        }
        return env;
    }

    void CollectionCall(State s, MethodReference call, string where, Action<string,string> trap)
    {
        if (!call.HasThis || Formula.Kind(call.DeclaringType) is not {} kind ||
            call.Parameters.Count > 2 || kind == CollectionKind.Array)
            throw new Unsupported($"Unsupported collection call {call.FullName}");
        string[] args = new string[call.Parameters.Count];
        for (int i = args.Length-1; i >= 0; --i) args[i] = s.Pop();
        string root = s.Pop();
        if (!formula.Kinds.TryGetValue(root,out var actual) || actual != kind)
            throw new Unsupported("Expected matching collection receiver");
        string id = s.Versions.GetValueOrDefault(root,root);
        string len = id+"len";
        trap($"(< {len} 0)", "NullReferenceException");
        void Change(string size, string at, string? has = null)
        {
            if (root != formula.Writable) trap("true","Write outside Modifies");
            s.Versions[root] = formula.Update(size,at,has);
        }
        void Push(string value) => s.Stack.Add(formula.Bind(value));
        void Index(string index)
        {
            formula.Reads.Add(formula.Checks.Count+1,(root,formula.Bind(index),len));
            trap($"(or (< {index} 0) (>= {index} {len}))","ArgumentOutOfRangeException");
        }
        switch (kind,call.Name,args.Length)
        {
            case (CollectionKind.List or CollectionKind.Stack or CollectionKind.Queue,"get_Count",0):
                Push(len);
                break;
            case (CollectionKind.List,"get_Item",1):
                Index(args[0]);
                Push($"({id}at {args[0]})");
                break;
            case (CollectionKind.List,"set_Item",2):
                Index(args[0]);
                Change(len,$"(ite (= j {args[0]}) {args[1]} ({id}at j))");
                break;
            case (CollectionKind.List,"RemoveAt",1):
                Index(args[0]);
                Change($"(- {len} 1)",$"({id}at (ite (< j {args[0]}) j (+ j 1)))");
                break;
            case (CollectionKind.List,"Add",1):
            case (CollectionKind.Queue,"Enqueue",1):
            case (CollectionKind.Stack,"Push",1):
                trap($"(>= {len} 2147483647)","Int32 range");
                Change($"(+ {len} 1)",kind == CollectionKind.Stack
                    ? $"(ite (= j 0) {args[0]} ({id}at (- j 1)))"
                    : $"(ite (= j {len}) {args[0]} ({id}at j))");
                break;
            case (CollectionKind.Stack or CollectionKind.Queue,"Peek",0):
            case (CollectionKind.Stack,"Pop",0):
            case (CollectionKind.Queue,"Dequeue",0):
                trap($"(= {len} 0)", "InvalidOperationException");
                Push($"({id}at 0)");
                if (call.Name != "Peek") Change($"(- {len} 1)",$"({id}at (+ j 1))");
                break;
            case (CollectionKind.Dictionary,"ContainsKey",1):
                Push($"(ite ({id}has {args[0]}) 1 0)");
                break;
            case (CollectionKind.Dictionary,"get_Item",1):
                trap($"(not ({id}has {args[0]}))","KeyNotFoundException");
                Push($"({id}at {args[0]})");
                break;
            case (CollectionKind.Dictionary,"Add" or "set_Item",2):
                if (call.Name == "Add") trap($"({id}has {args[0]})","ArgumentException");
                Change(len,$"(ite (= j {args[0]}) {args[1]} ({id}at j))",$"(or (= j {args[0]}) ({id}has j))");
                break;
            case (CollectionKind.Dictionary,"Remove",1):
                Push($"(ite ({id}has {args[0]}) 1 0)");
                Change(len,$"({id}at j)",$"(and (distinct j {args[0]}) ({id}has j))");
                break;
            default: throw new Unsupported($"{where} unsupported collection operation {call.FullName}");
        }
    }
}
