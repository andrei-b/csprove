# csprove

A C# contract verifier inspired by Rattle.

## VS Code

Install the [CSProve extension](vscode/README.md) from its VSIX, open this folder and try **CSProve: Find Counterexample** on BrokenShipping in [Everyday.cs](Samples/Everyday.cs#L9). Use the shield button to verify the whole project and click a finding in Problems to see its source.

### Verifying numeric loops

[BatchPricing.cs](VSCodeDemo/BatchPricing.cs) shows how to verify in-place price limits and an exact maximum deviation using loop invariants and quantifiers. Open [VSCodeDemo](VSCodeDemo/README.md) with extension 1.3.2 or build the verifier from source.

CSProve models the signed int and long overloads of Math.Min, Math.Max, Math.Abs and Math.Clamp. Collection proofs use int arithmetic. Math.Abs requires excluding the minimum signed value, and Math.Clamp requires ordered limits. Violations produce exception obligations.

## Runtime contracts (1.4 preview)

CSProve.Runtime is a standalone .NET 8 library. Explicit checks run in Debug and Release without Z3. After building and packing the solution, add the package from the local feed.

    dotnet add MyProject.csproj package CSProve.Runtime --version 1.4.0-preview.1 --source artifacts/packages

Use a wrapper to check inputs before calling a verified method and outputs after it returns.

    using CSProve.Runtime;

    static void Adjust(int[] prices, int floor, int cap)
    {
        RuntimeContract.Require(prices != null);
        RuntimeContract.Require(0 <= floor && floor <= cap);
        var old = RuntimeContract.Snapshot(prices);
        BatchPricing.ApplyLimits(prices, floor, cap);
        for (int i = 0; i < prices.Length; i++)
            RuntimeContract.Ensure(prices[i] == Math.Clamp(old[i], floor, cap));
    }

Call RuntimeContract.Invariant at object or loop boundaries and RuntimeContract.Assert for local checks. A false predicate throws ContractViolationException with Kind, Expression, Detail, MemberName, FilePath and LineNumber. The compiler supplies the predicate text and call site. Exceptions raised while evaluating a predicate propagate normally. Avoid putting secrets in check expressions or messages.

Save scalar values in locals before mutation. Snapshot copies a one-dimensional array of unmanaged values and takes linear time and space. Checks do not undo mutations.

Keep explicit runtime calls outside methods submitted to the static verifier. For automatic checks, instrument a separate copy after compilation.

### Automatic IL instrumentation

Reference CSProve.Runtime in the target application and import [CSProve.Runtime.targets](build/CSProve.Runtime.targets) as in [TicketDemo.csproj](VSCodeDemo/TicketDemo.csproj). From the repository root, build the tool and then the demo with instrumentation enabled.

    dotnet build Instrumentation/CSProve.Instrumentation.csproj -c Release
    dotnet build VSCodeDemo/TicketDemo.csproj -c Release -p:CSProveInstrument=true
    dotnet VSCodeDemo/bin/Release/net8.0/checked/TicketDemo.dll --checked

The checked copy runs the batch pricing contracts, then catches an automatically generated postcondition failure for Tickets.BrokenPrice(12). Verify the original DLL statically. The checked directory is separate and is refreshed only by an opted-in build. Set CSProveInstrumenterPath to override the tool DLL location. Use matching build configurations for both projects.

Alternatively install the local .NET tool after packing the solution. Put the output DLL in a separate directory alongside copies of the application's dependencies, runtime configuration and deps.json. The application must reference the matching CSProve.Runtime package so its dependency manifest includes the runtime.

    dotnet tool install CSProve.Instrumentation --version 1.4.0-preview.1 --add-source artifacts/packages --tool-path tools-local
    ./tools-local/csprove-instrument app/MyApp.dll checked/MyApp.dll

Generated checks cover Requires on entry, Ensures on every normal return, and class Invariant on entry and normal exit of public instance methods and on successful constructor return. Exceptions from the original method propagate. A failed exit check does not roll back changes. Matching portable PDBs supply source locations.

The first version supports int, long, bool, direct receiver fields, result, old expressions, one-dimensional int arrays, Length, subscripts, null comparisons, forall, exists, implies and ordinary contract arithmetic and comparisons. Arithmetic uses BigInteger. Quantifiers scan the entire half-open interval to detect undefined reads, even after finding a witness. Keep ranges practical. Array snapshots cost linear time and memory.

The tool targets unsigned single-module .NET 8 IL assemblies. Unsupported predicates and unsupported annotated method shapes such as async methods, generics, by-reference parameters and exception handlers cause CSP200. Loop markers, Modifies and Decreases remain static checks. The runtime does not enforce inherited invariants or instrument calls into other assemblies. Instrument only trusted builds.

## MiniRattle 1.3

See [the Windows demo, SQLite and MCP guide](Agent.md) for the new features.

A small C# experiment in verifying contracts on compiled .NET methods. Mono.Cecil reads the CIL from a DLL. The verifier symbolically follows branches and checks annotated loops by induction and asks Z3 whether any allowed input violates the contract or raises a modeled exception. It never invokes the target methods. The separate test program calls known fixtures to replay counterexamples.

## Install CSProve 1.3

Install the .NET 8 SDK and put the Z3 executable on PATH. Download the csprove-packages artifact from a successful [verification run](https://github.com/andrei-b/csprove/actions/workflows/verify.yml) and extract its NuGet packages into a directory named feed. Alternatively, generate the packages from a checkout with Python 3 and the following commands.

    dotnet build MiniRattle.sln -c Release
    python build/pack.py
    python Tests/test_packages.py

The local feed is then artifacts/packages. For a new consumer project, save this NuGet.Config beside its project file and replace ./feed with the package directory. If you have existing sources, merge the settings with your configuration. The mapping selects the local feed for CSProve packages.

    <configuration>
      <packageSources>
        <clear />
        <add key="csprove" value="./feed" />
        <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
      </packageSources>
      <packageSourceMapping>
        <packageSource key="csprove"><package pattern="CSProve.*" /></packageSource>
        <packageSource key="nuget.org"><package pattern="*" /></packageSource>
      </packageSourceMapping>
    </configuration>

Install the command in a dedicated directory and add the contract attributes and C# analyzer to the project. Replace MyProject with your project name.

    dotnet tool install CSProve.Tool --version 1.3.1 --tool-path ./tools-local --configfile NuGet.Config
    ./tools-local/csprove --version
    ./tools-local/csprove --help
    dotnet add MyProject.csproj package CSProve.Contracts --version 1.3.1
    dotnet build MyProject.csproj -c Release
    ./tools-local/csprove bin/Release/net8.0/MyProject.dll
    ./tools-local/csprove bin/Release/net8.0/MyProject.dll --json

For programmatic verification, add CSProve.Verification from the same feed. Keep NuGet.org enabled for Mono.Cecil 0.11.6 or provide that dependency in your offline feed.

    dotnet add MyProject.csproj package CSProve.Verification --version 1.3.1

## Search for a concrete counterexample

A failed loop induction step can describe a hypothetical state. Use --find to unroll the compiled method from entry without assuming the loop invariants. The search uses the modeled IL semantics and does not invoke target code. It leaves the original proof verdict and proof cache unchanged.

After building Release, try these intentional defects in [CounterexampleFixtures.cs](Tests/CounterexampleFixtures.cs).

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Tests/bin/Release/net8.0/Tests.dll --method TieBugs.LateMaximum --find --minimize
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Tests/bin/Release/net8.0/Tests.dll --method TieBugs.LateInsertion --find --bound 3 --json
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Tests/bin/Release/net8.0/Tests.dll --method TieBugs.LateMaximum --find --minimize --xunit

LateMaximum selects a later equal value. For [0, 0] the trace shows best changing from 0 to 1 and the method returning 1. Only 0 satisfies every postcondition.

Supply --replay with a single JSON argument containing the input names and values. For example, in Bash use the following command.

    csprove Tests.dll --method TieBugs.LateMaximum --find --replay '{"a":[9,9,9]}'

Add --minimize to look for smaller inputs that violate the same clause at the same IL instruction. The solver greedily prefers short arrays and values near zero. This does not guarantee a global minimum. Every reported witness is rechecked with all arguments fixed. Trace entries show loop headers followed by the return or exception. For actual execution, run generated tests only against code you trust.

--xunit prints C# source for accessible public methods. Add it to an xUnit project referencing the target assembly. A unique legal result produces Assert.Equal. Multiple legal results produce a weaker test excluding the observed bad return. A modeled exception produces a test that requires normal return. No test is emitted for an impossible result contract.

Search supports static int methods with up to eight int or read-only int[] parameters, at most eight elements per array and recognized annotated loops. --bound limits total loop body entries per path from 0 through 5, default 3. Calls, object state and unsupported IL remain outside the model. The normal exploration and solver limits apply. Array paths that exceed Int32 arithmetic range are excluded from concrete search.

| Search status | Exit | Meaning |
| --- | --- | --- |
| FOUND | 1 | Replayed violation, including when printing generated test source |
| NOT_FOUND | 0 | No failure found within these bounds. This cannot establish correctness. |
| OUT_OF_DOMAIN | 2 | Preconditions or input limits exclude the selection |
| INVALID or UNKNOWN | 2 | Malformed contract, unsupported operation or incomplete search |

## Solver integration and checked evidence (1.3.1)

The default backend starts z3 -in -smt2 for each method. The native backend calls libz3 through .NET interop and uses the same SMT-LIB encoding. Both check that the preconditions are satisfiable before checking for any violation. The native backend reuses a context per logic within one verification request and resets assertions and declarations between methods. Bounded counterexample minimization uses incremental push and pop scopes in its own subprocess.

Use the installed command below or substitute dotnet Verifier/bin/Release/net8.0/Verifier.dll. The examples assume the repository root and a Release build.

    csprove Advanced/bin/Release/net8.0/Advanced.dll --solver native --profile
    csprove Samples/bin/Release/net8.0/Samples.dll --method Examples.Abs --core
    csprove Samples/bin/Release/net8.0/Samples.dll --method Examples.Max --cross-check --export-smt2 max.smt2
    z3 max.smt2
    cvc5 --lang=smt2 max.smt2

- **--solver native** requires a matching native Z3 shared library on the system loader path. CSProve does not bundle this library. Use the process backend for isolation. A native solver crash can affect the host.
- **--profile** records the logic, backend, context reuse, number of solver checks, check time in milliseconds and model requests for the final encoding of each method. Timings exclude program translation, startup, model extraction and evidence generation.
- **--cross-check** requires cvc5 on PATH. It sends both the domain and violation queries to cvc5 as well as Z3. Inconclusive answers, errors and disagreements cannot produce successful verification. Models come from Z3. This compares satisfiability, not individual assignments.
- **--export-smt2 FILE** saves the combined violation query for one method. Add --obligation N to select its one-based obligation. Files are created without overwriting existing evidence. The exported query omits solver-specific timeout settings, so configure resource limits when replaying it. SAT means that the selected violation is feasible in the encoding. UNSAT for a single obligation does not prove the entire method.
- **--core** runs the selected query again with named assertions using the Z3 executable. UnsatCore identifies a sufficient, potentially nonminimal subset of requirements, obligation definitions and symbolic equations. It is available only for unsatisfiable queries.
- These options apply to ordinary verification. Inference, repair and bounded search retain the default solver. Use --json to capture structured results. The solver profile is also available from the typed API via method.Evidence.SolverProfile.

    var options = new CSProve.SolverOptions(CSProve.SolverBackend.Native, CrossCheck: true, Profile: true);
    var result = CSProve.ContractVerifier.Verify("Samples.dll", "Examples.Max", options);

### Independently check a proof

The optional certificate pipeline uses cvc5 to produce a CPC proof and Ethos to check it. Tested with Z3 4.12.2, cvc5 1.5.0 and Ethos 0.3.0. Install trusted cvc5 and ethos executables on PATH and keep the full proofs/eo directory from the matching cvc5 source release. Supply its cpc/Cpc.eo signature using --signature or CSPROVE_CPC_SIGNATURE.

    csprove Samples/bin/Release/net8.0/Samples.dll --method Examples.Max --certificate max-proof --signature tools/eo/cpc/Cpc.eo
    ethos --include=tools/eo/cpc/Cpc.eo --reference=max-proof/query.smt2 --require-proof-of-false max-proof/proof.cpc

Use a new directory. CSProve requires a PROVED method, disables trusted proof steps in the cvc5 printer and requires Ethos to derive false against the original query. Only an accepted proof produces a directory. Proof generation can fail on unsupported theories, large output or a timeout. The certificate covers the specified SMT query only. It does not certify the CIL translation, precondition satisfiability, or proofs of dependencies. Use --cross-check to also check satisfiability of the domain with cvc5.

Run python Tests/test_solvers.py for the default tests. Add --native --cross-check --signature tools/eo/cpc/Cpc.eo to exercise the optional tools and rejection of mismatched evidence.

## .NET verification API

Use the package or reference Verification/CSProve.Verification.csproj from a .NET 8 project and install Z3 on PATH. The public entry point checks compiled IL without executing target methods. It always starts a fresh verification.

    using CSProve;

    var run = ContractVerifier.Verify("Samples.dll", "Everyday.BrokenShipping");
    foreach (var method in run.Methods)
    {
        Console.WriteLine($"{method.Verdict} {method.Signature} {method.Detail}");
        if (method.Verdict == Verdict.Failed)
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(method.Evidence.Values));
    }
    return run.ExitCode;

Omit the second argument to scan all annotated methods. A qualified name can match multiple overloads. Use the full signature returned by MethodResult.Signature to select one. MethodResult exposes the obligations and optional source location. Evidence contains the detailed report including entry state, loop witnesses and bounds. An Unknown result can include a hypothetical loop state.

Succeeded requires at least one match and every verdict to be Proved. ExitCode is 1 for failed proofs and 2 for an empty selection, invalid contract or unknown outcome. Code 2 takes precedence over 1. File loading and solver launch errors propagate as exceptions.

## Visual Studio and continuous verification

Open MiniRattle.sln in Visual Studio 2022 17.8 or later with the .NET 8 SDK. Build the solution once. Samples imports [CSProve.targets](build/CSProve.targets), which adds a Roslyn analyzer to the project. Try changing a parameter name inside an Ensures string and check the Error List. Undo the edit after trying it.

The analyzer runs during editing and compilation. It checks attribute strings without invoking Z3. It catches common mistakes, including empty expressions, mismatched brackets, unknown names and missing postconditions on static scalar methods. The compiled verifier handles full expression semantics, loop markers, field access, call dependencies and proofs.

To run proofs on build, put z3 and dotnet on PATH before launching Visual Studio. Build Verifier in the same configuration first. From the repository root, try these two builds.

    dotnet build Samples/Samples.csproj -c Release -p:CSProveVerifyOnBuild=true -p:CSProveMethod=Examples.Clamp
    dotnet build Samples/Samples.csproj -c Release -p:CSProveVerifyOnBuild=true -p:CSProveMethod=Everyday.BrokenShipping

The first succeeds. The second reports CSP101 with subtotal 5000. Omit CSProveMethod to require every annotated method to prove. This is opt-in because Samples contains 15 intentional failures. To enable it in another .NET 8 project, reference Contracts, adjust the relative paths below and add the following inside Project. Use CSProveVerifierPath to select a separately built Verifier.dll if needed.

    <ItemGroup>
      <ProjectReference Include="../Contracts/Contracts.csproj" />
    </ItemGroup>
    <PropertyGroup>
      <CSProveVerifyOnBuild>true</CSProveVerifyOnBuild>
    </PropertyGroup>
    <Import Project="../build/CSProve.targets" />

| Code | Meaning |
| --- | --- |
| CSP001 | Malformed contract tokens, delimiters or size |
| CSP002 | Unknown name in a contract |
| CSP003 | Missing Ensures |
| CSP100 | Tool error or no matching methods |
| CSP101 | Failed proof with available witness data |
| CSP102 | Invalid contract |
| CSP103 | Inconclusive or unsupported verification |

CSP001 through CSP003 are warnings configurable in .editorconfig. CSP100 through CSP103 fail proof builds. The CLI accepts --msbuild with an optional --method filter. With matching symbols, diagnostics point to the nearest visible sequence point at or before the failing IL instruction, or the first visible point when the offset is unavailable. Without symbols they identify the assembly. Optimized code can map several checks to one line.

[GitHub Actions](.github/workflows/verify.yml) runs on pushes, pull requests and manual dispatch. It uses .NET 8 and Z3, checks expected verdicts in Debug and Release, exercises CLI exit codes and runs the compiler, MCP and repair tests. To reproduce locally on Linux, run these from the repository root with Python 3, .NET 8 and Z3 installed.

    bash check.sh
    python3 Tests/test_build.py
    python3 Tests/test_agent.py
    python3 Tests/test_repair.py

## Recursive contracts and termination

On Windows, run Recursion.cmd after building Release to see seven proofs and three intentional failures.

Use a method-level Decreases attribute for recursion. Contract.Decreases inside a loop still controls that loop independently. The following example proves the result for every admissible n without unrolling recursive calls.

    using MiniRattle;

    public static class Example
    {
        [Requires("n >= 0")]
        [Decreases("n")]
        [Ensures("result == n")]
        public static int Count(int n) => n == 0 ? 0 : 1 + Count(n - 1);
    }

The verifier checks that the entry measure is defined and nonnegative. At a recursive call it checks the callee's preconditions and proves that the new measure is defined, nonnegative and strictly smaller than the original entry measure. Only then can it use the callee's postconditions as an induction hypothesis. Base paths have to establish the same postconditions directly. A failed decrease check refutes the proposed termination argument. The method might still terminate under a different measure.

[Recursion.cs](Advanced/Recursion.cs) includes seven examples.

| Methods | Induction argument |
| --- | --- |
| Factorial | n decreases to zero. The domain ends at 12 to fit Int32. |
| PrefixMaximum | Remove the last element from a nonempty prefix and compare it with the smaller maximum. |
| FindFirst | Advance start, decreasing the length of the unsearched suffix. |
| RangeMaximum | Split a nonempty interval at its midpoint and prove that both child intervals are shorter. |
| SplitCount | Check two recursive calls with different argument expressions. |
| FloorHalf and CeilHalf | Use simultaneous induction on the two mutually recursive definitions. |

Selecting one method still checks its whole recursive group. A failure anywhere in the group blocks successful verdicts and proof reuse for the group. JSON reports include Decreases, RecursiveGroup, Dependencies and the numbered Obligations. A violation depending on a hypothetical recursive result is UNKNOWN. A concrete bad base case or nondecreasing call can be FAILED.

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Advanced/bin/Release/net8.0/Advanced.dll --method Recursion.RangeMaximum --json
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Advanced/bin/Release/net8.0/Advanced.dll --method Recursion.FloorHalf
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Tests/bin/Release/net8.0/Tests.dll --method RecursionBugs.Stuck

The last command intentionally fails. See [RecursionFixtures.cs](Tests/RecursionFixtures.cs) for circular hypotheses, invalid ranks, bad base cases and incomplete groups.

**Scope.** Direct recursion supports pure static methods returning int with int and read-only int[] arguments. Mutual recursion supports same-module static int methods with scalar int arguments and declared scalar contracts. One integer measure per method is required. Structural induction covers array prefixes, suffixes and intervals. Linked heap structures, recursive mutation, lexicographic ranks and recursive bounded replay are outside this model. Mathematical termination assumes sufficient stack space. It does not certify CLR stack capacity.

## Mutable arrays and collections

[Collections.cs](Advanced/Collections.cs) has eleven worked examples. Each method accepts ordinary .NET inputs. The verifier tracks collection contents across branch paths and checks every modeled access for null, bounds, emptiness or missing keys.

    [Requires("items != null && items.Count > 0")]
    [Modifies("items")]
    [Ensures("result == old(items[0]) && items.Count == old(items.Count) - 1")]
    [Ensures("forall(j, 0, items.Count, items[j] == old(items[j + 1]))")]
    public static int RemoveFirst(List<int> items)
    {
        int first = items[0];
        items.RemoveAt(0);
        return first;
    }

Modifies names a writable parameter. A write without permission is a contract violation even if the original contents are restored. An unknown parameter in the frame makes the contract invalid. A postcondition refers to the current contents and the original scalar arguments. Use old(...) for entry values. Quantified indices remain in scope inside old(...).

| Parameter type | Modeled C# operations | Contract expressions |
| --- | --- | --- |
| int[] | Length, element read and assignment | a.Length, a[i] |
| List&lt;int&gt; | Count, indexer read and assignment, Add, RemoveAt | items.Count, items[i] |
| Stack&lt;int&gt; | Count, Push, Pop, Peek | stack.Count, stack[0] for the top |
| Queue&lt;int&gt; | Count, Enqueue, Dequeue, Peek | queue.Count, queue[0] for the front |
| Dictionary&lt;int,int&gt; | ContainsKey, indexer read and assignment, Add, Remove | contains(map, key), map[key] |

Invariants can relate the current contents to entry values. At an induction head the verifier considers arbitrary contents of the writable collection consistent with the invariant. An array keeps its original length. See Fill for a quantified prefix invariant and DrainQueue for a decreasing Count.

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Advanced/bin/Release/net8.0/Advanced.dll --method Collections.Fill
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Tests/bin/Release/net8.0/Tests.dll --method CollectionBugs.LostValue --json

The second command intentionally fails. Compare Inputs with CollectionsAtCheck to see the faulty swap overwrite both elements. Bounds uses the length at the offending operation. Dictionary witnesses sample the integer arguments and zero. Null denotes an absent key. Unsampled keys are unspecified.

**Scope of the model.** Use static methods returning int or void with int parameters, the supported collection types and int or bool locals. A writable method may have only one collection parameter. Multiple collection parameters with a write frame yield UNKNOWN to avoid unsound assumptions about aliasing. Collections are modeled sequentially with ordinary .NET semantics, default integer dictionary equality and sufficient storage. Custom comparers, dictionary cardinality, allocation failures, collection reassignment, nested collections, arbitrary calls and mixing object fields with collection mutation are outside this model. The bounded --find mode remains limited to scalar and read-only array examples. Use ordinary verification for collection effects.

## Advanced examples

The [Advanced project](Advanced) is a proof suite in which every annotated method must pass. Both build scripts verify it and run its independent runtime checks in Debug and Release.

- [LowerBound](Advanced/Partitions.cs) partitions a sorted array into values strictly below the key and values at least as large. The returned insertion point handles duplicates, missing keys and empty arrays.
- [FirstMaximum](Advanced/Partitions.cs) returns the earliest maximum in a nonempty array. A strict inequality for all earlier elements rules out returning a later tie.
- [TryTransfer](Advanced/Account.cs) transfers a positive amount between distinct non-null accounts. The contracts require exact balance changes on success, unchanged balances on rejection, nonnegative balances and conservation of the total. The method rejects insufficient funds and destination overflow. This model assumes sequential execution.

After building the solution, inspect the individual proofs and run the [boundary checks](Advanced/Program.cs).

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Advanced/bin/Release/net8.0/Advanced.dll
    dotnet Advanced/bin/Release/net8.0/Advanced.dll

## Bug detection and repair

Build with MiniRattle.cmd --build and run Repair.cmd on Windows. The demo previews four fixes and shows two rejection cases. It leaves the intentionally broken examples intact. On other platforms, build the Release configuration and use the verifier directly.

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --sources Samples --method Everyday.BrokenShipping --diagnose
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --sources Samples --method Everyday.BrokenShipping --repair
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --sources Samples --method Examples.BrokenAbs --repair --replacement "0" --json

The shipping example charges 500 cents for an order of exactly 5000 cents. Z3 identifies that input. The local generator tries replacing the strict threshold comparison with an inclusive one. The verifier checks the compiled replacement against the original requirements and checks that every previously correct input retains its result. Returning zero for BrokenAbs satisfies its weak nonnegative postcondition, but fails the second check.

| Result | Meaning |
| --- | --- |
| DIAGNOSED | A fresh verification found a concrete failure and matched its source. |
| VERIFIED | A replacement passed both checks in a preview build. No file changed. |
| NO_VERIFIED_REPAIR | No tested candidate passed. This does not prove that repair is impossible. |
| NOT_APPLICABLE or UNSUPPORTED | No concrete failure or outside the supported repair subset. |
| APPLIED | Explicit local application succeeded. Rebuild before further verification. |

Inspect Trials for a rejected expression, compiler diagnostic, remaining failure or regression witness. The CLI returns 0 for a successful diagnosis, verified preview or applied change, 1 for an exhausted search and 2 for other cases.

### Applying a reviewed expression

Only the local verifier CLI can apply a change. On your own project, run the preview with --repair --replacement "expression" and add --apply to the same command after review. The verifier repeats the checks, verifies the source checksum, changes only the expression and leaves a uniquely named .bak file beside the source. It never writes to the DLL. Rebuild the actual project and run the complete verification and test suites. Keep sample methods unchanged if you want to run the regression tests that expect them to fail.

### Scope of the repair proof

The initial repair model covers failing, static, expression-bodied scalar methods without calls or loops. Use a matching portable PDB with SHA-256 checksums, UTF-8 source, and the directory containing the source file. The automatic search tries up to twelve local edits, including threshold, negation, widening, rounding, saturation and endpoint fixes. Submitted replacements must be single scalar expressions over parameters. No calls, assignments, directives or additional declarations are accepted.

Roslyn from the .NET SDK compiles the containing file in memory using C# 12 Release defaults, framework references, the target DLL, MiniRattle.Contracts.dll and the optional referenced CSProve.Verification.dll. The tool does not run the proposed code, project build scripts, analyzers or generators. Project-specific settings such as overflow defaults, additional references or generated source can affect a real build. A preview proves properties of the proposed method in that compilation. It does not certify the full project. Review behavior on previously failing inputs, especially when a weak contract permits multiple fixes.

Run python Tests/test_repair.py after building Release to test eight repairs, rejected edits, backup integrity, stale source detection and an isolated rebuild. See [the agent guide](Agent.md) for using an external AI agent to propose replacements.

## Automatic contract inference

Run MiniRattle.cmd --build and open Inference.cmd on Windows. The demo examines [seven unannotated methods](Samples/Discovery.cs) and a robot method with a handwritten contract. For a single method, use the following commands from the project root.

    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --method Discovery.Clamp --infer
    dotnet Verifier/bin/Release/net8.0/Verifier.dll Samples/bin/Release/net8.0/Samples.dll --method Discovery.Larger --candidate "result >= a" --json

The local generator reads signatures, instructions and accessed fields. It proposes comparisons, input selection, Boolean relations, integer arithmetic, array properties and changes to fields. It also lifts simple straight-line Int32 expressions from CIL. It never executes the target assembly or sends source to a model.

For example, Discovery.Clamp can return a value outside the proposed interval when lo is greater than hi. CSProve first reports the failing unrestricted property. A separate proof establishes a conditional property that could be written as follows if the domain restriction matches the intended API.

~~~csharp
[Requires("lo <= hi")]
[Ensures("lo <= result && result <= hi")]
~~~

Each hypothesis is verified independently. Declared preconditions, class invariants, write restrictions, safety checks and loop obligations still apply. The target's own declared postconditions are checked separately and never used as assumptions. Only an unannotated target can receive a proposed additional precondition. Treat AdditionalRequires as part of that specific result. The generator does not guarantee that its condition is necessary or minimal.

The text summary highlights proofs and guard comparisons. Add --json for all outcomes and witnesses. The generator considers up to 24 different properties per method and one guarded retry per property. Use a full Cecil signature for an overloaded method. The --infer exit code 0 means the discovery run completed. The --candidate exit codes are 0 for PROVED, 1 for FAILED and 2 for INVALID, UNKNOWN or a tool error.

A proved property describes modeled behavior. It may still be weaker than the intended requirement. Review it before adding attributes by hand. Inference does not edit source, replace manual checks, introduce trusted callee summaries, infer loop invariants or authorize additional writes. See [the agent guide](Agent.md) for SQLite and MCP use.

## Objects and state

On Windows run MiniRattle.cmd --build and then Objects.cmd. [Objects.cs](Samples/Objects.cs) demonstrates robot energy use, charging, movement, station ownership and energy transfer. [ObjectTests.cs](Tests/ObjectTests.cs) contains negative tests and aliasing examples.

~~~csharp
[Invariant("0 <= Battery && Battery <= 100")]
public sealed class BatteryPack
{
    public int Battery;

    [Requires("amount > 0 && Battery >= amount")]
    [Modifies("Battery")]
    [Ensures("Battery == old(Battery) - amount")]
    public void Consume(int amount) => Battery -= amount;
}
~~~

### What a proof covers

- A class with Invariant attributes opts its instance constructors and public instance methods into checking. Requires, Ensures or Modifies also select individual methods. A constructor starts with zeroed fields and a fresh receiver. It must establish its class invariants. Unless explicitly restricted, it may initialize any receiver field.
- Ordinary methods assume the invariants of the receiver and each non-null class argument at entry. They must restore them on every normal return. A temporary violation inside a method is allowed. Null field accesses and modeled exceptions are checked separately.
- Modifies lists fields that may be written. Omission gives an ordinary method an empty write set. A write is checked even when it stores the same value or is undone later. Use a bare receiver field, this.Field or parameter.Field. Parameter names take precedence over bare receiver fields.
- In postconditions, old(expression) reads entry values. Method arguments retain their entry meaning. The result name is available only for non-void returns. Boolean implies is right associative and has lower precedence than OR.
- Object arguments may alias each other or the receiver. The checker updates all aliases together. Modifies authorizes an object and field by identity. If the two parameters of Fleet.Transfer referred to the same robot, the promised battery changes would conflict. Its precondition excludes that case.
- A failure report includes State.Entry and State.AtCheck. Equal identity numbers denote the same object within the witness. Zero denotes null for reference fields, arguments and results. The snapshot for an unauthorized write shows the state immediately before the attempted store.

### Scope

The model covers simple, non-generic classes defined in the checked module with System.Object as their direct base. Use integer, Boolean and same-module reference fields. Direct field access through the receiver, arguments and their local aliases is supported. Reference fields can be compared, assigned and returned. Nested dereferences, new object instructions inside methods, object method calls except the base Object constructor, static fields, explicit layout, property calls and combinations with loops or arrays remain unsupported. The symbolic heap is limited to 128 field slots.

A method proof is conditional on valid entry states. Check constructor and method reports together. External field writes, unverified callers, concurrency and arbitrary subclasses are outside the model. The attributes do not enforce invariants at runtime.

## Five algorithm proofs

Build with MiniRattle.cmd --build on Windows and run Algorithms.cmd. On Linux or macOS run bash check.sh. The Windows demo also checks four deliberately faulty methods from [the test fixtures](Tests/Fixtures.cs).

| Method | Verified property | Input domain |
| --- | --- | --- |
| [Loops.Sum](Samples/Loops.cs) | Twice the sum equals n times its successor | 0 through 10,000 |
| [Algorithms.Factorial](Samples/Algorithms.cs) | Exact factorial, including 0! = 1 | 0 through 12, the Int32 domain |
| Algorithms.LinearSearch | First matching index or -1 exactly when absent | Non-null array, any order |
| Algorithms.BinarySearch | A matching index or -1 exactly when absent | Non-null array in nondecreasing order |
| Algorithms.Maximum | Upper bound attained by an actual element | Non-null, nonempty array |

The searches accept empty arrays and duplicates. Binary search uses the half-open interval [lo, hi) and computes the midpoint from the difference to avoid overflow. The sortedness requirement compares all ordered pairs. Both searches and the maximum use symbolic lengths.

### Array contracts

    [Requires("a != null && a.Length > 0")]
    [Ensures("forall(j, 0, a.Length, result >= a[j])")]
    [Ensures("exists(j, 0, a.Length, result == a[j])")]

The second postcondition rules out returning a large sentinel absent from the input. Both quantifiers use a fresh integer variable, an inclusive lower bound and an exclusive upper bound. An empty range makes forall true and exists false. Nested quantifiers are supported. Each predicate must be Boolean and its accesses must be defined throughout the range. Logical AND and OR guard the right operand using short-circuit evaluation. Undefined contract reads make the clause unsatisfied.

One-dimensional int[] arguments support reads and writes with null and bounds checks. Collection methods use mathematical integer arithmetic with explicit Int32 range obligations. Array allocation and unsupported conversions return UNKNOWN. Division by constant 2 is supported for midpoint calculations. The specification operator factorial(x) is a finite exact definition for 0 through 12, independent of the loop under test. An unproved arithmetic range check or an inconclusive solver response gives UNKNOWN.

Use the [agent guide](Agent.md) to inspect a basic-block graph, replay a single obligation or read an array counterexample.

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

The verifier supports sequential single-entry loops compiled with a jump to the guard and one conditional back edge to the body. Nested loops, multiple back edges, missing annotations and unsupported layouts return UNKNOWN. A malformed annotation can return INVALID. Keep both assembly and symbols trusted. For nonlinear Int32 invariants the verifier first tries mathematical integers with separate range checks for arithmetic. When that proof is inconclusive, it retries with bit vectors. Solver limits still apply.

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

Floating-point values, decimal, native-sized integers, enums, strings and multidimensional arrays remain unsupported. Some integer opcodes, including shifts and remainder, also return UNKNOWN.

## Run it

Install the .NET 8 SDK and a Z3 command-line executable on PATH. On Ubuntu with the .NET 8 SDK already installed, try `sudo apt install z3`. An alternative in a Python virtual environment is `pip install z3-solver==4.12.2.0`. Run `z3 --version` to check availability. The first restore downloads Mono.Cecil 0.11.6, Microsoft.CodeAnalysis.CSharp 4.8.0 and their dependencies from NuGet.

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
- Expressions support parentheses, integer comparisons `== != < <= > >=`, Boolean `true false ! && ||`, unary minus and integer `+ - *`. Decimal literals up to 18446744073709551615, int.MinValue and int.MaxValue are available. Operators have the usual C# precedence. Contracts cannot invoke arbitrary C# code.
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

This prototype assumes ordinary, valid, compiler-generated CIL from trusted projects. It handles static, non-generic integer and Boolean methods, arguments and locals, constants, comparisons, selected bitwise operations and forward branches. The exact opcode list is in Verifier/Interpreter.cs. Unmodeled external calls, unsupported recursion or unverified calls, static fields, unsupported collection operations, unsupported loop shapes, switch instructions, exception handlers, unsupported heap effects and other unsupported instructions lead to UNKNOWN, even when a path may be infeasible. Compiler optimization can change the emitted opcodes.

The verifier reasons from method entry. It assumes type initialization succeeded and ignores external failures such as process termination. No proof covers callers, source-to-CIL translation, the CLR, JIT, machine code or the verifier itself. The implementation trusts Mono.Cecil, the symbolic interpreter, the contract parser and Z3. Independent checking of a selected violation query is available through --certificate. Use this as a learning tool.

For predictable resource use, each method has a 4096-step exploration cap, 512 obligations, a 10-second timeout per solver check and a 20-second session watchdog (a cooperative interrupt for native Z3). Contracts have length, token count and arithmetic width limits. An interrupted solver process can cause a tool error. No incomplete verification counts as success.

## Source map

| File | Role |
| --- | --- |
| Contracts/Contracts.cs | Attribute definitions |
| Verifier/Verification.cs | Assembly discovery, contracts and reports |
| Verifier/Specification.cs | Typed expression parser and exact arithmetic |
| Verifier/Repair.cs | Source matching, expression repair, compilation and behavior preservation |
| Verifier/ContractInference.cs | Generate and independently verify proposed contracts |
| Verifier/SymbolicHeap.cs | Reference identities, field updates, write permissions and state witnesses |
| Verifier/ControlFlowGraph.cs | Basic blocks, edges and annotated loops |
| Verifier/Quantifiers.cs | Array terms, definedness, quantifiers and factorial |
| Verifier/Primitive.cs | Storage widths, signedness and decoding |
| Verifier/Interpreter.cs | CIL stack, locals, paths and exception conditions |
| Verifier/Formula.cs | SMT-LIB generation and witness extraction |
| Verifier/Solvers.cs and NativeZ3.cs | Solver sessions, profiling, incremental queries and cross-checks |
| Verifier/SolverEvidence.cs | SMT exports, unsat cores and independently checked CPC proofs |
| Verifier/Program.cs | CLI, JSON and process exit codes |
| Samples/Examples.cs | Four valid and three intentionally failing examples |
| Samples/Everyday.cs | Five broken methods paired with their fixes |
| Tests/Fixtures.cs and Tests/Program.cs | Regression cases and CLR replay |



