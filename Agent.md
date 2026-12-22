# MiniRattle 1.3 on Windows

## Recursive proofs

After a Release build, inspect the two-method induction proof with these commands.

    .\Agent.cmd verify_method Recursion.FloorHalf --assembly Advanced\bin\Release\net8.0\Advanced.dll
    .\Agent.cmd get_invariants Recursion.FloorHalf --assembly Advanced\bin\Release\net8.0\Advanced.dll
    .\Agent.cmd get_dependencies Recursion.FloorHalf --assembly Advanced\bin\Release\net8.0\Advanced.dll
    .\Agent.cmd get_obligations Recursion.FloorHalf --assembly Advanced\bin\Release\net8.0\Advanced.dll

Decreases is the method's entry measure. RecursiveGroup lists the full signatures checked together. Dependencies lists direct calls including self calls. Use get_obligation with the one-based index of a strict decrease check to inspect the SMT query. A single discharged obligation does not establish a group proof. Check the overall status.

## Collection contracts

Run the following commands after a Release build to inspect a faulty swap.

    .\Agent.cmd verify_method CollectionBugs.LostValue --assembly Tests\bin\Release\net8.0\Tests.dll
    .\Agent.cmd get_effects CollectionBugs.LostValue --assembly Tests\bin\Release\net8.0\Tests.dll
    .\Agent.cmd get_counterexample CollectionBugs.LostValue --assembly Tests\bin\Release\net8.0\Tests.dll

Modifies lists the writable parameter. Compare Inputs with CollectionsAtCheck to see the changed elements. Sequence prefixes follow enumeration order. Dictionary SampledKeys covers scalar input keys and zero. A null value means absent and Truncated indicates that other keys are unspecified. Reports with LoopHead can refer to an induction state that is unreachable from the displayed inputs.

## Bounded counterexample tools

The six tools below work directly on the configured assembly. Each accepts method and an optional bound from 0 through 5, default 3. Pass inputs as a JSON object of named integers, arrays or null to select a concrete case. For repeatable results, pass the Inputs object from a previous response.

| MCP tool | Purpose |
| --- | --- |
| find_counterexample | Search from entry for a return or exception that violates a contract |
| minimize_counterexample | Prefer shorter arrays and small values while preserving the original failure |
| replay_counterexample | Recheck a specific case in the symbolic model. Requires inputs. |
| get_execution_trace | Inspect Trace for successive loop headers and the final event |
| explain_failure | Read Explanation, including the unique expected return when known |
| generate_regression_test | Retrieve RegressionTest as xUnit source without writing files |

For example, call find_counterexample with {"method":"Everyday.BrokenShipping"} and replay_counterexample with {"method":"Everyday.BrokenShipping","inputs":{"subtotal":5000}}. For loop examples configure --assembly Tests/bin/Release/net8.0/Tests.dll and use TieBugs.LateMaximum. NOT_FOUND only covers the bounded model. See README.md for search limits and exit codes.

Double-click Calls.cmd. Max3 calls Max twice. BrokenMagnitude omits the check that excludes the smallest signed integer before calling Abs. Compare it with Magnitude in Samples/Calls.cs.

## Local workflow

From PowerShell in this folder, run the following commands after changing source.

    .\MiniRattle.cmd --build
    .\Agent.cmd verify_changes
    .\Agent.cmd get_invariants Loops.Sum
    .\Agent.cmd get_obligations Loops.Sum
    .\Agent.cmd get_contract Typed.CanMove
    .\Agent.cmd get_counterexample Typed.BrokenCounter
    .\Agent.cmd get_contract Calls.Max3
    .\Agent.cmd get_dependencies Calls.Max3
    .\Agent.cmd get_counterexample Calls.BrokenMagnitude
    .\Agent.cmd verify_method Calls.Max3

The last command checks the method and dependencies from scratch. Use the full Signature from a report to select one overload. Pass --assembly "C:\project\My.dll" to select another compiled assembly. The agent reports outcomes as JSON. Use MiniRattle.cmd with the DLL path for CI exit codes.

## MCP

Install Python 3.10+ and build the Release configuration first. Copy qwen-mcp.example.json to qwen-mcp.json and enter the absolute paths to Python and agent.py. The local qwen-mcp.json contains the local mcpServers entry for a stdio client. Merge the minirattle entry into the client's existing mcpServers object. Keep other servers intact. Update the absolute paths if moving the folder. To select another DLL, append "--assembly" and its absolute path as two more args. The client cannot change that path through a tool call.

Run verify_changes without arguments after compiling. The other tools in the local workflow above take a single string argument named method. Read Status before using any summary. get_dependencies lists direct targets encountered before verification stopped. A filtered check stores only the requested reports. Run a full scan to index all callees. Tests/test_agent.py starts a local stdio client with a separate in-memory database and does not require qwen-mcp.json.

## AI-assisted repair

    .\Agent.cmd diagnose_method Everyday.BrokenShipping
    .\Agent.cmd suggest_repair Everyday.BrokenShipping
    .\Agent.cmd check_repair Everyday.BrokenShipping --expression "subtotal < 5000 ? 500 : 0"
    .\Agent.cmd check_repair Examples.BrokenAbs --expression "0"

The same three tools are available over MCP. The default assembly uses the Samples source folder. For another assembly, configure --assembly and --sources on the server command line. Supply the directory containing the source file. The MCP client cannot choose paths or request an edit.

1. Call diagnose_method with a method name or unique signature. Inspect Original, the contract, failure details, witness, expression, line and source hash. The response includes source text, so connect only clients trusted to see that project.
2. Call suggest_repair to try local rules or have the agent propose an expression. Submit one proposal at a time to check_repair using method and expression. The expression limit is 512 characters.
3. Check Status and Trials. A REGRESSION trial gives a witness where a previously correct result would change. Do not weaken the requirements to make the counterexample disappear.
4. Present a VERIFIED replacement for human review. See README.md for the explicit local application command and rebuild requirements.

Repair tools always start with a fresh verification. They never update the source, trusted cache or verification records. The local generator is deterministic and does not contact a model provider. An external agent can use counterexamples to revise a rejected expression.

## Discover and test contracts

    .\Agent.cmd infer_contract Discovery.Clamp
    .\Agent.cmd get_inferred Discovery.Clamp
    .\Agent.cmd check_candidate Discovery.Larger --ensures "result == a"

The infer_contract MCP tool accepts a method name or unique signature. It generates proposals and runs the verifier. get_inferred retrieves the last generated report for that assembly, symbols and engine. check_candidate accepts method and ensures strings, so an external agent can test a proposed property without modifying the project. Each submitted postcondition is limited to 2048 characters.

Read DeclaredStatus first. UNANNOTATED means the method has no separate verification report. The Candidates array includes individual outcomes. For each PROVED result, retain Requires, ClassInvariants, Modifies and any AdditionalRequires when describing its scope. A FAILED candidate can include an input witness. UNKNOWN and INVALID are never proofs.

Both generated and submitted reports are stored in the separate inference table. They cannot overwrite verification records, seed the proof cache, or change get_contract and verify_changes. Rebuild after manually adding a reviewed property to source.

## Inspect object state

    .\Agent.cmd verify_changes
    .\Agent.cmd get_contract Station.Reserve
    .\Agent.cmd get_effects Robot.ConsumeEnergy
    .\Agent.cmd get_invariants Station.Reserve
    .\Agent.cmd verify_method Meter.AliasBug --assembly Tests\bin\Release\net8.0\Tests.dll
    .\Agent.cmd get_counterexample Meter.AliasBug --assembly Tests\bin\Release\net8.0\Tests.dll

The get_effects tool accepts a method name or signature. It returns the normalized Modifies permissions, class invariants grouped by receiver or argument, proof obligations and status. Permissions describe allowed writes. The SQLite effects view exposes the same permissions and invariant declarations. The get_invariants tool now returns both class and loop rules.

For an object counterexample, compare State.Entry with State.AtCheck. In Meter.AliasBug the receiver and other have equal identities, so storing through other also changes the receiver. For an unauthorized write the check precedes the store. Read WitnessId to select the corresponding solver query.

## Inspect an algorithm

    .\Agent.cmd verify_changes
    .\Agent.cmd get_control_flow Algorithms.BinarySearch
    .\Agent.cmd get_obligations Algorithms.Maximum
    .\Agent.cmd get_obligation Algorithms.Maximum --id 1
    .\Agent.cmd list_counterexamples
    .\Agent.cmd verify_method ArrayTests.PastEnd --assembly Tests\bin\Release\net8.0\Tests.dll
    .\Agent.cmd get_counterexample ArrayTests.PastEnd --assembly Tests\bin\Release\net8.0\Tests.dll

The corresponding MCP tools accept the same names. get_control_flow returns basic blocks with inclusive instruction offsets and successor offsets. get_obligations preserves execution order. Count from 1 to select a check. get_obligation accepts a method name or unique signature and an integer id. It regenerates and solves that failure query, returning its SMT-LIB text, description, solver result and method status. A single unsat check excludes that particular failure under the assumptions. Always consult the overall method status. A sat result in an inductive proof may describe an unreachable state.

list_counterexamples takes no arguments and lists stored witnesses for the configured build. get_counterexample includes WitnessId for the modeled violation. Bounds gives the parameter, index and length for a failed element read or write, using the length at that instruction. The array model includes Length and up to 16 initial values in Prefix. Truncated marks incomplete arrays. Null arrays appear as JSON null. The display cap does not restrict verification.

## Proof boundaries

For interprocedural summaries, only direct calls to verified static integer and Boolean methods in the same module are supported. Each call checks its preconditions on the current path and introduces a fresh result constrained by all postconditions. A possible violation downstream of a call is UNKNOWN because an incomplete contract can allow impossible results. Its witness is hypothetical. Unverified dependencies, unranked recursion and dependency depth beyond 64 also block proof.

The local contracts.sqlite database contains verification reports keyed by assembly and portable PDB digests, tool binaries and signature. Query the contracts, dependencies and counterexamples views for details. Each scan still reads the assembly and regenerates symbolic obligations. Only successful solver decisions are reused, keyed by solver input and checks. A caller can reuse a proof only after its dependencies pass. Failed or inconclusive checks run again. Database lookups reject outdated builds.

Treat the database, tool binaries and proof keys as trusted local state. Never import untrusted proof keys. For an independent scan use .\Agent.cmd fresh --database clean.sqlite with a new filename. Ordinary MiniRattle.cmd verification does not consult the cache. This is a prototype without independently checked proof certificates.


For loop reports, get_invariants returns the header offset, predicates and measure. get_obligations lists checks and the overall verdict. In get_counterexample, LoopHead is the hypothetical induction state and Inputs holds entry arguments. An UNKNOWN model may be unreachable and should not be replayed as a confirmed defect.
