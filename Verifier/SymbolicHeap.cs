using Mono.Cecil;

namespace MiniRattle.Verification;

public sealed record ObjectView(string Type, uint Identity, Dictionary<string,object> Fields);
public sealed record StateWitness(Dictionary<string,ObjectView?> Entry, Dictionary<string,ObjectView?> AtCheck);

// The receiver and class arguments are the only dereferenceable roots. Each field slot
// has one entry symbol per root. Equal identities force equal slots, including after writes.
internal sealed class SymbolicHeap
{
    sealed record Root(string Name, string Id, TypeDefinition Type);
    sealed record Slot(Root Owner, FieldDefinition Field, string Key, MetadataType Kind);
    readonly List<Root> roots = [];
    readonly List<Slot> slots = [];
    readonly Dictionary<string,string> entry = [];
    readonly Dictionary<string,string> arguments;
    readonly MethodDefinition method;
    readonly Formula f;
    readonly List<(string Id, TypeDefinition Type)> references = [];
    readonly HashSet<string> allowed = [];
    internal Dictionary<string,string> Initial => new(entry);
    internal Dictionary<string,string> Current = [];
    internal Dictionary<string,string[]> Invariants { get; } = [];
    internal string[] Modifies => allowed.Order().ToArray();

    static TypeDefinition Class(TypeReference type)
    {
        if (type is not TypeDefinition t || t.BaseType?.FullName != "System.Object" ||
            t.HasGenericParameters || t.IsExplicitLayout || t.IsInterface || t.IsValueType)
            throw new Unsupported($"Expected a simple same-module class: {type.FullName}");
        return t;
    }

    static MetadataType Storage(TypeReference type)
    {
        if (type.MetadataType == MetadataType.Class)
        {
            Class(type);
            return MetadataType.UInt32;
        }
        _ = type.MetadataType.Bits();
        return type.MetadataType;
    }

    void Reference(string id, TypeDefinition type)
    {
        foreach (var other in references)
            if (other.Type != type)
                f.Assume($"(or (= {id} #x00000000) (distinct {id} {other.Id}))");
        references.Add((id,type));
    }

    internal SymbolicHeap(MethodDefinition m, Formula formula, Dictionary<string,string> args)
    {
        method = m;
        f = formula;
        arguments = args;
        if (m.ReturnType.MetadataType == MetadataType.Class) Class(m.ReturnType);
        if (!m.IsStatic)
        {
            f.Input("self",MetadataType.UInt32);
            f.Assume("(distinct self #x00000000)");
            roots.Add(new("this","self",Class(m.DeclaringType)));
        }
        foreach (var p in m.Parameters)
        {
            f.Input(args[p.Name],Storage(p.ParameterType));
            if (p.ParameterType.MetadataType == MetadataType.Class)
                roots.Add(new(p.Name,args[p.Name],Class(p.ParameterType)));
        }
        if (roots.Count == 0) throw new BadContract("Object contract requires an object root");
        foreach (var root in roots)
        {
            Reference(root.Id,root.Type);
            Invariants[root.Name] = root.Type.CustomAttributes
                .Where(a => a.AttributeType.FullName == "MiniRattle.InvariantAttribute")
                .Select(a => a.ConstructorArguments.Single().Value as string ?? throw new BadContract("Missing invariant")).ToArray();
            foreach (var field in root.Type.Fields.Where(x => !x.IsStatic))
            {
                if (slots.Count >= 128) throw new Unsupported("Too many field slots");
                var key = root.Name + "." + field.Name;
                string symbol = $"field{slots.Count}";
                var kind = Storage(field.FieldType);
                f.Input(symbol,kind);
                if (field.FieldType.MetadataType == MetadataType.Class)
                    Reference(symbol,Class(field.FieldType));
                if (m.IsConstructor && root.Name == "this")
                    f.Assume($"(= {symbol} (_ bv0 {kind.StackWidth()}))");
                foreach (var other in slots.Where(x => x.Field == field))
                {
                    f.Assume($"(=> (= {root.Id} {other.Owner.Id}) (= {symbol} {entry[other.Key]}))");
                }
                slots.Add(new(root,field,key,kind));
                entry.Add(key,symbol);
            }
        }
        if (m.IsConstructor)
            foreach (var r in references.Where(x => x.Id != "self"))
                f.Assume($"(distinct self {r.Id})");
        var effects = m.CustomAttributes.Where(a => a.AttributeType.FullName == "MiniRattle.ModifiesAttribute").ToArray();
        // Construction owns the fresh receiver. An explicit frame may narrow that permission.
        if (m.IsConstructor && effects.Length == 0)
            foreach (var slot in slots.Where(x => x.Owner.Name == "this")) allowed.Add(slot.Key);
        foreach (var a in effects)
        {
            if (a.ConstructorArguments.Single().Value is not CustomAttributeArgument[] fields)
                throw new BadContract("Expected field names in Modifies");
            foreach (var item in fields)
            {
                if (item.Value is not string path) throw new BadContract("Missing modified field");
                string full = path.Contains('.') ? path : "this." + path;
                if (!entry.ContainsKey(full)) throw new BadContract($"Unknown modified field {path}");
                allowed.Add(full);
            }
        }
        Current = Initial;
    }

    static Term Value(Slot slot,string symbol) => slot.Field.FieldType.MetadataType == MetadataType.Class
        ? new(symbol,-3) : slot.Kind.Spec(symbol);

    Dictionary<string,Term> Environment(Dictionary<string,string> state, Root? invariant = null)
    {
        var env = new Dictionary<string,Term> { ["null"] = new("#x00000000",-3) };
        if (invariant == null)
        {
            foreach (var p in method.Parameters.Where(p => p.ParameterType.MetadataType != MetadataType.Class))
                env.Add(p.Name,p.ParameterType.MetadataType.Spec(arguments[p.Name]));
        }
        foreach (var root in roots)
            if (invariant == null || root == invariant)
                env.Add(invariant == null ? root.Name : "this",new(root.Id,-3));
        foreach (var slot in slots)
        {
            if (invariant != null && slot.Owner != invariant) continue;
            var value = Value(slot,state[slot.Key]);
            env.Add(invariant == null ? slot.Key : "this." + slot.Field.Name,value);
            if (invariant != null || slot.Owner.Name == "this")
                env.TryAdd(slot.Field.Name,value);
        }
        return env;
    }

    void Rules(string? path,string where,string? result)
    {
        foreach (var root in roots)
        {
            if (path == null && method.IsConstructor && root.Name == "this") continue;
            foreach (string rule in Invariants[root.Name])
            {
                string predicate = Specification.Parse(rule,Environment(Current,root));
                string valid = $"(or (= {root.Id} #x00000000) {predicate})";
                if (path == null) f.Assume(valid);
                else f.Check(path,$"(not {valid})",$"{where} invariant {root.Name}: {rule}",result);
            }
        }
    }

    internal void Enter(string[] requires)
    {
        Rules(null,"",null);
        var env = Environment(entry);
        foreach (string pre in requires) f.Assume(Specification.Parse(pre,env));
    }

    internal void Exit(string path,string where,string? result,string[] ensures)
    {
        Rules(path,where,result);
        var env = Environment(Current);
        foreach (var pair in Environment(entry)) env.Add("@"+pair.Key,pair.Value);
        env["@#entry"] = new("true",0);
        if (result != null) env["result"] = method.ReturnType.MetadataType == MetadataType.Class
            ? new(result,-3) : method.ReturnType.MetadataType.Spec(result);
        foreach (string post in ensures)
            f.Check(path,$"(not {Specification.Parse(post,env)})",$"{where} ensures {post}",result);
    }

    internal string Access(string receiver, FieldDefinition field, string? value, string where, ref string path)
    {
        var target = slots.FirstOrDefault(x => x.Owner.Id == receiver && x.Field == field)
            ?? throw new Unsupported("Only direct receiver and argument field access is supported");
        f.Check(path,$"(= {receiver} #x00000000)",$"{where} NullReferenceException reading or writing {target.Key}");
        path = f.Bind($"(and {path} (distinct {receiver} #x00000000))",true);
        if (value == null) return Current[target.Key];

        var aliases = slots.Where(x => x.Field == field).ToArray();
        var permitted = aliases.Where(x => allowed.Contains(x.Key)).Select(x => $"(= {receiver} {x.Owner.Id})");
        string permission = $"(or false {string.Join(" ",permitted)})";
        f.Check(path,$"(not {permission})",$"{where} write outside Modifies: {target.Key}");
        path = f.Bind($"(and {path} {permission})",true);
        if (f.Width(value) != target.Kind.StackWidth()) throw new Unsupported("Field width mismatch");
        string stored = target.Kind.Normalize(value);
        foreach (var slot in aliases)
            Current[slot.Key] = f.Bind($"(ite (= {receiver} {slot.Owner.Id}) {stored} {Current[slot.Key]})",
                width:target.Kind.StackWidth());
        return "";
    }

    internal Dictionary<string,ObjectView?> Snapshot(ISmtSolver solver, Dictionary<string,string> state)
    {
        var view = new Dictionary<string,ObjectView?>();
        foreach (var root in roots)
        {
            var id = (uint)solver.Bits(root.Id);
            view[root.Name] = id == 0 ? null : new(root.Type.FullName,id,
                slots.Where(s => s.Owner == root).ToDictionary(s => s.Field.Name,s => s.Kind.Decode(solver.Bits(state[s.Key]))));
        }
        return view;
    }
}
