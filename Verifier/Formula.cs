using Mono.Cecil;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniRattle.Verification;

public sealed record ArrayWitness(int Length, int[] Prefix, bool Truncated);
public sealed record BoundsWitness(string Parameter, int Index, int Length);
internal record HeadValue(string Symbol, MetadataType Type);
internal record Obligation(string Failure, string Message, string? Result, bool Abstract,
    Dictionary<string,HeadValue>? Head);

internal sealed record TracePoint(int Offset, Dictionary<string,string> Symbols);

internal sealed partial class Formula
{
    internal int? Unroll { get; init; }
    internal List<TracePoint>? Trace;
    internal Dictionary<string,TracePoint[]> Traces { get; } = [];
    internal string Script => script.ToString();
    readonly StringBuilder script = new();
    internal Dictionary<string,string>? CurrentCollections;
    readonly Dictionary<int,string> collectionSnapshots = [];
    internal SymbolicHeap? Heap { get; set; }
    readonly List<Dictionary<string,string>> snapshots = [];
    internal Dictionary<string,HeadValue>? Head { get; set; }
    internal int? WitnessId { get; private set; }
    internal BoundsWitness? Bounds { get; private set; }
    internal Dictionary<int,(string Array,string Index,string Length)> Reads { get; } = [];
    string Logic => Extended ? "ALL" : Integer ? "QF_NIA" : "QF_BV";
    internal bool Submitted { get; private set; }
    internal string? Query(int? id)
    {
        if (id is not int n || !Submitted || n < 1 || n > Checks.Count) return null;
        return $"(set-option :timeout {Solver.TimeoutMs})\n(set-logic {Logic})\n{script}(assert {Checks[n-1].Failure})\n(check-sat)\n";
    }

    internal bool Extended { get; set; }
    internal readonly HashSet<string> Arrays = [];
    internal bool Integer { get; set; }
    int next;
    internal List<(string Path,string Value)>? Returns { get; set; }
    internal List<Obligation> Checks { get; } = [];

    readonly Dictionary<string,int> widths = new();
    internal int Width(string x) => x.StartsWith("#x") ? (x.Length-2)*4 : widths[x];
    internal void Input(string name, MetadataType type)
    {
        if (Extended && type == MetadataType.Array)
        {
            Arrays.Add(name);
            if (Kinds.GetValueOrDefault(name) == CollectionKind.Dictionary)
                script.AppendLine($"(declare-fun {name}has (Int) Bool)");
            script.AppendLine($"(declare-const {name}len Int)");
            Assume($"(and (<= (- 1) {name}len) (<= {name}len 2147483647))");
            script.AppendLine($"(declare-const {name}data (Array Int Int))");
            // A total projection onto Int32 avoids a global quantified range axiom.
            script.AppendLine($"(define-fun {name}at ((j Int)) Int (let ((x (select {name}data j))) (ite (and (<= (- 2147483648) x) (<= x 2147483647)) x 0)))");
            return;
        }
        int width = widths[name] = type.StackWidth();
        if (Integer)
        {
            if (type is not (MetadataType.Int32 or MetadataType.Boolean)) throw new Unsupported("Not Int32");
            script.AppendLine($"(declare-const {name} Int)");
            Assume(type == MetadataType.Boolean ? $"(or (= {name} 0) (= {name} 1))" :
                $"(and (<= (- 2147483648) {name}) (<= {name} 2147483647))");
            return;
        }
        script.AppendLine($"(declare-const {name} (_ BitVec {width}))");
        if (type.Bits() < width) Assume($"(= {name} {type.Normalize(name)})");
    }
    internal void Assume(string expr) => script.AppendLine($"(assert {expr})");
    internal string Bind(string expr, bool boolean = false, int width = 32)
    {
        string name = $"v{next++}";
        widths[name] = width;
        script.AppendLine($"(declare-const {name} {(boolean ? "Bool" : Integer ? "Int" : $"(_ BitVec {width})")})");
        Assume($"(= {name} {expr})");
        return name;
    }

    internal void Check(string path, string failure, string message, string? result = null, bool abstractPath = false)
    {
        if (Checks.Count >= 512) throw new Unsupported("Too many proof obligations");
        if (Writable is {} root)
            collectionSnapshots[Checks.Count+1] = CurrentCollections?.GetValueOrDefault(root,root) ?? root;
        if (Heap != null) snapshots.Add(new(Heap.Current));
        Checks.Add(new(Bind($"(and {path} {failure})", true), message, result, abstractPath, Head));
        if (Trace != null) Traces[Checks[^1].Failure] = Trace.ToArray();
    }

    internal Report Solve(string method, MethodDefinition m, Dictionary<string,string> parameters, IReadOnlySet<string>? trustedProofs)
    {
        if (Checks.Count == 0) throw new Unsupported("No proof obligations");
        Submitted = true;
        // Hash the actual solver input, including substituted callee contracts and every obligation.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(script.ToString() + System.Text.Json.JsonSerializer.Serialize(Checks))));
        if (trustedProofs?.Contains(key) == true)
            return new Report(method, "PROVED", $"{Checks.Count} obligations reused") { ProofKey = key, Reused = true };
        using var solver = new Solver(Logic);
        solver.Write(script.ToString());
        // All definitions are total equations. Only the preconditions restrict inputs.
        if (!solver.Sat()) return new(method, "INVALID", "Contradictory preconditions");
        string any = string.Join(" ", Checks.Select(c => c.Failure));
        solver.Write($"(assert (or {any}))");
        if (!solver.Sat()) return new Report(method, "PROVED", $"{Checks.Count} obligations discharged") { ProofKey = key };

        if (Integer && !Extended) throw new Unsupported("Retry with exact bit-vector semantics");
        var broken = Checks.First(c => solver.Value(c.Failure) == "true");
        WitnessId = Checks.IndexOf(broken) + 1;
        if (Extended)
        {
            if (Reads.TryGetValue(WitnessId.Value, out var read))
                Bounds = new(parameters.Single(p => p.Value == read.Array).Key,
                    solver.Number(read.Index),solver.Number(read.Length));
            object? View(string root, string id)
            {
                int length = solver.Number(id + "len");
                if (length < 0) return null;
                if (Kinds.GetValueOrDefault(root) == CollectionKind.Dictionary)
                {
                    var entries = new Dictionary<int,int?>();
                    foreach (var sampleKey in parameters.Values.Where(v => !Arrays.Contains(v)).Select(solver.Number).Append(0).Distinct())
                    {
                        string k = sampleKey < 0 ? $"(- {-(long)sampleKey})" : sampleKey.ToString();
                        entries[sampleKey] = solver.Number($"(ite ({id}has {k}) 1 0)") == 1 ? solver.Number($"({id}at {k})") : null;
                    }
                    return new DictionaryWitness(entries, true);
                }
                var prefix = Enumerable.Range(0,Math.Min(16,length)).Select(i => solver.Number($"({id}at {i})")).ToArray();
                return new ArrayWitness(length,prefix,length > prefix.Length);
            }
            var values = parameters.ToDictionary(p => p.Key, p => Arrays.Contains(p.Value)
                ? View(p.Value,p.Value)! : (object)solver.Number(p.Value));
            Dictionary<string,object?>? atCheck = null;
            if (Writable is {} root && collectionSnapshots.TryGetValue(WitnessId.Value, out string? version))
                atCheck = new() { [parameters.Single(p => p.Value == root).Key] = View(root,version) };
            var snapshot = broken.Head?.ToDictionary(p => p.Key, p => (object)solver.Number(p.Value.Symbol));
            bool hypothetical = broken.Abstract || broken.Message.Contains("Int32 range");
            return new Report(method, hypothetical ? "UNKNOWN" : "FAILED", broken.Message, values,
                broken.Result == null ? null : solver.Number(broken.Result)) { LoopHead = snapshot, CollectionsAtCheck = atCheck };
        }
        var inputs = m.Parameters.ToDictionary(p => p.Name, p =>
            (p.ParameterType.MetadataType == MetadataType.Class ? MetadataType.UInt32 : p.ParameterType.MetadataType)
            .Decode(solver.Bits(parameters[p.Name])));
        object? result = broken.Result is null ? null :
            (m.ReturnType.MetadataType == MetadataType.Class ? MetadataType.UInt32 : m.ReturnType.MetadataType)
                .Decode(solver.Bits(broken.Result));
        if (Heap != null)
            return new Report(method,"FAILED",broken.Message,inputs,result)
            {
                State = new(Heap.Snapshot(solver,Heap.Initial),Heap.Snapshot(solver,snapshots[WitnessId.Value-1]))
            };
        if (broken.Abstract)
        {
            var head = broken.Head?.ToDictionary(p => p.Key, p => p.Value.Type.Decode(solver.Bits(p.Value.Symbol)));
            var prefix = head == null ? "Possible violation under callee contracts only: " : "Unproved loop obligation: ";
            return new Report(method, "UNKNOWN", prefix + broken.Message, inputs, result) { LoopHead = head };
        }
        return new(method, "FAILED", broken.Message, inputs, result);
    }
}

// One Z3 subprocess per method, with a per-query timeout and a wall-clock cap.
internal sealed class Solver : IDisposable
{
    internal const int TimeoutMs = 10000;
    readonly Process process;
    readonly Timer watchdog;
    internal Solver(string logic)
    {
        process = Process.Start(new ProcessStartInfo("z3", "-in -smt2")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
        }) ?? throw new InvalidOperationException("Could not start z3");
        watchdog = new Timer(_ => Stop(), null, 20000, Timeout.Infinite);
        Write($"(set-option :timeout {Solver.TimeoutMs})\n(set-option :produce-models true)\n" + $"(set-logic {logic})");
    }

    internal void Write(string command) => process.StandardInput.WriteLine(command);
    string Query(string command)
    {
        Write(command);
        process.StandardInput.Flush();
        string? reply = process.StandardOutput.ReadLine();
        if (reply is null || reply.StartsWith("(error"))
            throw new Unsupported($"Z3: {reply ?? "stopped or timed out"}");
        return reply.Trim();
    }
    internal bool Sat() => Query("(check-sat)") switch
    {
        "sat" => true, "unsat" => false, var answer => throw new Unsupported($"Z3: {answer}")
    };
    internal string Value(string name)
    {
        string answer = Query($"(get-value ({name}))");
        var match = Regex.Match(answer, @"^\(\(\w+\s+(true|false|#x(?:[0-9a-fA-F]{8}){1,2})\)\)$");
        if (!match.Success) throw new Unsupported($"Unexpected model: {answer}");
        return match.Groups[1].Value;
    }
    internal int Number(string expression)
    {
        string reply = Query($"(get-value ({expression}))");
        string prefix = $"(({expression} ";
        if (!reply.StartsWith(prefix,StringComparison.Ordinal) || !reply.EndsWith("))"))
            throw new Unsupported($"Unexpected integer model: {reply}");
        string value = reply[prefix.Length..^2];
        if (value.StartsWith("(- ") && value.EndsWith(")")) value = "-" + value[3..^1];
        return int.TryParse(value,out int n) ? n : throw new Unsupported("Integer model outside Int32");
    }
    internal ulong Bits(string name) => Convert.ToUInt64(Value(name)[2..], 16);
    void Stop()
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
    }
    public void Dispose()
    {
        watchdog.Dispose();
        Stop();
        process.WaitForExit();
        process.Dispose();
    }
}
