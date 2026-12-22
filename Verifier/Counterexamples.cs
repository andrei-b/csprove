using System.Text.Json;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace MiniRattle.Verification;

internal sealed record ExecutionStep(string Location, Dictionary<string,int> Values);
internal sealed record Counterexample(string Status, string Method, int Bound, string Detail,
    Dictionary<string,object?>? Inputs = null, int? Result = null, int? Expected = null,
    List<ExecutionStep>? Trace = null, string? RegressionTest = null);

internal static partial class Checker
{
    internal static Counterexample Find(string file, string method, int bound, bool minimize, JsonElement? replay)
    {
        if (bound is < 0 or > 5) throw new ArgumentException("Expected a loop bound between 0 and 5");
        using var module = Open(file);
        var m = module.GetTypes().SelectMany(t => t.Methods)
            .SingleOrDefault(x => x.FullName == method || $"{x.DeclaringType.FullName}.{x.Name}" == method)
            ?? throw new ArgumentException("Select one method or full signature");
        try
        {
            if (!m.HasBody || !m.IsStatic || m.HasGenericParameters || m.DeclaringType.HasGenericParameters ||
                m.ReturnType.MetadataType != MetadataType.Int32 || m.Parameters.Count > 8 ||
                m.Parameters.Any(p => p.ParameterType.MetadataType != MetadataType.Int32 &&
                    p.ParameterType is not ArrayType { IsVector:true, ElementType.MetadataType: MetadataType.Int32 }) ||
                m.Parameters.Any(p => string.IsNullOrEmpty(p.Name) || p.Name is "result" or "null" or "true" or "false" or "this") ||
                m.Body.Variables.Any(v => v.VariableType.MetadataType is not (MetadataType.Int32 or MetadataType.Boolean)))
                throw new Unsupported("Expected a static int method with int or int[] inputs and int/bool locals");
            string[] Read(string attr) => m.CustomAttributes.Where(a => a.AttributeType.FullName == attr)
                .Select(a => a.ConstructorArguments.Single().Value as string ?? throw new BadContract("Expected contract string")).ToArray();
            var post = Read(Ensures);
            if (post.Length == 0) throw new BadContract("Missing Ensures");
            bool arrays = m.Parameters.Any(p => p.ParameterType.IsArray);
            var f = new Formula { Integer = arrays, Extended = arrays, Unroll = bound };
            var names = m.Parameters.ToDictionary(p => p.Name, p => $"a{p.Index}");
            foreach (var p in m.Parameters)
            {
                f.Input(names[p.Name], p.ParameterType.MetadataType);
                if (p.ParameterType.IsArray) f.Assume($"(<= a{p.Index}len 8)");
            }
            var env = arrays ? m.Parameters.ToDictionary(p => p.Name,
                p => new Term(names[p.Name], p.ParameterType.IsArray ? -2 : -1)) : m.Environment(names);
            foreach (string spec in Read(Requires)) f.Assume(Specification.Parse(spec, env, arrays));
            new Interpreter(m, f, names, post, _ => throw new Unsupported("Calls require concrete implementations"),
                ControlFlowGraph.Discover(m)).Run();

            // Exclude range approximations. The interpreter guards every subsequent path against overflow.
            var checks = f.Checks.Where(c => !c.Abstract && !c.Message.Contains("Int32 range")).ToList();
            using var solver = new Solver(arrays ? "ALL" : "QF_BV");
            solver.Write(f.Script);
            string Literal(int n) => !arrays ? Term.Literal(n) : n < 0 ? $"(- {-(long)n})" : $"{n}";
            string Eq(string x, int n) => $"(= {x} {Literal(n)})";
            void Assert(string expr) => solver.Write($"(assert {expr})");
            int Number(string x) => arrays ? solver.Number(x) : unchecked((int)solver.Bits(x));
            solver.Write("(push 1)");
            if (replay is {} input)
            {
                if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Count() != names.Count)
                    throw new ArgumentException("Replay requires exactly the named inputs");
                foreach (var (name,id) in names)
                {
                    var value = input.GetProperty(name);
                    if (!f.Arrays.Contains(id)) Assert(Eq(id, value.GetInt32()));
                    else
                    {
                        int length = value.ValueKind == JsonValueKind.Null ? -1 : value.GetArrayLength();
                        if (length > 8) throw new ArgumentException("Replay arrays are limited to eight elements");
                        Assert(Eq(id+"len", length));
                        for (int j = 0; j < length; j++) Assert(Eq($"({id}at {j})", value[j].GetInt32()));
                    }
                }
            }
            if (!solver.Sat()) return new("OUT_OF_DOMAIN",method,bound,"No inputs satisfy the preconditions and input bounds");
            solver.Write("(push 1)");
            Assert($"(or false {string.Join(" ", checks.Select(c => c.Failure))})");
            if (!solver.Sat()) return new("NOT_FOUND",method,bound,"No modeled failure within the bounds. This is not a proof.");
            var initial = checks.First(c => solver.Value(c.Failure) == "true");
            var same = checks.Where(c => c.Message == initial.Message).ToList();
            if (minimize && replay != null)
            {
                solver.Write("(pop 2)");
                solver.Write("(push 1)");
                // Do not enlarge a supplied witness while simplifying another parameter.
                void Limit(string x, int n)
                {
                    if (n == int.MinValue) return;
                    int magnitude = Math.Abs(n);
                    string le = arrays ? "<=" : "bvsle";
                    Assert($"(and ({le} {Literal(-magnitude)} {x}) ({le} {x} {Literal(magnitude)}))");
                }
                foreach (var (name,id) in names)
                {
                    var value = replay.Value.GetProperty(name);
                    if (!f.Arrays.Contains(id)) Limit(id, value.GetInt32());
                    else if (value.ValueKind == JsonValueKind.Null) Assert(Eq(id+"len",-1));
                    else
                    {
                        Assert($"(<= {id}len {value.GetArrayLength()})");
                        for (int j = 0; j < value.GetArrayLength(); j++)
                            Limit($"({id}at {j})", value[j].GetInt32());
                    }
                }
            }
            Assert($"(or {string.Join(" ", same.Select(c => c.Failure))})");
            int scopes = minimize && replay != null ? 1 : 2;
            // Greedily lock shorter arrays and small values while preserving the same failing instruction and clause.
            void Prefer(string x, IEnumerable<int> choices)
            {
                foreach (int n in choices)
                {
                    solver.Write("(push 1)");
                    Assert(Eq(x,n));
                    if (solver.Sat()) { scopes++; return; }
                    solver.Write("(pop 1)");
                }
            }
            if (minimize)
            {
                foreach (string id in f.Arrays) Prefer(id+"len", Enumerable.Range(-1,10));
                foreach (string id in names.Values)
                {
                    if (!f.Arrays.Contains(id)) Prefer(id, [0,1,-1,2,-2]);
                    else
                    {
                        if (!solver.Sat()) throw new Unsupported("Lost witness");
                        int length = Number(id+"len");
                        for (int j = 0; j < length; j++) Prefer($"({id}at {j})", [0,1,-1,2,-2]);
                    }
                }
            }
            if (!solver.Sat()) throw new Unsupported("Lost witness");
            var values = new Dictionary<string,object?>();
            var fixedInputs = new List<string>();
            foreach (var (name,id) in names)
            {
                if (!f.Arrays.Contains(id))
                {
                    int n = Number(id);
                    values[name] = n;
                    fixedInputs.Add(Eq(id,n));
                    continue;
                }
                int length = Number(id+"len");
                fixedInputs.Add(Eq(id+"len",length));
                values[name] = length < 0 ? null : Enumerable.Range(0,length).Select(j =>
                {
                    string at = $"({id}at {j})";
                    int n = Number(at);
                    fixedInputs.Add(Eq(at,n));
                    return n;
                }).ToArray();
            }
            // Discard all search decisions, then replay from entry with every argument fixed.
            solver.Write($"(pop {scopes})");
            foreach (string constraint in fixedInputs) Assert(constraint);
            solver.Write("(push 1)");
            Assert($"(or {string.Join(" ", same.Select(c => c.Failure))})");
            if (!solver.Sat()) throw new Unsupported("Witness did not replay");
            var broken = same.First(c => solver.Value(c.Failure) == "true");
            int? result = broken.Result == null ? null : Number(broken.Result);
            var trace = f.Traces[broken.Failure].Select(t => new ExecutionStep($"IL_{t.Offset:x4} loop header",
                t.Symbols.ToDictionary(p => p.Key, p => Number(p.Value)))).ToList();
            trace.Add(new(broken.Message.Split(' ')[0] + (result == null ? " exception" : " return"),
                result is int actual ? new() { ["result"] = actual } : new()));
            solver.Write("(pop 1)");
            bool generate = true;
            int? expected = null;
            if (result != null)
            {
                solver.Write(arrays ? "(declare-const answer Int)" : "(declare-const answer (_ BitVec 32))");
                if (arrays) Assert("(and (<= (- 2147483648) answer) (<= answer 2147483647))");
                if (arrays)
                {
                    env["@#entry"] = new Term("true",0);
                    foreach (var (name,term) in f.EntryTerms(names)) env["@"+name] = term;
                }
                env["result"] = new Term("answer", arrays ? -1 : 32);
                foreach (string spec in post) Assert(Specification.Parse(spec,env,arrays));
                if (solver.Sat())
                {
                    int candidate = Number("answer");
                    Assert($"(not {Eq("answer",candidate)})");
                    if (!solver.Sat()) expected = candidate;
                }
                else generate = false; // No legal return exists for this input.
            }
            return new("FOUND",method,bound,broken.Message,values,result,expected,trace,
                generate ? Regression(m, values, result, expected) : null);
        }
        catch (Unsupported e) { return new("UNKNOWN",method,bound,e.Message); }
        catch (BadContract e) { return new("INVALID",method,bound,e.Message); }
    }

    static string? Regression(MethodDefinition m, Dictionary<string,object?> values, int? result, int? expected)
    {
        string type = m.DeclaringType.FullName;
        if (!m.IsPublic || !m.DeclaringType.IsPublic ||
            !Regex.IsMatch(type+"."+m.Name, @"\A[A-Za-z_][A-Za-z_0-9]*(\.[A-Za-z_][A-Za-z_0-9]*)+\z")) return null;
        static string Arg(object? value) => value switch
        {
            null => "(int[])null!",
            int[] a => "new int[] { " + string.Join(", ", a) + " }",
            _ => value.ToString()!
        };
        var target = string.Join(".", type.Split('.').Select(n => "@"+n)) + ".@" + m.Name;
        var call = $"global::{target}({string.Join(", ", m.Parameters.Select(p => Arg(values[p.Name])))})";
        string check = expected != null ? $"Assert.Equal({expected}, {call});" :
            result != null ? $"Assert.NotEqual({result}, {call});" : $"_ = {call};";
        return $"using Xunit;\n\npublic class {m.Name}Regression\n{{\n    [Fact]\n    public void Repro()\n    {{\n        {check}\n    }}\n}}\n";
    }
}
