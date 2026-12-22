using MiniRattle.Verification;

namespace CSProve;

/// <summary>Choose the external Z3 executable or the in-process libz3 native interface.</summary>
public enum SolverBackend { Process, Native }

/// <summary>CrossCheck requires cvc5 to confirm both satisfiability checks for each method.</summary>
public sealed record SolverOptions(SolverBackend Backend = SolverBackend.Process, bool CrossCheck = false, bool Profile = false);

/// <summary>Outcome for a single annotated method.</summary>
public enum Verdict { Proved, Failed, Invalid, Unknown }

/// <summary>One method and its obligations. Evidence contains any model, state and loop witnesses.</summary>
public sealed class MethodResult
{
    internal MethodResult(Report report) => Evidence = report;

    public Report Evidence { get; }
    public string Method => Evidence.Method;
    public string Signature => Evidence.Signature;
    public string Detail => Evidence.Detail;
    public string? SourceLocation => Evidence.SourceLocation;
    public IReadOnlyList<string> Obligations => Array.AsReadOnly(Evidence.Obligations);
    public Verdict Verdict => Evidence.Status switch
    {
        "PROVED" => Verdict.Proved,
        "FAILED" => Verdict.Failed,
        "INVALID" => Verdict.Invalid,
        _ => Verdict.Unknown
    };
}

/// <summary>A proof succeeds only when at least one method matched and all matched methods proved.</summary>
public sealed class VerificationResult
{
    internal VerificationResult(IEnumerable<Report> reports) =>
        Methods = Array.AsReadOnly(reports.Select(r => new MethodResult(r)).ToArray());

    public IReadOnlyList<MethodResult> Methods { get; }
    public bool Succeeded => ExitCode == 0;
    /// <summary>0 for success, 1 for counterexamples, 2 for no matches, invalid or inconclusive results.</summary>
    public int ExitCode => Methods.Count == 0 || Methods.Any(m => m.Verdict is Verdict.Invalid or Verdict.Unknown)
        ? 2 : Methods.Any(m => m.Verdict == Verdict.Failed) ? 1 : 0;
}

/// <summary>Checks compiled contracts without invoking the target methods or reusing cached proofs.</summary>
public static class ContractVerifier
{
    /// <param name="assemblyPath">Path to a compiled managed assembly. Z3 must be on PATH.</param>
    /// <param name="method">Qualified method name, full Cecil signature, or null for all annotated methods.</param>
    /// <returns>All matching verdicts. Assembly loading and solver launch errors propagate as exceptions.</returns>
    public static VerificationResult Verify(string assemblyPath, string? method = null) =>
        Verify(assemblyPath, method, new SolverOptions());

    /// <summary>Verify with explicit, per-request solver options.</summary>
    public static VerificationResult Verify(string assemblyPath, string? method, SolverOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        if (method != null) ArgumentException.ThrowIfNullOrWhiteSpace(method);
        return new VerificationResult(Checker.Verify(assemblyPath, method, options:options));
    }
}
