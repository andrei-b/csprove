using System.Diagnostics;
using System.Text.RegularExpressions;
using CSProve;

namespace MiniRattle.Verification;

public sealed record SolverProfile(string Backend, string Logic, bool CrossCheck)
{
    public bool ReusedContext { get; internal set; }
    public int Checks { get; internal set; }
    public double CheckMilliseconds { get; internal set; }
    public double CrossCheckMilliseconds { get; internal set; }
    public int ModelQueries { get; internal set; }
}

internal interface ISmtSolver : IDisposable
{
    void Write(string command);
    void Push() => Write("(push 1)");
    void Pop(int count = 1) => Write($"(pop {count})");
    bool Sat();
    string Value(string name);
    int Number(string expression);
    ulong Bits(string name);
}

// The transport only receives formulas produced by the verifier. Echoes and diagnostics
// are never accepted as verdicts. Each session scopes the assertions of one method.
internal interface ISmtSession : IDisposable
{
    void Write(string command);
    string Query(string command);
}

internal sealed class Solver : ISmtSolver
{
    internal const int TimeoutMs = 10000;
    readonly ISmtSession primary;
    readonly ISmtSession? secondary;
    readonly SolverProfile? profile;
    internal Solver(string logic, SolverOptions? options = null, SolverProfile? profile = null, NativeContexts? contexts = null)
    {
        this.profile = profile;
        primary = options?.Backend switch
        {
            null or SolverBackend.Process => new ProcessSession(),
            SolverBackend.Native => (contexts ?? throw new InvalidOperationException("Missing native session owner")).Rent(logic,profile),
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        try
        {
            if (options?.Backend != SolverBackend.Native)
                primary.Write($"(set-option :timeout {TimeoutMs})\n(set-option :produce-models true)\n(set-logic {logic})");
            if (options?.CrossCheck == true) secondary = new ProcessSession("cvc5",$"--lang=smt2 --incremental --tlimit-per={TimeoutMs}");
            secondary?.Write($"(set-logic {logic})");
        }
        catch { Dispose(); throw; }
    }

    public void Write(string command)
    {
        primary.Write(command);
        secondary?.Write(command);
    }

    public bool Sat()
    {
        long start = Stopwatch.GetTimestamp();
        string result = primary.Query("(check-sat)");
        if (profile != null)
        {
            profile.Checks++;
            profile.CheckMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        if (result is not ("sat" or "unsat")) throw new Unsupported($"Z3: {result}");
        if (secondary != null)
        {
            start = Stopwatch.GetTimestamp();
            string other = secondary.Query("(check-sat)");
            if (profile != null) profile.CrossCheckMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (result != other)
                throw new SolverDisagreement($"Cross-check failed. Z3 returned {result}, cvc5 returned {other}.");
        }
        return result == "sat";
    }

    string Query(string command)
    {
        if (profile != null) profile.ModelQueries++;
        return primary.Query(command);
    }

    public string Value(string name)
    {
        string answer = Query($"(get-value ({name}))");
        var match = Regex.Match(answer, @"^\(\(\w+\s+(true|false|#x(?:[0-9a-fA-F]{8}){1,2})\)\)$");
        if (!match.Success) throw new Unsupported($"Unexpected model: {answer}");
        return match.Groups[1].Value;
    }
    public int Number(string expression)
    {
        string reply = Query($"(get-value ({expression}))");
        string prefix = $"(({expression} ";
        if (!reply.StartsWith(prefix,StringComparison.Ordinal) || !reply.EndsWith("))"))
            throw new Unsupported($"Unexpected integer model: {reply}");
        string value = reply[prefix.Length..^2];
        if (value.StartsWith("(- ") && value.EndsWith(")")) value = "-" + value[3..^1];
        return int.TryParse(value,out int n) ? n : throw new Unsupported("Integer model outside Int32");
    }
    public ulong Bits(string name) => Convert.ToUInt64(Value(name)[2..], 16);

    public void Dispose()
    {
        try { secondary?.Dispose(); }
        finally { primary.Dispose(); }
    }
}

// A disagreement must never be swallowed by a retry with a different arithmetic model.
internal sealed class SolverDisagreement(string message) : Exception(message);

internal sealed class ProcessSession : ISmtSession
{
    readonly Process process;
    readonly Timer watchdog;
    internal ProcessSession(string program = "z3", string arguments = "-in -smt2")
    {
        process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
        }) ?? throw new InvalidOperationException($"Could not start {program}");
        watchdog = new Timer(_ => Stop(), null, 20000, Timeout.Infinite);
    }

    public void Write(string command) => process.StandardInput.WriteLine(command);
    public string Query(string command)
    {
        Write(command);
        process.StandardInput.Flush();
        string? reply = process.StandardOutput.ReadLine();
        if (reply is null || reply.StartsWith("(error"))
            throw new Unsupported($"{process.StartInfo.FileName}: {reply ?? "stopped or timed out"}");
        return reply.Trim();
    }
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
