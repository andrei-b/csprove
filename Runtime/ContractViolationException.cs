namespace CSProve.Runtime;

/// <summary>The role of a check in the calling program.</summary>
public enum ContractKind
{
    /// <summary>A requirement on entry.</summary>
    Precondition,
    /// <summary>A guarantee on successful return.</summary>
    Postcondition,
    /// <summary>A property of a valid object or loop state.</summary>
    Invariant,
    /// <summary>A property at a particular program point.</summary>
    Assertion
}

/// <summary>A runtime contract evaluated to false at the indicated call site.</summary>
public sealed class ContractViolationException : Exception
{
    /// <summary>The kind of check that failed.</summary>
    public ContractKind Kind { get; }
    /// <summary>The C# predicate supplied by the caller.</summary>
    public string Expression { get; }
    /// <summary>Optional explanation supplied by the caller.</summary>
    public string? Detail { get; }
    /// <summary>The member containing the check.</summary>
    public string MemberName { get; }
    /// <summary>Source path supplied by the compiler, subject to path mapping.</summary>
    public string FilePath { get; }
    /// <summary>One-based source line, or zero when unavailable.</summary>
    public int LineNumber { get; }

    internal ContractViolationException(ContractKind kind, string expression, string? detail,
        string member, string file, int line)
        : base($"{kind} failed in {member} ({Path.GetFileName(file)}:{line}): {expression}" +
            (string.IsNullOrEmpty(detail) ? "" : $" - {detail}"))
    {
        Kind = kind;
        Expression = expression;
        Detail = detail;
        MemberName = member;
        FilePath = file;
        LineNumber = line;
    }
}
