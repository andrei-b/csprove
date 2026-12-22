namespace MiniRattle.Verification;

internal sealed partial class Specification
{
    readonly Dictionary<string,Term> bound = new();
    readonly List<string> safe = [];
    int nextIndex;

    string Safety(int start = 0) => $"(and true {string.Join(" ",safe.Skip(start))})";

    void Guard(int start, string guard, string? index = null)
    {
        string condition = $"(=> {guard} {Safety(start)})";
        safe.RemoveRange(start, safe.Count - start);
        safe.Add(index == null ? condition : $"(forall (({index} Int)) {condition})");
    }

    void Expect(string token)
    {
        if (Take() != token) throw new BadContract($"Expected {token}");
    }

    string Number()
    {
        Term x = Expression();
        if (x.Width != -1) throw new BadContract("Integer expected");
        return x.Text;
    }

    Term Quantifier(string kind)
    {
        Expect("(");
        string name = Take();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_][a-zA-Z_0-9]*$") ||
            names.ContainsKey(name) || bound.ContainsKey(name) || name is "true" or "false" or "null" or "result")
            throw new BadContract("Expected a fresh quantifier variable");
        Expect(",");
        string lo = Number();
        Expect(",");
        string hi = Number();
        Expect(",");
        string index = $"q{nextIndex++}";
        bound.Add(name,new(index,-1));
        int start = safe.Count;
        string body = Expression().Predicate();
        bound.Remove(name);
        Expect(")");
        string range = $"(and (<= {lo} {index}) (< {index} {hi}))";
        // Every examined index must be valid, even for an existential predicate.
        if (safe.Count > start) Guard(start,range,index);
        string op = kind == "forall" ? "=>" : "and";
        return new($"({kind} (({index} Int)) ({op} {range} {body}))",0);
    }

    Term ArrayTerm(string id, int width)
    {
        if (Current is "==" or "!=" && tokens[pos+1] == "null")
        {
            bool equal = Take() == "==";
            Take();
            return new(equal ? $"(< {id}len 0)" : $"(>= {id}len 0)",0);
        }
        safe.Add($"(>= {id}len 0)");
        if ((width == -2 && Current == ".Length") || (width == -4 && Current == ".Count")) { Take(); return new($"{id}len",-1); }
        Expect("[");
        string index = Number();
        Expect("]");
        if (width == -5)
            safe.Add($"(and (<= (- 2147483648) {index}) (<= {index} 2147483647) ({id}has {index}))");
        else safe.Add($"(and (<= 0 {index}) (< {index} {id}len))");
        return new($"({id}at {index})",-1);
    }

    // Exact finite mathematical definition on the representable Int32 factorial domain.
    Term Factorial()
    {
        Expect("(");
        string x = Number();
        Expect(")");
        safe.Add($"(and (<= 0 {x}) (<= {x} 12))");
        string value = "1";
        int product = 1;
        for (int k = 2; k <= 12; k++)
        {
            product = checked(product * k);
            value = $"(ite (= factarg {k}) {product} {value})";
        }
        return new($"(let ((factarg {x})) {value})",-1);
    }
}
