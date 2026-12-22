using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace CSProve.Runtime;

/// <summary>Explicit checks that run in both Debug and Release builds.</summary>
public static class RuntimeContract
{
    /// <summary>Check a precondition before executing an operation.</summary>
    /// <exception cref="ContractViolationException">The condition is false.</exception>
    public static void Require([DoesNotReturnIf(false)] bool condition, string? message = null,
        [CallerArgumentExpression(nameof(condition))] string expression = "",
        [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!condition)
            throw new ContractViolationException(ContractKind.Precondition, expression, message, member, file, line);
    }

    /// <summary>Check a postcondition before returning.</summary>
    /// <exception cref="ContractViolationException">The condition is false.</exception>
    public static void Ensure([DoesNotReturnIf(false)] bool condition, string? message = null,
        [CallerArgumentExpression(nameof(condition))] string expression = "",
        [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!condition)
            throw new ContractViolationException(ContractKind.Postcondition, expression, message, member, file, line);
    }

    /// <summary>Check an object or loop invariant at this point.</summary>
    /// <exception cref="ContractViolationException">The condition is false.</exception>
    public static void Invariant([DoesNotReturnIf(false)] bool condition, string? message = null,
        [CallerArgumentExpression(nameof(condition))] string expression = "",
        [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!condition)
            throw new ContractViolationException(ContractKind.Invariant, expression, message, member, file, line);
    }

    /// <summary>Check a local assertion.</summary>
    /// <exception cref="ContractViolationException">The condition is false.</exception>
    public static void Assert([DoesNotReturnIf(false)] bool condition, string? message = null,
        [CallerArgumentExpression(nameof(condition))] string expression = "",
        [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!condition)
            throw new ContractViolationException(ContractKind.Assertion, expression, message, member, file, line);
    }

    /// <summary>Copy an array of unmanaged values before a mutation for use in subsequent checks.</summary>
    public static T[] Snapshot<T>(T[] values) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(values);
        return (T[])values.Clone();
    }
}
