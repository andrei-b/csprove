using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MiniRattle.Verification;

internal static partial class Checker
{
    // Kosaraju's two passes, with explicit stacks so deeply nested input does not use the CLR call stack.
    static Dictionary<MethodDefinition,MethodDefinition[]> RecursiveGroups(HashSet<MethodDefinition> methods)
    {
        var edges = methods.ToDictionary(m => m, m => m.HasBody
            ? m.Body.Instructions.Where(i => i.OpCode.Code == Code.Call)
                .Select(i => i.Operand).OfType<MethodDefinition>().Where(methods.Contains).Distinct().ToArray()
            : Array.Empty<MethodDefinition>());
        var reverse = methods.ToDictionary(m => m, _ => new List<MethodDefinition>());
        foreach (var (caller,targets) in edges)
            foreach (var target in targets) reverse[target].Add(caller);

        var order = new Stack<MethodDefinition>();
        var seen = new HashSet<MethodDefinition>();
        var work = new Stack<(MethodDefinition Node, bool Exit)>();
        foreach (var root in methods)
        {
            work.Push((root,false));
            while (work.TryPop(out var item))
            {
                if (item.Exit) { order.Push(item.Node); continue; }
                if (!seen.Add(item.Node)) continue;
                work.Push((item.Node,true));
                foreach (var child in edges[item.Node]) work.Push((child,false));
            }
        }
        seen.Clear();
        var result = new Dictionary<MethodDefinition,MethodDefinition[]>();
        while (order.TryPop(out var root))
        {
            if (!seen.Add(root)) continue;
            var members = new List<MethodDefinition> { root };
            for (int i = 0; i < members.Count; i++)
                foreach (var parent in reverse[members[i]])
                    if (seen.Add(parent)) members.Add(parent);
            if (members.Count == 1 && !edges[root].Contains(root)) continue;
            var group = members.OrderBy(m => m.FullName,StringComparer.Ordinal).ToArray();
            foreach (var member in group) result[member] = group;
        }
        return result;
    }
}

internal sealed partial class Formula
{
    internal Induction? Induction { get; set; }
}

internal sealed record Hypothesis(string[] Requires, string[] Ensures, string Measure);

internal sealed class Induction
{
    readonly Dictionary<MethodDefinition,Hypothesis> contracts = [];
    readonly SortedSet<string> dependencies;
    internal Term Entry { get; }

    internal Induction(MethodDefinition caller, MethodDefinition[] group, string measure,
        string[] pre, string[] post, Dictionary<string,Term> entry, Formula f, SortedSet<string> dependencies)
    {
        this.dependencies = dependencies;
        // A candidate under review must use its own proposed contract as the hypothesis.
        contracts.Add(caller, new(pre,post,measure));
        foreach (var other in group)
        {
            if (other == caller) continue;
            if (!other.IsStatic || other.HasGenericParameters || other.ReturnType.MetadataType != MetadataType.Int32 ||
                other.Parameters.Any(p => p.ParameterType.MetadataType != MetadataType.Int32))
                throw new Unsupported("Recursive group must contain only static int methods");
            string[] Read(string name) => other.CustomAttributes.Where(a => a.AttributeType.FullName == name)
                .Select(a => a.ConstructorArguments.Single().Value as string ?? throw new BadContract("Expected contract string")).ToArray();
            var rank = Read("MiniRattle.DecreasesAttribute");
            var ensures = Read("MiniRattle.EnsuresAttribute");
            if (rank.Length != 1 || ensures.Length == 0)
                throw new Unsupported($"Recursive dependency {other.Name} needs Decreases and Ensures");
            contracts.Add(other,new(Read("MiniRattle.RequiresAttribute"),ensures,rank[0]));
        }

        Entry = Rank(measure,entry,f.Integer,defined =>
            f.Check("true",$"(not {defined})",$"Recursive measure undefined: {measure}"));
        Term zero = f.Integer ? new("0",-1) : new(Term.Literal(0));
        f.Check("true", Term.Binary("<", Entry, zero).Predicate(), $"Recursive measure negative: {measure}");
    }

    internal bool Includes(MethodDefinition method) => contracts.ContainsKey(method);

    internal Hypothesis For(MethodDefinition method)
    {
        dependencies.Add(method.FullName);
        return contracts[method];
    }

    internal static Term Rank(string measure, Dictionary<string,Term> env, bool integer, Action<string> defined)
    {
        var value = Specification.Read(measure, env, integer:integer, requireDefined:defined);
        if (value.Width < -1) throw new BadContract("Expected an integer recursion measure");
        return value;
    }
}

internal sealed partial class Interpreter
{
    void RecursiveCall(State s, MethodDefinition target, string where, Induction induction)
    {
        var contract = induction.For(target);
        var env = new Dictionary<string,Term>();
        foreach (var p in target.Parameters.Reverse())
        {
            string arg = s.Pop();
            if (p.ParameterType.IsArray)
            {
                if (!formula.Arrays.Contains(arg)) throw new Unsupported("Expected an input array");
                env[p.Name] = new Term(arg,-2);
            }
            else env[p.Name] = AsTerm(MetadataType.Int32, Store(arg,MetadataType.Int32));
        }

        // Check each side condition on the incoming path before assuming the smaller result.
        void Require(string predicate,string description)
        {
            formula.Check(s.Path,$"(not {predicate})",$"{where} recursive call {target.Name}: {description}",null,s.Abstract);
            s.Path = formula.Bind($"(and {s.Path} {predicate})",true);
        }
        foreach (string pre in contract.Requires)
            Require(Specification.Parse(pre,env,formula.Integer), $"requires {pre}");
        var next = Induction.Rank(contract.Measure,env,formula.Integer,
            defined => Require(defined,$"defined measure {contract.Measure}"));
        Require(Term.Binary(">=",next,Zero).Predicate(),$"nonnegative measure {contract.Measure}");
        Require(Term.Binary("<",next,induction.Entry).Predicate(),$"strict decrease of {contract.Measure}");

        if (formula.Arrays.Count > 0)
        {
            foreach (var (name,value) in env.ToArray()) env["@"+name] = value;
            env["@#entry"] = new Term("true",0);
        }
        var result = $"recursive{steps}";
        formula.Input(result,MetadataType.Int32);
        env["result"] = AsTerm(MetadataType.Int32,result);
        foreach (string post in contract.Ensures)
            s.Path = formula.Bind($"(and {s.Path} {Specification.Parse(post,env,formula.Integer)})",true);
        s.Abstract = true;
        s.Stack.Add(result);
    }
}
