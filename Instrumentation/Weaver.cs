using System.Numerics;
using CSProve.Runtime;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal sealed partial class Weaver(MethodDefinition method)
{
    readonly ModuleDefinition module = method.Module;
    readonly ILProcessor il = method.Body?.GetILProcessor() ?? throw new NotSupportedException("Missing IL body");
    readonly List<Instruction> snapshots = [];
    readonly Dictionary<string, VariableDefinition> saved = [];
    VariableDefinition? result;
    VariableDefinition defined = null!;
    string phase = "";

    VariableDefinition Local(TypeReference type)
    {
        var variable = new VariableDefinition(type);
        method.Body.Variables.Add(variable);
        return variable;
    }

    public void Rewrite(string[] requires, string[] ensures, string[] invariants)
    {
        var body = method.Body;
        if (method.HasGenericParameters || method.DeclaringType.HasGenericParameters ||
            method.DeclaringType.IsValueType || body.HasExceptionHandlers ||
            method.ReturnType.IsByReference || method.Parameters.Any(p => p.ParameterType.IsByReference) ||
            method.CustomAttributes.Any(a => a.AttributeType.Name.EndsWith("StateMachineAttribute")) ||
            body.Instructions.Any(i => i.OpCode.Code is Code.Tail or Code.Jmp))
            throw new NotSupportedException("Unsupported generic, byref, value-type, state-machine or exception-control-flow method");
        body.SimplifyMacros();
        var first = body.Instructions.First();
        var returns = body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray();
        if (returns.Length == 0) throw new NotSupportedException("No normal return");
        defined = Local(module.TypeSystem.Boolean);
        if (method.ReturnType.MetadataType != MetadataType.Void)
            result = Local(method.ReturnType);

        // A branch to a ret must also execute the checks. Keep the original instruction
        // object as a branch target and redirect it to its own normal-return block.
        foreach (var ret in returns)
        {
            if (ensures.Length + invariants.Length == 0) break;
            var exit = il.Create(OpCodes.Nop);
            ret.OpCode = OpCodes.Br;
            ret.Operand = exit;
            il.Append(exit);
            if (result != null) il.Emit(OpCodes.Stloc, result);
            Checks(ensures, nameof(RuntimeContract.Ensure), ret);
            Checks(invariants, nameof(RuntimeContract.Invariant), ret);
            if (result != null) il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);
        }

        // Move the prologue before the first instruction. Internal branches back to
        // that instruction must not repeat preconditions or overwrite entry snapshots.
        int start = body.Instructions.Count;
        if (!method.IsConstructor) Checks(invariants, nameof(RuntimeContract.Invariant), first);
        Checks(requires, nameof(RuntimeContract.Require), first);
        var entry = body.Instructions.Skip(start).ToArray();
        foreach (var instruction in entry) il.Remove(instruction);
        foreach (var instruction in entry.Concat(snapshots)) il.InsertBefore(first, instruction);
    }

    void Checks(string[] clauses, string check, Instruction site)
    {
        phase = check;
        foreach (var clause in clauses)
        {
            Expr expression;
            try { expression = Parse(clause); }
            catch (FormatException e) { throw new FormatException($"{e.Message} in '{clause}'"); }
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stloc, defined);
            expression.Emit();
            il.Emit(OpCodes.Ldloc, defined);
            il.Emit(OpCodes.And);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldstr, clause);
            il.Emit(OpCodes.Ldstr, $"{method.DeclaringType.FullName}.{method.Name}");
            var points = method.DebugInformation.SequencePoints.Where(p => !p.IsHidden);
            var point = points.LastOrDefault(p => p.Offset <= site.Offset) ?? points.FirstOrDefault();
            il.Emit(OpCodes.Ldstr, point?.Document.Url ?? "");
            il.Emit(OpCodes.Ldc_I4, point?.StartLine ?? 0);
            il.Emit(OpCodes.Call, module.ImportReference(typeof(RuntimeContract).GetMethod(check)!));
        }
    }

    Expr Symbol(string name, bool old)
    {
        var parameter = phase == nameof(RuntimeContract.Invariant) ? null :
            method.Parameters.SingleOrDefault(p => p.Name == name);
        var field = method.IsStatic ? null :
            method.DeclaringType.Fields.SingleOrDefault(f => !f.IsStatic && f.Name == name);
        bool returned = name == "result";
        TypeReference type;
        if (returned)
        {
            if (result == null || phase != nameof(RuntimeContract.Ensure) || old)
                throw new FormatException("Invalid result reference");
            type = result.VariableType;
        }
        else if (parameter != null) type = parameter.ParameterType;
        else if (field != null)
        {
            if (method.IsConstructor && (old || phase == nameof(RuntimeContract.Require)))
                throw new FormatException("Cannot read uninitialized receiver");
            type = field.FieldType;
        }
        else throw new FormatException($"Unknown name {name}");

        var kind = type.MetadataType switch {
            MetadataType.Int32 or MetadataType.Int64 => Kind.Number,
            MetadataType.Boolean => Kind.Boolean,
            MetadataType.Array when type is ArrayType { IsVector: true, ElementType.MetadataType: MetadataType.Int32 } => Kind.Array,
            _ => throw new FormatException($"Unsupported contract type {type}")
        };
        // Parameters in postconditions denote the original argument, even after starg.
        // Old arrays require a separate copy of the contents, not just the reference.
        bool save = old || parameter != null && phase == nameof(RuntimeContract.Ensure);
        return new(kind, () =>
        {
            if (save)
            {
                string key = old ? "old:" + name : name;
                if (!saved.TryGetValue(key, out var slot))
                {
                    slot = saved[key] = Local(type);
                    if (parameter != null) snapshots.Add(il.Create(OpCodes.Ldarg, parameter));
                    else
                    {
                        snapshots.Add(il.Create(OpCodes.Ldarg_0));
                        snapshots.Add(il.Create(OpCodes.Ldfld, field!));
                    }
                    if (old && kind == Kind.Array)
                        snapshots.Add(il.Create(OpCodes.Call, module.ImportReference(typeof(ContractArray).GetMethod("Copy")!)));
                    snapshots.Add(il.Create(OpCodes.Stloc, slot));
                }
                il.Emit(OpCodes.Ldloc, slot);
            }
            else if (returned) il.Emit(OpCodes.Ldloc, result!);
            else if (parameter != null) il.Emit(OpCodes.Ldarg, parameter);
            else { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field!); }
            if (kind == Kind.Number) ConvertNumber(type.MetadataType == MetadataType.Int64 ? typeof(long) : typeof(int));
        });
    }

    void ConvertNumber(Type from) => il.Emit(OpCodes.Call,
        module.ImportReference(typeof(BigInteger).GetMethod("op_Implicit", [from])!));
}
