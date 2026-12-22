using MiniRattle.Verification;
using System.Text.Json;

if (args is ["--version"])
{
    Console.WriteLine($"csprove {typeof(Program).Assembly.GetName().Version!.ToString(3)}");
    return 0;
}
if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("Usage: csprove assembly.dll [--method Namespace.Type.Method] [--json | --msbuild] [--obligation N] [--infer | --candidate EXPR]");
    Console.WriteLine("Editor: csprove assembly.dll --list-methods");
    Console.WriteLine("Verification: [--solver process|native] [--cross-check] [--profile]");
    Console.WriteLine("Evidence: --method Type.Name [--obligation N] [--export-smt2 FILE] [--core] [--certificate DIR --signature Cpc.eo]");
    Console.WriteLine("Counterexamples: --method Type.Name --find [--bound 0..5] [--minimize] [--replay JSON] [--xunit | --json]");
    Console.WriteLine("Repair: --method Type.Name --sources DIR (--diagnose | --repair [--replacement EXPR] [--apply])");
    return args.Length == 0 ? 2 : 0;
}
if (args is [var assembly, "--list-methods"])
{
    try { Console.WriteLine(JsonSerializer.Serialize(Checker.ListMethods(assembly))); return 0; }
    catch (Exception e) { Console.Error.WriteLine($"Cannot list contract methods: {e.Message}"); return 2; }
}
if (args.Contains("--find"))
{
    try
    {
        string? selected = null;
        bool shrink = false, test = false, machine = false;
        int bound = 3;
        JsonElement? inputs = null;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--find": break;
                case "--method": selected = args[++i]; break;
                case "--bound": bound = int.Parse(args[++i]); break;
                case "--minimize": shrink = true; break;
                case "--xunit": test = true; break;
                case "--json": machine = true; break;
                case "--replay": inputs = JsonSerializer.Deserialize<JsonElement>(args[++i]); break;
                default: throw new ArgumentException($"Unexpected option {args[i]}");
            }
        }
        if (selected == null || (test && machine)) throw new ArgumentException("Select one --method and one output format");
        var witness = Checker.Find(args[0], selected, bound, shrink, inputs);
        if (machine) Console.WriteLine(JsonSerializer.Serialize(witness));
        else if (test)
        {
            if (witness.RegressionTest == null) throw new ArgumentException("No public regression test available: " + witness.Detail);
            Console.Write(witness.RegressionTest);
        }
        else
        {
            Console.WriteLine($"{witness.Status} {selected}  {witness.Detail}");
            if (witness.Inputs != null) Console.WriteLine($"Inputs {JsonSerializer.Serialize(witness.Inputs)}");
            foreach (var step in witness.Trace ?? []) Console.WriteLine($"{step.Location}  {JsonSerializer.Serialize(step.Values)}");
            if (witness.Expected != null) Console.WriteLine($"Expected {witness.Expected}");
        }
        return witness.Status switch { "FOUND" => 1, "NOT_FOUND" => 0, _ => 2 };
    }
    catch (Exception e) { Console.Error.WriteLine($"Counterexample search error: {e.Message}"); return 2; }
}
var backend = CSProve.SolverBackend.Process;
bool crossCheck = false, profile = false, core = false;
string? export = null, certificate = null, signature = null;
string? method = null;
int? obligation = null;
bool msbuild = false, json = false, reuse = false, infer = false;
string? candidate = null, sources = null, replacement = null;
bool diagnose = false, repair = false, apply = false;
for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--solver" && i+1 < args.Length && args[i+1] is "native" or "process")
        backend = args[++i] == "native" ? CSProve.SolverBackend.Native : CSProve.SolverBackend.Process;
    else if (args[i] == "--cross-check") crossCheck = true;
    else if (args[i] == "--profile") profile = true;
    else if (args[i] == "--core") core = true;
    else if (args[i] == "--export-smt2" && i+1 < args.Length) export = args[++i];
    else if (args[i] == "--certificate" && i+1 < args.Length) certificate = args[++i];
    else if (args[i] == "--signature" && i+1 < args.Length) signature = args[++i];
    else if (args[i] == "--msbuild") msbuild = true;
    else if (args[i] == "--json") json = true;
    else if (args[i] == "--repair") repair = true;
    else if (args[i] == "--diagnose") diagnose = true;
    else if (args[i] == "--apply") apply = true;
    else if (args[i] == "--sources" && i+1 < args.Length) sources = args[++i];
    else if (args[i] == "--replacement" && i+1 < args.Length) replacement = args[++i];
    else if (args[i] == "--infer") infer = true;
    else if (args[i] == "--candidate" && i+1 < args.Length) candidate = args[++i];
    else if (args[i] == "--method" && i+1 < args.Length) method = args[++i];
    else if (args[i] == "--obligation" && i+1 < args.Length && int.TryParse(args[++i],out var id) && id > 0)
    {
        obligation = id;
        json = true;
    }
    else if (args[i] == "--trusted-proof-keys") reuse = true;
    else { Console.Error.WriteLine($"Invalid option: {args[i]}"); return 2; }
}
void ToolError(string message)
{
    if (msbuild) Console.WriteLine($"CSProve: error CSP100: {message.ReplaceLineEndings(" ")}");
    else Console.Error.WriteLine(message);
}

try
{
    bool evidence = core || export != null || certificate != null;
    if (signature != null && certificate == null) throw new ArgumentException("--signature requires --certificate.");
    if (evidence && (method == null || msbuild)) throw new ArgumentException("Select one --method for evidence output without --msbuild.");
    if ((evidence || crossCheck || profile || backend != CSProve.SolverBackend.Process) && (reuse || infer || candidate != null || repair || diagnose))
        throw new ArgumentException("Solver options require fresh verification.");
    if (msbuild && (json || repair || diagnose || apply || sources != null || replacement != null || infer || reuse || candidate != null))
        throw new ArgumentException("--msbuild supports only --method.");
    if (repair || diagnose || apply || sources != null || replacement != null)
    {
        if (diagnose == repair || method == null || sources == null || infer || reuse || obligation != null ||
            candidate != null || (diagnose && (replacement != null || apply)))
            throw new ArgumentException("Select --diagnose or --repair, --method and --sources.");
        var r = RepairEngine.Repair(args[0],method,sources,replacement,diagnose,apply);
        if (json) Console.WriteLine(JsonSerializer.Serialize(r,new JsonSerializerOptions{WriteIndented=true}));
        else
        {
            Console.WriteLine($"{r.Status}  {r.Signature}");
            Console.WriteLine($"  {r.Diagnosis}");
            if (r.Original.Values != null) Console.WriteLine($"  Witness {JsonSerializer.Serialize(r.Original.Values)}");
            if (r.Expression != null) Console.WriteLine($"  {r.File} line {r.Line}  {r.Expression}");
            foreach (var t in r.Trials ?? [])
                Console.WriteLine($"  {t.Status}  {t.Expression}  ({t.Detail})");
            if (r.Backup != null) Console.WriteLine($"  Backup {r.Backup}. Rebuild and rerun tests.");
            else Console.WriteLine("  Source unchanged.");
        }
        return r.Status switch { "DIAGNOSED" or "VERIFIED" or "APPLIED" => 0, "NO_VERIFIED_REPAIR" => 1, _ => 2 };
    }
    if (infer || candidate != null)
    {
        if (method == null || reuse || obligation != null || (infer && candidate != null))
            throw new ArgumentException("Select one method and either --infer or --candidate, without proof reuse.");
        var inference = Checker.Infer(args[0],method,candidate);
        if (json) Console.WriteLine(JsonSerializer.Serialize(inference,new JsonSerializerOptions { WriteIndented = true }));
        else
        {
            Console.WriteLine($"{inference.Signature}  declared: {inference.DeclaredStatus}");
            foreach (var pre in inference.Requires) Console.WriteLine($"  requires {pre}");
            foreach (var field in inference.Modifies) Console.WriteLine($"  modifies {field}");
            foreach (var c in inference.Candidates)
            {
                if (infer && c.Status == "FAILED" &&
                    !inference.Candidates.Any(other => other.Ensures == c.Ensures && other.AdditionalRequires != null))
                    continue;
                string domain = c.AdditionalRequires == null ? "" : $"  [if {c.AdditionalRequires}]";
                Console.WriteLine($"{c.Status,-8} {c.Ensures}{domain}");
                if (c.Status != "PROVED")
                {
                    Console.WriteLine($"         {c.Detail}");
                    if (c.Inputs != null) Console.WriteLine($"         inputs {JsonSerializer.Serialize(c.Inputs)}");
                    if (c.Result != null) Console.WriteLine($"         result {JsonSerializer.Serialize(c.Result)}");
                    if (c.State != null) Console.WriteLine($"         state {JsonSerializer.Serialize(c.State)}");
                    if (c.LoopHead != null) Console.WriteLine($"         hypothetical loop head {JsonSerializer.Serialize(c.LoopHead)}");
                }
            }
            if (infer)
            {
                int proved = inference.Candidates.Count(c => c.Status == "PROVED");
                Console.WriteLine($"Review only. {proved} of {inference.Candidates.Count} hypotheses proved. Use --json for all outcomes.");
            }
        }
        if (infer) return 0;
        return inference.Candidates.Single().Status switch { "PROVED" => 0, "FAILED" => 1, _ => 2 };
    }
    var reports = Checker.Verify(args[0], method, reuse ? JsonSerializer.Deserialize<HashSet<string>>(Console.ReadLine()!) : null, obligation ?? (evidence ? 0 : null), new CSProve.SolverOptions(backend,crossCheck,profile));
    if (evidence)
    {
        if (reports.Count != 1 || reports[0].SmtQuery is not string query)
            throw new ArgumentException("Expected one method with a submitted solver query and a valid obligation.");
        var selected = reports[0];
        if (export != null) SolverEvidence.Save(export,query);
        if (core) selected = selected with { UnsatCore = SolverEvidence.Core(selected,query,obligation) };
        if (certificate != null)
        {
            if (selected.Status != "PROVED") throw new ArgumentException("Certificates require a proved method.");
            selected = selected with { CheckedCertificate = SolverEvidence.Certify(query,certificate,
                signature ?? Environment.GetEnvironmentVariable("CSPROVE_CPC_SIGNATURE")) };
        }
        reports[0] = selected;
    }
    if (msbuild) BuildDiagnostics.Write(args[0], reports);
    else if (json) Console.WriteLine(JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
    else foreach (var r in reports)
    {
        Console.WriteLine($"{r.Status,-8} {r.Method}  {r.Detail}");
        if (r.UnsatCore != null)
            foreach (var assertion in r.UnsatCore) Console.WriteLine($"         core  {assertion}");
        if (r.CheckedCertificate != null) Console.WriteLine($"         Ethos checked {r.CheckedCertificate}");
        if (r.SolverProfile is {} stats)
            Console.WriteLine($"         {stats.Backend} {stats.Logic}{(stats.ReusedContext ? " (reused context)" : "")}  {stats.Checks} checks {stats.CheckMilliseconds:F2} ms, {stats.ModelQueries} model queries" +
                (stats.CrossCheck ? $", cvc5 {stats.CrossCheckMilliseconds:F2} ms" : ""));
        if (r.Decreases != null)
            Console.WriteLine($"         decreases {r.Decreases}  (group size {r.RecursiveGroup.Length})");
        if (r.Bounds is {} b) Console.WriteLine($"         {b.Parameter}[{b.Index}] with length {b.Length}");
        if (r.CollectionsAtCheck != null)
            Console.WriteLine($"         at check {JsonSerializer.Serialize(r.CollectionsAtCheck)}");
        if (r.State != null)
        {
            Console.WriteLine($"         entry    {JsonSerializer.Serialize(r.State.Entry)}");
            Console.WriteLine($"         at check {JsonSerializer.Serialize(r.State.AtCheck)}");
        }
        if (r.Values is { Count: > 0 } || r.LoopHead != null)
        {
            if (r.LoopHead != null)
            {
                Console.WriteLine("         hypothetical loop head " + string.Join(", ", r.LoopHead.Select(p => $"{p.Key}={JsonSerializer.Serialize(p.Value)}")));
                continue;
            }
            var values = r.Values!.Select(p => $"{p.Key}={JsonSerializer.Serialize(p.Value)}");
            Console.WriteLine($"         {string.Join(", ", values)}" +
                (r.ReturnValue is {} n ? $" -> result={n}" : r.Detail.Contains("Exception") ? " -> throws" : ""));
        }
    }
    if (reports.Count == 0 && !msbuild) Console.Error.WriteLine("No matching annotated methods");
    return new CSProve.VerificationResult(reports).ExitCode;
}
catch (System.ComponentModel.Win32Exception e)
{
    ToolError($"Cannot launch solver. Check PATH. {e.Message}");
    return 2;
}
catch (Exception e) { ToolError($"Verification error: {e.Message}"); return 2; }
