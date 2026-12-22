using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MiniRattle.Verification;

internal sealed record Proposal(string Predicate, string? Guard = null);

public sealed record Candidate(string Ensures, string? AdditionalRequires, string Status, string Detail,
    Dictionary<string,object>? Inputs, object? Result, StateWitness? State, Dictionary<string,object>? LoopHead,
    BoundsWitness? Bounds);

public sealed record Inference(string Method, string Signature, string Origin, string DeclaredStatus,
    string[] Requires, string[] DeclaredEnsures, string[] Modifies, Dictionary<string,string[]> ClassInvariants,
    List<Candidate> Candidates);

internal static partial class Checker
{
    public static Inference Infer(string file, string method, string? candidate = null)
    {
        using var module = Open(file);
        var matches = module.GetTypes().SelectMany(t => t.Methods)
            .Where(m => m.FullName == method || $"{m.DeclaringType.FullName}.{m.Name}" == method).ToArray();
        if (matches.Length != 1)
            throw new ArgumentException("Expected a single method. Use its full Cecil signature for overloads.");
        var target = matches[0];
        if (!target.HasBody || target.HasGenericParameters || target.DeclaringType.HasGenericParameters)
            throw new ArgumentException("Inference requires a non-generic method with a body.");
        if (candidate != null && (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 2048))
            throw new ArgumentException("Supply a nonempty postcondition of at most 2048 characters.");

        var declared = Analyze(module,target.FullName).SingleOrDefault();
        var results = new List<Candidate>();
        Report? context = declared;

        Candidate Test(Proposal proposal)
        {
            var r = Analyze(module,target.FullName,targetMethod:target,proposal:proposal).Single();
            context ??= r;
            var outcome = new Candidate(proposal.Predicate,proposal.Guard,r.Status,r.Detail,
                r.Values,r.ReturnValue,r.State,r.LoopHead,r.Bounds);
            results.Add(outcome);
            return outcome;
        }

        if (candidate != null) Test(new(candidate));
        else
        {
            // Guards are alternatives for previously unannotated APIs only. Never repair a
            // failing handwritten requirement by shrinking its domain.
            foreach (var group in Templates(target).Distinct().GroupBy(p => p.Predicate).Take(24))
            {
                var outcome = Test(new(group.Key));
                if (declared != null || outcome.Status != "FAILED") continue;
                foreach (var guarded in group.Where(p => p.Guard != null).Take(1))
                    Test(guarded);
            }
        }
        if (results.Count == 0) throw new ArgumentException("No templates for this signature. Supply a candidate explicitly.");
        return new Inference($"{target.DeclaringType.FullName}.{target.Name}",target.FullName,
            candidate == null ? "templates" : "submitted", declared?.Status ?? "UNANNOTATED",
            declared?.Requires ?? [],declared?.Ensures ?? [],context?.Modifies ?? [],
            context?.ClassInvariants ?? [],results);
    }

    // Lift simple straight-line integer CIL into a proposed mathematical expression.
    // The verifier still checks machine overflow independently, including intermediate steps.
    static string? StraightLine(MethodDefinition method)
    {
        if (!method.IsStatic || method.ReturnType.MetadataType != MetadataType.Int32 ||
            method.Parameters.Any(p => p.ParameterType.MetadataType != MetadataType.Int32)) return null;
        var stack = new Stack<string>();
        var locals = new Dictionary<int,string>();
        foreach (var i in method.Body.Instructions)
        {
            var code = i.OpCode.Code;
            switch (code)
            {
                case Code.Nop: continue;
                case Code.Br: case Code.Br_S:
                    if (i.Operand != i.Next) return null;
                    continue;
                case >= Code.Ldarg_0 and <= Code.Ldarg_3:
                    stack.Push(method.Parameters[code - Code.Ldarg_0].Name);
                    break;
                case Code.Ldarg: case Code.Ldarg_S: stack.Push(((ParameterDefinition)i.Operand).Name); break;
                case >= Code.Stloc_0 and <= Code.Stloc_3: locals[code-Code.Stloc_0] = stack.Pop(); break;
                case >= Code.Ldloc_0 and <= Code.Ldloc_3:
                    if (!locals.TryGetValue(code-Code.Ldloc_0,out var local)) return null;
                    stack.Push(local);
                    break;
                case >= Code.Ldc_I4_M1 and <= Code.Ldc_I4_8: stack.Push((code-Code.Ldc_I4_0).ToString()); break;
                case Code.Ldc_I4: case Code.Ldc_I4_S: stack.Push(Convert.ToInt32(i.Operand).ToString()); break;
                case Code.Neg: stack.Push($"(-{stack.Pop()})"); break;
                case Code.Add: case Code.Add_Ovf: case Code.Sub: case Code.Sub_Ovf: case Code.Mul: case Code.Mul_Ovf:
                    var b = stack.Pop();
                    var a = stack.Pop();
                    var op = code switch { Code.Add or Code.Add_Ovf => "+", Code.Sub or Code.Sub_Ovf => "-", _ => "*" };
                    stack.Push($"({a} {op} {b})");
                    break;
                case Code.Ret:
                    if (stack.Count != 1) return null;
                    string expr = stack.Pop();
                    return expr.StartsWith('(') ? expr[1..^1] : expr;
                default: return null;
            }
            if (stack.Count > 0 && stack.Peek().Length > 300) return null;
        }
        return null;
    }

    static IEnumerable<Proposal> Templates(MethodDefinition m)
    {
        var ops = m.Body.Instructions.Select(i => i.OpCode.Code).ToHashSet();
        bool Has(params Code[] codes) => codes.Any(ops.Contains);
        var returnType = m.ReturnType.MetadataType;
        var numbers = m.Parameters.Where(p => p.ParameterType.MetadataType is MetadataType.Int32 or MetadataType.Int64
            or MetadataType.UInt32 or MetadataType.UInt64 or MetadataType.Byte or MetadataType.SByte
            or MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Char).Select(p => p.Name).ToArray();

        if (StraightLine(m) is string expression)
        {
            string? guard = Has(Code.Add,Code.Mul,Code.Sub,Code.Add_Ovf,Code.Mul_Ovf,Code.Sub_Ovf,Code.Neg)
                ? $"int.MinValue <= {expression} && {expression} <= int.MaxValue" : null;
            yield return new($"result == {expression}",guard);
        }

        // Prioritize fields actually accessed by the CIL. A Modifies declaration is never invented.
        if (!m.IsStatic)
        {
            var fields = m.Body.Instructions.Where(i => i.OpCode.Code is Code.Stfld or Code.Ldfld)
                .Select(i => i.Operand).OfType<FieldDefinition>().Where(f => f.DeclaringType == m.DeclaringType).Distinct();
            foreach (var field in fields)
            {
                string x = "this." + field.Name;
                if (returnType == field.FieldType.MetadataType) yield return new($"result == {x}");
                if (!Has(Code.Stfld)) continue;
                yield return new($"{x} == old({x})");
                if (field.FieldType.MetadataType == MetadataType.Boolean)
                {
                    yield return new(x);
                    yield return new("!" + x);
                }
                if (field.FieldType.MetadataType == MetadataType.Int32)
                {
                    foreach (var n in numbers)
                    {
                        if (Has(Code.Sub,Code.Sub_Ovf)) yield return new($"{x} == old({x}) - {n}");
                        if (Has(Code.Add,Code.Add_Ovf)) yield return new($"{x} == old({x}) + {n}");
                        yield return new($"{x} == {n}");
                    }
                }
                if (field.FieldType.MetadataType == MetadataType.Class)
                {
                    yield return new($"{x} == null");
                    foreach (var p in m.Parameters.Where(p => p.ParameterType.FullName == field.FieldType.FullName))
                        yield return new($"{x} == {p.Name}");
                }
            }
        }
        if (returnType == MetadataType.Boolean)
        {
            foreach (var p in m.Parameters.Where(p => p.ParameterType.MetadataType == MetadataType.Boolean))
            {
                yield return new($"result == {p.Name}");
                yield return new($"result == !{p.Name}");
            }
            if (numbers.Length == 2)
                foreach (string op in new[]{"==","!=","<",">","<=",">="})
                    yield return new($"result == ({numbers[0]} {op} {numbers[1]})");
            yield return new("result");
            yield return new("!result");
            yield break;
        }
        if (returnType is MetadataType.Class or MetadataType.Void) yield break;
        foreach (var p in m.Parameters.Where(p => p.ParameterType.IsArray))
        {
            string a = p.Name;
            string j = "idx";
            while (m.Parameters.Any(x => x.Name == j)) j += "_";
            yield return new($"result == {a}.Length",$"{a} != null");
            if (Has(Code.Ldelem_I4))
            {
                string guard = $"{a} != null && {a}.Length > 0";
                yield return new($"exists({j}, 0, {a}.Length, result == {a}[{j}])",guard);
                yield return new($"forall({j}, 0, {a}.Length, result >= {a}[{j}])",guard);
                yield return new($"forall({j}, 0, {a}.Length, result <= {a}[{j}])",guard);
                foreach (var key in numbers)
                {
                    yield return new($"result == -1 || (0 <= result && result < {a}.Length && {a}[result] == {key})");
                    yield return new($"result != -1 || forall({j}, 0, {a}.Length, {a}[{j}] != {key})");
                }
            }
        }
        if (numbers.Length == 3 && m.Body.Instructions.Any(i => i.OpCode.FlowControl == FlowControl.Cond_Branch))
        {
            var (x,lo,hi) = (numbers[0],numbers[1],numbers[2]);
            string ordered = $"{lo} <= {hi}";
            yield return new($"{lo} <= result && result <= {hi}",ordered);
            yield return new($"{x} < {lo} implies result == {lo}",ordered);
            yield return new($"{x} > {hi} implies result == {hi}",ordered);
            yield return new($"{lo} <= {x} && {x} <= {hi} implies result == {x}",ordered);
        }
        if (numbers.Length == 2)
        {
            string a = numbers[0], b = numbers[1];
            if (Has(Code.Add,Code.Add_Ovf,Code.Add_Ovf_Un))
            {
                string? range = m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Int32)
                    ? $"int.MinValue <= {a} + {b} && {a} + {b} <= int.MaxValue" : null;
                yield return new($"result == {a} + {b}",range);
            }
            if (Has(Code.Sub,Code.Sub_Ovf)) yield return new($"result == {a} - {b}");
            if (Has(Code.Mul,Code.Mul_Ovf)) yield return new($"result == {a} * {b}");
            yield return new($"result == {a} || result == {b}");
        }
        if (numbers.Length == 1 && Has(Code.Neg))
        {
            string x = numbers[0];
            yield return new($"result == {x} || result == -{x}");
            if (m.Parameters.Count == 1 && m.Parameters[0].ParameterType.MetadataType == MetadataType.Int32)
                yield return new("result >= 0",$"{x} != int.MinValue");
        }
        foreach (string n in numbers)
        {
            yield return new($"result == {n}");
            yield return new($"result >= {n}");
            yield return new($"result <= {n}");
        }
        yield return new("result >= 0");
        yield return new("result <= 0");
        foreach (int k in m.Body.Instructions.Select(i => i.OpCode.Code switch
        {
            >= Code.Ldc_I4_M1 and <= Code.Ldc_I4_8 => (int?)(i.OpCode.Code - Code.Ldc_I4_0),
            Code.Ldc_I4 or Code.Ldc_I4_S => Convert.ToInt32(i.Operand),
            _ => null
        }).OfType<int>().Distinct().Take(4))
        {
            yield return new($"result == {k}");
            if (numbers.Length == 1 && Has(Code.Add,Code.Add_Ovf))
                yield return new($"result == {numbers[0]} + {k}");
        }
    }
}
