using System.Text.Json.Serialization;
using Mono.Cecil;

namespace MiniRattle.Verification;

public sealed record Report(string Method, string Status, string Detail,
    [property: JsonPropertyName("Inputs")] Dictionary<string,object>? Values = null,
    [property: JsonPropertyName("Result")] object? ReturnValue = null)
{
    // Compatibility accessors for the original Int32 replay tests.
    [JsonIgnore] public Dictionary<string,int>? Inputs => Values != null && Values.Values.All(v => v is int)
        ? Values.ToDictionary(p => p.Key, p => (int)p.Value) : null;
    [JsonIgnore] public int? Result => ReturnValue as int?;
    public string[] ParameterTypes { get; init; } = [];
    public string ReturnType { get; init; } = "";
    public Dictionary<string,object>? LoopHead { get; init; }
    public LoopContract[] Loops { get; init; } = [];
    public string[] Obligations { get; init; } = [];
    public string Signature { get; init; } = "";
    public string[] Dependencies { get; init; } = [];
    public string? ProofKey { get; init; }
    public bool Reused { get; init; }
    public string[] Parameters { get; init; } = [];
    public string[] Requires { get; init; } = [];
    public string[] Ensures { get; init; } = [];
}

public static class Checker
{
    const string Requires = "MiniRattle.RequiresAttribute";
    const string Ensures = "MiniRattle.EnsuresAttribute";

    public static List<Report> Verify(string file, string? filter = null, IReadOnlySet<string>? trustedProofs = null)
    {
        using var module = ModuleDefinition.ReadModule(file, new ReaderParameters
        {
            ReadSymbols = true, SymbolReaderProvider = new Mono.Cecil.Cil.DefaultSymbolReaderProvider(false),
            ThrowIfSymbolsAreNotMatching = false
        });
        var registry = module.GetTypes().SelectMany(t => t.Methods)
            .Where(m => m.CustomAttributes.Any(a => a.AttributeType.FullName is Requires or Ensures))
            .ToHashSet();
        var done = new Dictionary<MethodDefinition, Report>();
        var active = new HashSet<MethodDefinition>();
        static string Name(MethodDefinition m) => $"{m.DeclaringType.FullName}.{m.Name}";

        Report Visit(MethodDefinition m)
        {
            if (done.TryGetValue(m, out var cached)) return cached;
            if (active.Count >= 64) throw new Unsupported("Call depth limit");
            if (!active.Add(m)) throw new Unsupported($"Recursive call to {Name(m)}");
            var dependencies = new SortedSet<string>(StringComparer.Ordinal);
            Report Resolve(MethodReference target)
            {
                dependencies.Add(target.FullName);
                if (target is not MethodDefinition callee || callee.Module != module || !registry.Contains(callee))
                    throw new Unsupported($"External or unannotated call to {target.FullName}");
                var proof = Visit(callee);
                if (proof.Status != "PROVED")
                    throw new Unsupported($"{proof.Method} is {proof.Status}: {proof.Detail}");
                return proof;
            }
            string name = Name(m);
            var attributes = m.CustomAttributes;
            string[] pre = [], post = [];
            List<Loop> loops = [];
            var f = new Formula();
            Report report;
            try
            {
                if (!m.IsStatic || !m.HasBody || m.HasGenericParameters || m.DeclaringType.HasGenericParameters)
                    throw new Unsupported("Expected non-generic static method");
                _ = m.ReturnType.MetadataType.Bits();
                if (m.Parameters.Any(p => string.IsNullOrEmpty(p.Name) || p.Name is "result" or "true" or "false")
                    || m.Parameters.Select(p => p.Name).Distinct().Count() != m.Parameters.Count)
                    throw new BadContract("Missing, duplicate or reserved parameter name");
                string[] Read(string attr) => attributes.Where(a => a.AttributeType.FullName == attr)
                    .Select(a => a.ConstructorArguments.Count == 1 && a.ConstructorArguments[0].Value is string spec
                        ? spec : throw new BadContract("Expected one string per attribute")).ToArray();

                pre = Read(Requires);
                post = Read(Ensures);
                if (post.Length == 0) throw new BadContract("Missing Ensures");
                loops = ControlFlowGraph.Discover(m);
                Report Check(bool integer)
                {
                    f = new Formula { Integer = integer };
                    var names = m.Parameters.ToDictionary(p => p.Name, p => $"a{p.Index}");
                    foreach (var p in m.Parameters) f.Input(names[p.Name], p.ParameterType.MetadataType);
                    var env = integer ? names.ToDictionary(x => x.Key,x => new Term(x.Value,-1)) : m.Environment(names);
                    foreach (string spec in pre) f.Assume(Specification.Parse(spec, env, integer));
                    new Interpreter(m, f, names, post, Resolve, loops).Run();
                    return f.Solve(name, m, names, trustedProofs);
                }
                // A proof over integers is sufficient only if every reachable arithmetic result fits.
                // Any failure, unsupported instruction or timeout falls back to the bit-vector model.
                if (loops.Any(l => l.Contract.Invariants.Any(i => i.Contains('*'))) &&
                    m.ReturnType.MetadataType == MetadataType.Int32 &&
                    m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Int32) &&
                    m.Body.Variables.All(v => v.VariableType.MetadataType is MetadataType.Int32 or MetadataType.Boolean))
                {
                    try { report = Check(true); }
                    catch (Unsupported) { report = Check(false); }
                }
                else report = Check(false);
            }
            catch (Unsupported e) { report = new(name, "UNKNOWN", e.Message); }
            catch (BadContract e) { report = new(name, "INVALID", e.Message); }
            active.Remove(m);
            return done[m] = report with
            {
                Loops = loops.Select(l => l.Contract).ToArray(),
                Obligations = f.Checks.Select(c => c.Message).ToArray(),
                ParameterTypes = m.Parameters.Select(p => p.ParameterType.FullName).ToArray(),
                ReturnType = m.ReturnType.FullName,
                Signature = m.FullName,
                Dependencies = dependencies.ToArray(),
                Parameters = m.Parameters.Select(p => p.Name).ToArray(),
                Requires = pre,
                Ensures = post
            };
        }
        return registry.Where(m => filter == null || Name(m) == filter || m.FullName == filter)
            .Select(Visit).ToList();
    }
}
