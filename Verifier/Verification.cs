using System.Text.Json.Serialization;
using Mono.Cecil;

namespace MiniRattle.Verification;

public sealed record Report(string Method, string Status, string Detail,
    [property: JsonPropertyName("Inputs")] Dictionary<string,object>? Values = null,
    [property: JsonPropertyName("Result")] object? ReturnValue = null)
{
    public string? SourceLocation { get; init; }
    // Compatibility accessors for the original Int32 replay tests.
    [JsonIgnore] public Dictionary<string,int>? Inputs => Values != null && Values.Values.All(v => v is int)
        ? Values.ToDictionary(p => p.Key, p => (int)p.Value) : null;
    [JsonIgnore] public int? Result => ReturnValue as int?;
    public string[] ParameterTypes { get; init; } = [];
    public string ReturnType { get; init; } = "";
    public Dictionary<string,object>? LoopHead { get; init; }
    public BasicBlock[] Blocks { get; init; } = [];
    public int? WitnessId { get; init; }
    public BoundsWitness? Bounds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SolverProfile? SolverProfile { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SmtQuery { get; init; }
    [JsonIgnore] internal Dictionary<int,string>? AssertionLabels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? UnsatCore { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CheckedCertificate { get; init; }
    public LoopContract[] Loops { get; init; } = [];
    public string? Decreases { get; init; }
    public string[] RecursiveGroup { get; init; } = [];
    public string[] Obligations { get; init; } = [];
    public string Signature { get; init; } = "";
    public string[] Dependencies { get; init; } = [];
    public string? ProofKey { get; init; }
    public bool Reused { get; init; }
    public string[] Parameters { get; init; } = [];
    public string[] Modifies { get; init; } = [];
    public Dictionary<string,string[]> ClassInvariants { get; init; } = [];
    public StateWitness? State { get; init; }
    public Dictionary<string,object?>? CollectionsAtCheck { get; init; }
    public string[] Requires { get; init; } = [];
    public string[] Ensures { get; init; } = [];
}

internal sealed record MethodSite(string Method, string Signature, string? File, int StartLine, int EndLine);

internal static partial class Checker
{
    const string Decreases = "MiniRattle.DecreasesAttribute";
    const string Requires = "MiniRattle.RequiresAttribute";
    const string Modifies = "MiniRattle.ModifiesAttribute";
    const string Ensures = "MiniRattle.EnsuresAttribute";

    internal static ModuleDefinition Open(string file) => ModuleDefinition.ReadModule(file, new ReaderParameters
    {
        ReadSymbols = true, SymbolReaderProvider = new Mono.Cecil.Cil.DefaultSymbolReaderProvider(false),
        ThrowIfSymbolsAreNotMatching = false
    });

    static IEnumerable<MethodDefinition> Annotated(ModuleDefinition module) =>
        module.GetTypes().SelectMany(t => t.Methods)
            .Where(m => m.CustomAttributes.Any(a => a.AttributeType.FullName is Requires or Ensures or Modifies or Decreases)
                || (!m.IsStatic && (m.IsConstructor || m.IsPublic) &&
                    m.DeclaringType.CustomAttributes.Any(a => a.AttributeType.FullName == "MiniRattle.InvariantAttribute")));

    // Let editor clients select overloads by exact metadata signature without running the solver.
    internal static MethodSite[] ListMethods(string file)
    {
        using var module = Open(file);
        return Annotated(module).Select(m =>
        {
            var points = m.DebugInformation.SequencePoints.Where(p => !p.IsHidden).ToList();
            var source = points.FirstOrDefault()?.Document.Url;
            var lines = points.Where(p => p.Document.Url == source).ToList();
            return new MethodSite($"{m.DeclaringType.FullName}.{m.Name}",m.FullName,source,
                lines.Count == 0 ? 0 : lines.Min(p => p.StartLine),
                lines.Count == 0 ? 0 : lines.Max(p => p.EndLine));
        }).ToArray();
    }

    public static List<Report> Verify(string file, string? filter = null, IReadOnlySet<string>? trustedProofs = null, int? obligation = null, CSProve.SolverOptions? options = null)
    {
        using var module = Open(file);
        return Analyze(module,filter,trustedProofs,obligation,options:options);
    }

    // A proposed assertion is private to this one analysis. Dependencies always use their declared contracts.
    internal static List<Report> Analyze(ModuleDefinition module, string? filter, IReadOnlySet<string>? trustedProofs = null,
        int? obligation = null, MethodDefinition? targetMethod = null, Proposal? proposal = null, CSProve.SolverOptions? options = null)
    {
        options ??= new();
        if (options.CrossCheck || options.Profile || options.Backend == CSProve.SolverBackend.Native)
            trustedProofs = null;
        using var native = options.Backend == CSProve.SolverBackend.Native ? new NativeContexts() : null;
        var registry = Annotated(module).ToHashSet();
        if (targetMethod != null) registry.Add(targetMethod);
        var groups = RecursiveGroups(registry);
        var done = new Dictionary<MethodDefinition, Report>();
        var active = new HashSet<MethodDefinition>();
        static string Name(MethodDefinition m) => $"{m.DeclaringType.FullName}.{m.Name}";

        Report Visit(MethodDefinition m)
        {
            if (done.TryGetValue(m, out var cached)) return cached;
            if (!groups.TryGetValue(m, out var group))
                return done[m] = CheckOne(m, []);

            // A local proof assumes the contracts of smaller calls in this component.
            // Publish no such proof until every member has discharged its obligations.
            var pending = group.ToDictionary(member => member, member => CheckOne(member, group));
            var failed = pending.Values.FirstOrDefault(r => r.Status != "PROVED");
            foreach (var (member, local) in pending)
                done[member] = failed != null && local.Status == "PROVED"
                    ? local with { Status = "UNKNOWN", Detail = $"Recursive dependency {failed.Method} is {failed.Status}",
                        Reused = false, ProofKey = null }
                    : local;
            return done[m];
        }

        Report CheckOne(MethodDefinition m, MethodDefinition[] group)
        {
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
            string? measure = null;
            List<Loop> loops = [];
            var f = new Formula { Native = native, Options = options };
            Report report;
            try
            {
                bool collections = m.Parameters.Any(p => Formula.Kind(p.ParameterType) != null);
                bool objects = !m.IsStatic || m.Parameters.Any(p => p.ParameterType.MetadataType == MetadataType.Class)
                    || (!collections && attributes.Any(a => a.AttributeType.FullName == Modifies));
                if (!m.HasBody || m.HasGenericParameters || m.DeclaringType.HasGenericParameters)
                    throw new Unsupported("Expected non-generic method");
                if (!(collections && m.ReturnType.MetadataType == MetadataType.Void) && (!objects || m.ReturnType.MetadataType is not (MetadataType.Void or MetadataType.Class)))
                    _ = m.ReturnType.MetadataType.Bits();
                if (m.Parameters.Any(p => string.IsNullOrEmpty(p.Name) || p.Name is "result" or "true" or "false" or "this" or "null")
                    || m.Parameters.Select(p => p.Name).Distinct().Count() != m.Parameters.Count)
                    throw new BadContract("Missing, duplicate or reserved parameter name");
                string[] Read(string attr) => attributes.Where(a => a.AttributeType.FullName == attr)
                    .Select(a => a.ConstructorArguments.Count == 1 && a.ConstructorArguments[0].Value is string spec
                        ? spec : throw new BadContract("Expected one string per attribute")).ToArray();

                pre = Read(Requires);
                post = Read(Ensures);
                if (m == targetMethod && proposal != null)
                {
                    if (proposal.Guard != null) pre = [.. pre, proposal.Guard];
                    post = [proposal.Predicate];
                }
                var ranks = Read(Decreases);
                if (ranks.Length > 1) throw new BadContract("Expected one Decreases measure");
                measure = ranks.SingleOrDefault();
                if (group.Length > 0)
                {
                    if (measure == null) throw new Unsupported("Recursive calls require a Decreases measure");
                    if (objects || m.ReturnType.MetadataType != MetadataType.Int32 ||
                        m.Parameters.Any(p => p.ParameterType.MetadataType != MetadataType.Int32 &&
                            Formula.Kind(p.ParameterType) != CollectionKind.Array) ||
                        attributes.Any(a => a.AttributeType.FullName == Modifies))
                        throw new Unsupported("Recursion requires a pure static int method with int or read-only int[] arguments");
                    if (group.Length > 1 && (collections || group.Contains(targetMethod)))
                        throw new Unsupported("Mutual recursion requires scalar methods and declared contracts");
                }
                else if (measure != null) throw new BadContract("Decreases requires a recursive method");
                if (post.Length == 0 && !objects) throw new BadContract("Missing Ensures");
                loops = ControlFlowGraph.Discover(m);
                var specs = pre.Concat(post).Concat(loops.SelectMany(l => l.Contract.Invariants)).ToArray();
                bool extended = collections ||
                    specs.Any(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"\b(forall|exists|factorial)\s*\("));
                if (!objects && extended && ((m.ReturnType.MetadataType != MetadataType.Int32 && !(collections && m.ReturnType.MetadataType == MetadataType.Void)) ||
                    m.Parameters.Any(p => p.ParameterType.MetadataType != MetadataType.Int32 &&
                        Formula.Kind(p.ParameterType) == null) ||
                    m.Body.Variables.Any(v => v.VariableType.MetadataType is not (MetadataType.Int32 or MetadataType.Boolean))))
                    throw new Unsupported("Expected int or supported collection inputs and an int or void result");
                Report Check(bool integer)
                {
                    f = new Formula { Native = native, Options = options, Integer = integer, Extended = extended };
                    var names = m.Parameters.ToDictionary(p => p.Name, p => $"a{p.Index}");
                    if (collections) f.ConfigureCollections(m, names);
                    foreach (var p in m.Parameters) f.Input(names[p.Name], f.Arrays.Contains(names[p.Name]) ? MetadataType.Array : p.ParameterType.MetadataType);
                    var env = integer ? f.EntryTerms(names) : m.Environment(names);
                    foreach (string spec in pre) f.Assume(Specification.Parse(spec, env, integer), "requires " + spec);
                    if (group.Length > 0)
                    {
                        if (group.Length > 1 && extended)
                            throw new Unsupported("Mutual recursion requires scalar contracts");
                        f.Induction = new Induction(m, group, measure!, pre, post, env, f, dependencies);
                    }
                    new Interpreter(m, f, names, post, Resolve, loops).Run();
                    return f.Solve(name, m, names, trustedProofs);
                }
                // A proof over integers is sufficient only if every reachable arithmetic result fits.
                // Any failure, unsupported instruction or timeout falls back to the bit-vector model.
                if (objects)
                {
                    if (loops.Count > 0 || extended) throw new Unsupported("Object methods cannot mix loops, arrays or quantifiers yet");
                    var names = m.Parameters.ToDictionary(p => p.Name,p => $"a{p.Index}");
                    f.Heap = new SymbolicHeap(m,f,names);
                    if (post.Length == 0 && !f.Heap.Invariants.Values.Any(x => x.Length != 0) && f.Heap.Modifies.Length == 0)
                        throw new BadContract("Missing object contract");
                    f.Heap.Enter(pre);
                    new Interpreter(m,f,names,post,Resolve,loops).Run();
                    report = f.Solve(name,m,names,trustedProofs);
                }
                else if (extended) report = Check(true);
                else if (group.Length == 0 && loops.Any(l => l.Contract.Invariants.Any(i => i.Contains('*'))) &&
                    m.ReturnType.MetadataType == MetadataType.Int32 &&
                    m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Int32) &&
                    m.Body.Variables.All(v => v.VariableType.MetadataType is MetadataType.Int32 or MetadataType.Boolean))
                {
                    try { report = Check(true); }
                    catch (Unsupported) { report = Check(false); }
                }
                else report = Check(false);
            }
            catch (SolverDisagreement e) { report = new(name, "UNKNOWN", e.Message); }
            catch (Unsupported e) { report = new(name, "UNKNOWN", e.Message); }
            catch (BadContract e) { report = new(name, "INVALID", e.Message); }
            active.Remove(m);
            return report with
            {
                SourceLocation = report.Status == "PROVED" ? null : BuildDiagnostics.Location(m, report.Detail),
                Modifies = f.Heap?.Modifies ?? f.CollectionFrame,
                ClassInvariants = f.Heap?.Invariants ?? [],
                Blocks = ControlFlowGraph.Blocks(m),
                WitnessId = f.WitnessId,
                Bounds = f.Bounds,
                SolverProfile = f.Profile,
                SmtQuery = f.Query(obligation),
                AssertionLabels = obligation == null ? null : f.Labels,
                Loops = loops.Select(l => l.Contract).ToArray(),
                Decreases = measure,
                RecursiveGroup = group.Select(x => x.FullName).ToArray(),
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
