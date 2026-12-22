# MiniRattle 0.4 on Windows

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

Run verify_changes without arguments after compiling. The other six tools above take a single string argument named method. Read Status before using any summary. get_dependencies lists direct targets encountered before verification stopped. A filtered check stores only the requested reports. Run a full scan to index all callees. Tests/test_agent.py exercises the sample configuration with a local stdio client.

## Proof boundaries

Only direct calls to verified static integer and Boolean methods in the same module are supported. Each call checks its preconditions on the current path and introduces a fresh result constrained by all postconditions. A possible violation downstream of a call is UNKNOWN because an incomplete contract can allow impossible results. Its witness is hypothetical. Unverified dependencies, recursion and call depth beyond 64 also block proof.

The local contracts.sqlite database contains verification reports keyed by assembly and portable PDB digests, tool binaries and signature. Query the contracts, dependencies and counterexamples views for details. Each scan still reads the assembly and regenerates symbolic obligations. Only successful solver decisions are reused, keyed by solver input and checks. A caller can reuse a proof only after its dependencies pass. Failed or inconclusive checks run again. Database lookups reject outdated builds.

Treat the database, tool binaries and proof keys as trusted local state. Never import untrusted proof keys. For an independent scan use .\Agent.cmd fresh --database clean.sqlite with a new filename. Ordinary MiniRattle.cmd verification does not consult the cache. This is a prototype without independently checked proof certificates.


For loop reports, get_invariants returns the header offset, predicates and measure. get_obligations lists checks and the overall verdict. In get_counterexample, LoopHead is the hypothetical induction state and Inputs holds entry arguments. An UNKNOWN model may be unreachable and should not be replayed as a confirmed defect.
