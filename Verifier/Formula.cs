using Mono.Cecil;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniRattle.Verification;

internal record HeadValue(string Symbol, MetadataType Type);
internal record Obligation(string Failure, string Message, string? Result, bool Abstract,
    Dictionary<string,HeadValue>? Head);

internal sealed class Formula
{
    readonly StringBuilder script = new();
    internal Dictionary<string,HeadValue>? Head { get; set; }
    internal bool Integer { get; set; }
    int next;
    internal List<Obligation> Checks { get; } = [];

    readonly Dictionary<string,int> widths = new();
    internal int Width(string x) => x.StartsWith("#x") ? (x.Length-2)*4 : widths[x];
    internal void Input(string name, MetadataType type)
    {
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
        Checks.Add(new(Bind($"(and {path} {failure})", true), message, result, abstractPath, Head));
    }

    internal Report Solve(string method, MethodDefinition m, Dictionary<string,string> parameters, IReadOnlySet<string>? trustedProofs)
    {
        if (Checks.Count == 0) throw new Unsupported("No proof obligations");
        // Hash the actual solver input, including substituted callee contracts and every obligation.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(script.ToString() + System.Text.Json.JsonSerializer.Serialize(Checks))));
        if (trustedProofs?.Contains(key) == true)
            return new Report(method, "PROVED", $"{Checks.Count} obligations reused") { ProofKey = key, Reused = true };
        using var solver = new Solver(Integer);
        solver.Write(script.ToString());
        // All definitions are total equations. Only the preconditions restrict inputs.
        if (!solver.Sat()) return new(method, "INVALID", "Contradictory preconditions");
        string any = string.Join(" ", Checks.Select(c => c.Failure));
        solver.Write($"(assert (or {any}))");
        if (!solver.Sat()) return new Report(method, "PROVED", $"{Checks.Count} obligations discharged") { ProofKey = key };

        if (Integer) throw new Unsupported("Retry with exact bit-vector semantics");
        var broken = Checks.First(c => solver.Value(c.Failure) == "true");
        var inputs = m.Parameters.ToDictionary(p => p.Name, p => p.ParameterType.MetadataType.Decode(solver.Bits(parameters[p.Name])));
        object? result = broken.Result is null ? null : m.ReturnType.MetadataType.Decode(solver.Bits(broken.Result));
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
    readonly Process process;
    readonly Timer watchdog;
    internal Solver(bool integer)
    {
        process = Process.Start(new ProcessStartInfo("z3", "-in -smt2")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
        }) ?? throw new InvalidOperationException("Could not start z3");
        watchdog = new Timer(_ => Stop(), null, 20000, Timeout.Infinite);
        Write("(set-option :timeout 5000)\n(set-option :produce-models true)\n" + (integer ? "(set-logic QF_NIA)" : "(set-logic QF_BV)"));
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
