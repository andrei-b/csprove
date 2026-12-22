# csprove

A C# contract verifier inspired by Rattle.

## MiniRattle 0.4

See [the Windows demo, SQLite and MCP guide](Agent.md) for the new features.

A small C# experiment in verifying contracts on compiled .NET methods. Mono.Cecil reads the CIL from a DLL. The verifier symbolically follows branches and checks annotated loops by induction and asks Z3 whether any allowed input violates the contract or raises a modeled exception. It never invokes the target methods. The separate test program calls known fixtures to replay counterexamples.

## Loop verification

Build the solution and run Loops.cmd on Windows, or run the following command from the project root.

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --method Loops.Sum --json

[Loops.cs](Samples/Loops.cs) includes a triangular sum, a counter, a countdown and a verified caller. Place markers at the beginning of a while body. They describe the state **before the guard**, including the zero-iteration case.

```csharp
[Requires("n >= 0 && n <= 10000")]
[Ensures("result * 2 == n * (n + 1)")]
public static int Sum(int n)
{
    int sum = 0, i = 0;
    while (i < n)
    {
        Contract.Invariant("0 <= i && i <= n");
        Contract.Invariant("2 * sum == i * (i + 1)");
        Contract.Decreases("n - i");
        i++;
        sum += i;
    }
    return sum;
}
```

The verifier checks initialization, then replaces every location written in the loop with an arbitrary typed value satisfying the invariants. Each continuing path must preserve the invariants and strictly decrease the integer measure. The measure must be nonnegative whenever the guard enters the body. Exit paths must establish the method contract. No iteration limit is used as a proof. An unproved inductive step returns UNKNOWN because the hypothetical state may be unreachable. A concrete initialization violation can return FAILED.

Use a matching portable PDB beside the DLL for named locals. Alternatively put `Contract.Bind("i", i);` and `Contract.Bind("sum", sum);` before the invariants. Explicit bindings replace symbol lookup and take direct Int32 local loads. Loop parameters refer to their current values. Method postconditions still use entry values. The marker methods have empty runtime bodies.

Version 0.4 supports sequential single-entry loops compiled with a jump to the guard and one conditional back edge to the body. Nested loops, multiple back edges, missing annotations and unsupported layouts return UNKNOWN. A malformed annotation can return INVALID. Keep both assembly and symbols trusted. For nonlinear Int32 invariants the verifier first tries mathematical integers with separate range checks for arithmetic. When that proof is inconclusive, it retries with bit vectors. Solver limits still apply.

## Typed contracts

On Windows install the .NET 8 SDK and Z3 on PATH, then run `MiniRattle.cmd --build`. Double-click Typed.cmd to run all 15 methods in [Typed.cs](Samples/Typed.cs). Nine should pass and six deliberately fail.

| C# type | Contract interpretation |
| --- | --- |
| bool | Boolean predicates, negation, conjunction, disjunction and equality |
| sbyte, short, int, long | Signed integers with 8, 16, 32 or 64 bits at storage boundaries |
| byte, ushort, uint, ulong | Unsigned integers with 8, 16, 32 or 64 bits at storage boundaries |
| char | One UTF-16 code unit. Use numeric constants such as 48 for the digit zero. |

Use these types for arguments, local variables and results. The same rules apply to verified calls. Contract comparisons use mathematical values. Use the C# type name followed by .MinValue or .MaxValue for numeric limits. Boolean and numeric terms cannot be compared directly.

    [Ensures("result == (online && !charging && battery > 0)")]
    public static bool CanMove(bool online, bool charging, byte battery)
        => online && !charging && battery > 0;

WideSum widens its first operand before adding. BrokenWideSum widens the result after the 32-bit addition has already overflowed. BrokenByte wraps at 255 while CheckedByte throws at the same input.

The CLI JSON fields Inputs and Result contain Booleans or integer numbers. Read ParameterTypes and ReturnType for their declared types. Use an integer-preserving JSON reader for 64-bit values. In C# use Report.Values and Report.ReturnValue. The older Inputs and Result accessors cover Int32-compatible values only.

Floating-point values, decimal, native-sized integers, enums, strings, arrays and objects remain unsupported. Some integer opcodes, including shifts and remainder, also return UNKNOWN.

## Run it

Install the .NET 8 SDK and a Z3 command-line executable on PATH. On Ubuntu with the .NET 8 SDK already installed, try `sudo apt install z3`. An alternative in a Python virtual environment is `pip install z3-solver==4.12.2.0`. Run `z3 --version` to check availability. The first restore downloads Mono.Cecil 0.11.6 from NuGet.

From the extracted MiniRattle directory on Linux or macOS run

```bash
bash check.sh
```

This builds Debug and Release, runs the test program in both configurations and checks CLI exit codes. The script expects 15 deliberate failures in the samples. A successful run ends with "All checks passed, including expected failures."

To work interactively, run these commands from the same directory.

```bash
dotnet build MiniRattle.sln -c Release -m:1
dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --method Examples.Abs
dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --method Examples.BrokenAbs --json
```

The second verification returns exit code 1. Remove the method filter to scan all annotated methods, including all overloads. For nested types use Cecil's Outer/Inner naming.

## Everyday examples

On Windows, double-click `Everyday.cmd` to run five pairs. For each pair, the broken method should fail and the corrected method should pass. Both versions use the same contract. Edit Samples/Everyday.cs and run MiniRattle.cmd --build to rebuild and test.

| Method | Input to try | Correct result |
| --- | --- | --- |
| Shipping | 5000 cents | Free shipping at exactly $50 |
| StockLeft | 3 in stock, 5 requested | 0 left |
| NextTrack | Index 2 of 3 tracks | Back to index 0 |
| Pages | 11 items, 10 per page | 2 pages |
| Seconds | 35,791,395 minutes | 2,147,483,647 seconds, capped to prevent overflow |

## First experiment

Open Samples/Examples.cs and compare the two absolute value methods. The short version contains a real edge case.

```csharp
[Ensures("result >= 0")]
public static int BrokenAbs(int x) => x < 0 ? unchecked(-x) : x;
```

The only counterexample is x = -2147483648. Its positive magnitude does not fit in an Int32. Unchecked negation produces the same negative value. Adding the following precondition excludes that input.

```csharp
[Requires("x != int.MinValue")]
```

This changes the API's obligations. Callers must establish the condition. If all inputs must be supported, choose a different API, such as a wider return type. WideSum in Typed.cs illustrates widening before arithmetic. After editing a sample, rebuild and rerun the verifier. The regression suite assumes the original sample contracts.

For your own project, add a reference to Contracts/Contracts.csproj, import MiniRattle, annotate a method and pass your rebuilt DLL to the CLI. The attributes only store metadata. They impose no runtime checks. Projects using these attributes must target a compatible .NET framework.

## Contract semantics

- Parameters name entry values, including after assignment to a parameter. The reserved name `result` is available only in postconditions. Use simple ASCII identifiers.
- Multiple Requires clauses are conjoined, as are multiple Ensures clauses. At least one Ensures is required. Unannotated methods are skipped.
- Expressions support parentheses, integer comparisons `== != < <= > >=`, Boolean `true false ! && ||`, unary minus and integer `+ - *`. Decimal literals up to 18446744073709551615, int.MinValue and int.MaxValue are available. Operators have the usual C# precedence. The parser accepts no function calls or arbitrary C# expressions.
- Specification arithmetic is exact. Each operation widens signed bit vectors by enough bits for its result. CIL arithmetic uses 32 bits. For example, `result == a + b` detects a wrapped sum. Ordinary unchecked wrap alone does not violate a weaker contract such as `true`.
- A method must return normally for every input satisfying Requires. Checked integer conversions and signed or unsigned checked addition, subtraction and multiplication generate overflow obligations. Unsigned division checks for zero. Signed division checks both division by zero and int.MinValue divided by -1.

## How to read the result

| Status | Meaning |
| --- | --- |
| PROVED | Preconditions are satisfiable and Z3 found the disjunction of all modeled failures unsatisfiable. |
| FAILED | A concrete input violates a call precondition or an Ensures clause or triggers a modeled exception. The first reported failure is one witness, which can vary by solver version. |
| INVALID | A contract is malformed, missing a postcondition or has inconsistent preconditions. |
| UNKNOWN | An unproved inductive obligation, a potential violation after a summarized call, unsupported code, resource cap or inconclusive solver response. |

Exit codes are 0 when all selected methods are proved, 1 for counterexamples and 2 for invalid or unknown results, no matches or operational errors. Code 2 takes precedence in a mixed run. JSON outputs an array of method reports. Read Status before using any contract as a summary. Recheck the exact build after edits. A fatal tool error is written to stderr with exit code 2.

## Scope and trust

This prototype assumes ordinary, valid, compiler-generated CIL from trusted projects. It handles static, non-generic integer and Boolean methods, arguments and locals, constants, comparisons, selected bitwise operations and forward branches. The exact opcode list is in Verifier/Interpreter.cs. External, recursive or unverified calls, fields, arrays, unsupported loop shapes, switch instructions, exception handlers, heap effects and other unsupported instructions lead to UNKNOWN, even when a path may be infeasible. Compiler optimization can change the emitted opcodes.

The verifier reasons from method entry. It assumes type initialization succeeded and ignores external failures such as process termination. No proof covers callers, source-to-CIL translation, the CLR, JIT, machine code or the verifier itself. The implementation trusts Mono.Cecil, the symbolic interpreter, the contract parser and Z3. It produces solver verdicts without independently checked proof certificates. Use this as a learning tool.

For predictable resource use, each method has a 4096-step exploration cap, 512 obligations, a 5-second timeout per solver check and a 20-second solver process watchdog. Contracts have length, token count and arithmetic width limits. An interrupted solver process can cause a tool error. No incomplete verification counts as success.

## Source map

| File | Role |
| --- | --- |
| Contracts/Contracts.cs | Attribute definitions |
| Verifier/Verification.cs | Assembly discovery, contracts and reports |
| Verifier/Specification.cs | Typed expression parser and exact arithmetic |
| Verifier/Primitive.cs | Storage widths, signedness and decoding |
| Verifier/Interpreter.cs | CIL stack, locals, paths and exception conditions |
| Verifier/Formula.cs | SMT-LIB generation, Z3 protocol and model extraction |
| Verifier/Program.cs | CLI, JSON and process exit codes |
| Samples/Examples.cs | Four valid and three intentionally failing examples |
| Samples/Everyday.cs | Five broken methods paired with their fixes |
| Tests/Fixtures.cs and Tests/Program.cs | Regression cases and CLR replay |



