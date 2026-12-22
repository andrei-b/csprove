using System.Text.RegularExpressions;
using System.Globalization;

namespace MiniRattle.Verification;

internal sealed class Unsupported(string message) : Exception(message);
internal sealed class BadContract(string message) : Exception(message);

// Widths -5 and -4 denote dictionaries and sequences. Width -3 denotes an object identity, -2 denotes an array reference, -1 denotes a mathematical integer, zero a Boolean. Specification arithmetic grows its signed width
// at each operation so it is exact even when the implementation wraps.
internal readonly record struct Term(string Text, int Width = 32)
{
    internal string Extend(int width)
    {
        if (Width <= 0 || width < Width) throw new BadContract("Integer expected");
        return width == Width ? Text : $"((_ sign_extend {width - Width}) {Text})";
    }

    internal string Predicate() => Width == 0 ? Text : throw new BadContract("Boolean expected");
    internal static string Literal(int n) => $"#x{unchecked((uint)n):x8}";

    internal static Term Arithmetic(string op, Term a, Term b)
    {
        if (a.Width == -1 && b.Width == -1)
        {
            string math = op switch { "bvadd" => "+", "bvsub" => "-", "bvmul" => "*", _ => throw new Unsupported(op) };
            return new($"({math} {a.Text} {b.Text})", -1);
        }
        int w = op == "bvmul" ? a.Width + b.Width : Math.Max(a.Width, b.Width) + 1;
        if (w > 512) throw new Unsupported("Specification exceeds 512 bits");
        return new($"({op} {a.Extend(w)} {b.Extend(w)})", w);
    }

    internal static Term Binary(string token, Term a, Term b)
    {
        if (token == "implies") return new($"(=> {a.Predicate()} {b.Predicate()})",0);
        if (a.Width == -3 || b.Width == -3)
        {
            if (a.Width != b.Width || token is not ("==" or "!="))
                throw new BadContract("References support only equality with references or null");
            return new($"({(token == "==" ? "=" : "distinct")} {a.Text} {b.Text})",0);
        }
        if (token is "&&" or "||")
            return new($"({(token == "&&" ? "and" : "or")} {a.Predicate()} {b.Predicate()})", 0);
        if (token is "+" or "-" or "*")
            return Arithmetic(token switch { "+" => "bvadd", "-" => "bvsub", _ => "bvmul" }, a, b);
        string op = token switch
        {
            "==" => "=", "!=" => "distinct", "<" => "bvslt",
            ">" => "bvsgt", "<=" => "bvsle", ">=" => "bvsge",
            _ => throw new BadContract($"Unexpected operator {token}")
        };
        if (a.Width == -1 && b.Width == -1)
            return new($"({(token is "==" or "!=" ? op : token)} {a.Text} {b.Text})", 0);
        if (a.Width == 0 && b.Width == 0 && token is "==" or "!=")
            return new($"({op} {a.Text} {b.Text})", 0);
        int w = Math.Max(a.Width, b.Width);
        return new($"({op} {a.Extend(w)} {b.Extend(w)})", 0);
    }
}

// Restricted expression grammar. Only generated symbols and constants reach Z3.
internal sealed partial class Specification
{
    readonly List<string> tokens = [];
    readonly IReadOnlyDictionary<string,Term> names;
    bool integer, inOld;
    int pos;
    string Current => tokens[pos];
    string Take() => tokens[pos++];

    Specification(string text, IReadOnlyDictionary<string,Term> names)
    {
        this.names = names;
        text = text.Trim();
        if (text.Length > 2048) throw new Unsupported("Contract too long");
        for (int i = 0; i < text.Length;)
        {
            Match match = ContractLexer.Token.Match(text, i);
            if (!match.Success) throw new BadContract($"Unexpected token at column {i + 1}");
            tokens.Add(match.Groups[1].Value);
            if (tokens.Count > 256) throw new Unsupported("Too many tokens");
            i += match.Length;
        }
        tokens.Add("<end>");
    }

    internal static string Parse(string text, IReadOnlyDictionary<string,Term> names, bool integer = false) =>
        Read(text, names, true, integer).Text;

    internal static Term Read(string text, IReadOnlyDictionary<string,Term> names, bool predicate = false, bool integer = false, Action<string>? requireDefined = null)
    {
        try
        {
            var parser = new Specification(text, names) { integer = integer };
            var term = parser.Expression();
            if (predicate) term.Predicate();
            else if (term.Width == 0) throw new BadContract("Integer measure expected");
            if (parser.Current != "<end>") throw new BadContract($"Unexpected {parser.Current}");
            if (parser.safe.Count > 0)
            {
                if (!predicate)
                {
                    if (requireDefined == null) throw new Unsupported("Partial operation in termination measure");
                    requireDefined(parser.Safety());
                    return term;
                }
                return new($"(and {parser.Safety()} {term.Text})",0);
            }
            return term;
        }
        catch (BadContract e) { throw new BadContract($"{e.Message} in '{text}'"); }
    }

    static int Priority(string op) => op switch
    {
        "implies" => 1, "||" => 2, "&&" => 3, "==" or "!=" => 4,
        "<" or "<=" or ">" or ">=" => 5, "+" or "-" => 6, "*" => 7, _ => 0
    };

    Term Expression(int min = 1)
    {
        Term left = Atom();
        while (Priority(Current) >= min)
        {
            string op = Take();
            int start = safe.Count;
            var right = Expression(Priority(op) + (op == "implies" ? 0 : 1));
            if (safe.Count > start && op is "&&" or "||" or "implies")
            {
                var guard = op != "||" ? left.Predicate() : $"(not {left.Predicate()})";
                Guard(start, guard);
            }
            left = Term.Binary(op, left, right);
        }
        return left;
    }

    Term Atom()
    {
        string part = Take();
        switch (part)
        {
            case "(":
                Term inner = Expression();
                if (Take() != ")") throw new BadContract("Missing ')'");
                return inner;
            case "!": return new($"(not {Atom().Predicate()})", 0);
            case "-": return Term.Arithmetic("bvsub", integer ? new("0",-1) : new(Term.Literal(0)), Atom());
            case "int.MaxValue": return integer ? new("2147483647",-1) : new(Term.Literal(int.MaxValue));
            case "int.MinValue": return integer ? new("(- 2147483648)",-1) : new(Term.Literal(int.MinValue));
            case "true": case "false": return new(part, 0);
        }
        if (integer && Current == "(" && part is "forall" or "exists") return Quantifier(part);
        if (integer && Current == "(" && part == "factorial") return Factorial();
        if (integer && Current == "(" && part == "contains")
        {
            Expect("(");
            string map = Take();
            if (!names.TryGetValue(inOld ? "@" + map : map, out var dictionary) || dictionary.Width != -5)
                throw new BadContract("contains expects a dictionary");
            Expect(",");
            string index = Number();
            Expect(")");
            safe.Add($"(>= {dictionary.Text}len 0)");
            safe.Add($"(and (<= (- 2147483648) {index}) (<= {index} 2147483647))");
            return new($"({dictionary.Text}has {index})",0);
        }
        if (bound.TryGetValue(part,out var variable)) return variable;
        if (part == "old" && Current == "(")
        {
            if (inOld || !names.ContainsKey("@#entry")) throw new BadContract("old requires an entry snapshot");
            Take();
            inOld = true;
            var saved = Expression();
            Expect(")");
            inOld = false;
            return saved;
        }
        string key = inOld ? "@" + part : part;
        if (names.TryGetValue(key, out var symbol))
        {
            if (symbol.Width is -2 or -4 or -5) return ArrayTerm(symbol.Text, symbol.Width);
            if (symbol.Width == -3 && Current.StartsWith('.'))
            {
                string field = key + Take();
                if (!names.TryGetValue(field,out var member)) throw new BadContract($"Unknown field {field}");
                safe.Add($"(distinct {symbol.Text} #x00000000)");
                return member;
            }
            return symbol;
        }
        if (part.Contains('.'))
        {
            if (integer) throw new Unsupported("Use Int32 limits in integer proof");
            var (width, signed) = part.Split('.')[0] switch
            {
                "byte" => (8, false), "sbyte" => (8, true), "short" => (16, true),
                "ushort" or "char" => (16, false), "uint" => (32, false),
                "long" => (64, true), "ulong" => (64, false),
                _ => throw new BadContract("Unknown type limit")
            };
            bool min = part.EndsWith(".MinValue", StringComparison.Ordinal);
            ulong sign = 1UL << (width-1);
            ulong bits = min ? (signed ? sign : 0) : (signed ? sign-1 : ulong.MaxValue >> (64-width));
            return Primitive.Number($"(_ bv{bits} {width})", width, !signed);
        }
        if (ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
        {
            if (integer) return new(value.ToString(CultureInfo.InvariantCulture),-1);
            int width = value > uint.MaxValue ? 65 : 33;
            return new($"(_ bv{value} {width})", width);
        }
        throw new BadContract($"Unknown name or invalid literal '{part}'");
    }
}
