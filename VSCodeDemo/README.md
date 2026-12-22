# Ticket pricing with CSProve

Open this folder in VS Code with CSProve installed. The project references the adjacent Contracts project so the verifier can recognize its loop markers.

1. Open Tickets.cs and click the shield in the editor toolbar. Four of five methods should prove. Open Problems with Ctrl+Shift+M and select CSP101.
2. Right-click the expression on line 9 and select **CSProve: Find Counterexample**. The CSProve output shows the input, actual price, expected price and a regression test.
3. Compare BrokenPrice with Price. Children aged 12 still qualify for free admission. Change the comparison in BrokenPrice from < to <= and save.
4. Click the shield again. All five methods should prove and the diagnostic should disappear.

Run the console program with **dotnet run** using the .NET 8 SDK to compare prices at ages 11, 12 and 13.

For another experiment, change the maximum number of adults in GroupPrice to 101 while keeping the upper bound on the result. Verify the method and inspect the new counterexample.

## Batch pricing

Open BatchPricing.cs and run **CSProve: Verify Method** inside either loop. Use Release mode. The proofs apply to arbitrary array lengths satisfying the preconditions.

- **ApplyLimits** changes every price outside the allowed interval to the closest endpoint. The loop tracks the processed prefix and the untouched suffix. Try replacing the assignment with just the floor. Every price stays in range, but the exact mapping fails.
- **LargestDeviation** returns the greatest absolute difference from a target price. The universal condition bounds every deviation. The existential condition prevents an answer larger than every actual deviation. Try changing Math.Max to Math.Min to see the preservation check fail.

Loop failures may describe a hypothetical iteration state. Use Verify Project or Verify Method for these proofs. The bounded counterexample command supports read-only arrays, not mutation.

## Runtime checks

Run the console program to see a postcondition check against a snapshot of the original prices. The final example deliberately calls BrokenPrice(12), catches ContractViolationException and prints the failed expression and source line. Change the comparison in BrokenPrice as described above and rerun. The violation disappears. Runtime checks are explicit calls in Program.cs, separate from the static proofs.

## Automatic checks from attributes

From the repository root, run

    dotnet build Instrumentation/CSProve.Instrumentation.csproj -c Release
    dotnet build VSCodeDemo/TicketDemo.csproj -c Release -p:CSProveInstrument=true
    dotnet VSCodeDemo/bin/Release/net8.0/checked/TicketDemo.dll --checked

The checked copy evaluates the existing contracts on the two batch operations. It then calls BrokenPrice(12) directly and catches its generated postcondition failure. The original DLL is unchanged by the instrumentation step. Use the original build for the VS Code proof commands.
