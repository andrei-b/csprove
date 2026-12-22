using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MiniRattle.Verification;

public sealed record BasicBlock(int Start, int End, int[] Successors);
public sealed record LoopContract(int Header, string[] Invariants, string Decreases);
internal sealed record Loop(Instruction Header, Instruction Body, Instruction First, Instruction Latch,
    LoopContract Contract, Dictionary<string,int> Names, HashSet<int> Locals, HashSet<int> Args);

// Instruction-level CFG. Recognize Roslyn's rotated while layout:
// br header; body: markers; updates; header: guard; brtrue body; exit.
internal static class ControlFlowGraph
{
    static IEnumerable<Instruction> Successors(Instruction i)
    {
        if (i.Operand is Instruction target) yield return target;
        if (i.Operand is Instruction[] targets)
            foreach (var t in targets) yield return t;
        if (i.Next != null && i.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
            yield return i.Next;
    }

    internal static BasicBlock[] Blocks(MethodDefinition method)
    {
        if (!method.HasBody || method.Body.Instructions.Count == 0) return [];
        var code = method.Body.Instructions;
        var leaders = new HashSet<Instruction> { code[0] };
        foreach (var instruction in code)
        {
            if (instruction.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch
                or FlowControl.Return or FlowControl.Throw)) continue;
            foreach (var successor in Successors(instruction)) leaders.Add(successor);
            if (instruction.Next != null) leaders.Add(instruction.Next);
        }
        var blocks = new List<BasicBlock>();
        int start = 0;
        foreach (var instruction in code)
        {
            if (leaders.Contains(instruction)) start = instruction.Offset;
            if (instruction.Next == null || leaders.Contains(instruction.Next))
                blocks.Add(new(start, instruction.Offset, Successors(instruction).Select(t => t.Offset).Distinct().ToArray()));
        }
        return blocks.ToArray();
    }

    internal static List<Loop> Discover(MethodDefinition method)
    {
        var code = method.Body.Instructions;
        var edges = code.SelectMany(i => Successors(i).Select(t => (From:i, To:t))).ToArray();
        var loops = new List<Loop>();
        foreach (var (latch, body) in edges.Where(e => e.To.Offset <= e.From.Offset))
        {
            if (loops.Any(l => body.Offset <= l.Latch.Offset) ||
                latch.OpCode.FlowControl != FlowControl.Cond_Branch || latch.Operand is not Instruction ||
                body.Previous is not { Operand: Instruction header } entry ||
                entry.OpCode.Code is not (Code.Br or Code.Br_S) ||
                header.Offset <= body.Offset || header.Offset >= latch.Offset)
                throw new Unsupported("Expected a single-entry while loop with a conditional back edge");
            bool Inside(Instruction i) => body.Offset <= i.Offset && i.Offset <= latch.Offset;
            foreach (var (from,to) in edges)
            {
                if (!Inside(from) && Inside(to) && (from != entry || to != header))
                    throw new Unsupported("Additional loop entry");
                if (Inside(from) && from.Offset < header.Offset && to.Offset > header.Offset && Inside(to))
                    throw new Unsupported("Branch bypasses loop header");
            }
            var invariants = new List<string>();
            string? rank = null;
            var names = new Dictionary<string,int>();
            var pc = body;
            while (pc != header)
            {
                if (pc.OpCode.Code == Code.Nop) { pc = pc.Next; continue; }
                if (pc.OpCode.Code != Code.Ldstr) break;
                string expr = (string)pc.Operand;
                var call = pc.Next;
                int slot = call.OpCode.Code switch
                {
                    Code.Ldloc_0 or Code.Ldloc_1 or Code.Ldloc_2 or Code.Ldloc_3 => call.OpCode.Code - Code.Ldloc_0,
                    Code.Ldloc or Code.Ldloc_S => ((VariableDefinition)call.Operand).Index,
                    _ => -1
                };
                if (slot >= 0) call = call.Next;
                if (call.Offset >= header.Offset || call.OpCode.Code != Code.Call ||
                    call.Operand is not MethodReference marker || marker.DeclaringType.FullName != "MiniRattle.Contract" ||
                    marker.DeclaringType.Scope.Name != "MiniRattle.Contracts" || marker.HasThis ||
                    marker.ReturnType.MetadataType != MetadataType.Void ||
                    marker.Parameters.Count != (slot >= 0 ? 2 : 1) ||
                    marker.Parameters[0].ParameterType.MetadataType != MetadataType.String)
                    throw new Unsupported("Expected a literal loop annotation");
                switch (marker.Name)
                {
                    case "Bind" when slot >= 0 && marker.Parameters[1].ParameterType.MetadataType == MetadataType.Int32:
                        if (!names.TryAdd(expr,slot)) throw new BadContract("Duplicate local binding");
                        break;
                    case "Invariant" when slot < 0: invariants.Add(expr); break;
                    case "Decreases" when slot < 0 && rank == null: rank = expr; break;
                    default: throw new BadContract("Invalid or duplicate loop marker");
                }
                pc = call.Next;
            }
            if (invariants.Count == 0 || rank == null)
                throw new Unsupported("Loop requires Invariant and Decreases annotations");
            if (names.Count == 0 && method.DebugInformation.Scope == null &&
                method.Body.HasVariables && invariants.Append(rank).Any(expr =>
                    System.Text.RegularExpressions.Regex.Matches(expr, @"[A-Za-z_][A-Za-z_0-9]*(?:\.[A-Za-z]+)?")
                        .Any(m => m.Value is not ("true" or "false") && !m.Value.Contains('.') &&
                            !method.Parameters.Any(p => p.Name == m.Value))))
                throw new Unsupported("Loop locals need matching portable PDB symbols or Contract.Bind");
            if (names.Count == 0 && method.DebugInformation.Scope != null)
                foreach (var scope in method.DebugInformation.GetScopes())
                {
                    if (scope.Start.Offset > body.Offset || (!scope.End.IsEndOfMethod && scope.End.Offset <= body.Offset)) continue;
                    foreach (var v in scope.Variables)
                        if (!names.TryAdd(v.Name,v.Index)) throw new Unsupported("Ambiguous loop local");
                }
            if (method.Parameters.Any(p => names.ContainsKey(p.Name)) || names.ContainsKey("result"))
                throw new BadContract("Loop variable shadows a parameter or result");
            var locals = new HashSet<int>();
            var args = new HashSet<int>();
            foreach (var i in code.Where(Inside))
            {
                switch (i.OpCode.Code)
                {
                    case Code.Stloc_0: case Code.Stloc_1: case Code.Stloc_2: case Code.Stloc_3:
                        locals.Add(i.OpCode.Code - Code.Stloc_0); break;
                    case Code.Stloc: case Code.Stloc_S: locals.Add(((VariableDefinition)i.Operand).Index); break;
                    case Code.Starg: case Code.Starg_S: args.Add(((ParameterDefinition)i.Operand).Index); break;
                }
            }
            loops.Add(new(header,body,pc,latch,new(header.Offset,invariants.ToArray(),rank),names,locals,args));
        }
        return loops;
    }
}
