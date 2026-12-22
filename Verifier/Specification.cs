using System.Text.RegularExpressions;
using System.Globalization;

namespace MiniRattle.Verification;

internal sealed class Unsupported(string message) : Exception(message);
internal sealed class BadContract(string message) : Exception(message);

// Width -1 denotes a mathematical integer, zero a Boolean. Specification arithmetic grows its signed width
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
internal sealed class Specification
{
    static readonly Regex Token = new(
        @"\G\s*((?:sbyte|byte|short|ushort|char|int|uint|long|ulong)\.(?:MaxValue|MinValue)|[A-Za-z_][A-Za-z_0-9]*|[0-9]+|==|!=|<=|>=|&&|\|\||[()!+*<>-])",
        RegexOptions.CultureInvariant);
    readonly List<string> tokens = [];
    readonly IReadOnlyDictionary<string,Term> names;
    bool integer;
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
            Match match = Token.Match(text, i);
            if (!match.Success) throw new BadContract($"Unexpected token at column {i + 1}");
            tokens.Add(match.Groups[1].Value);
            if (tokens.Count > 256) throw new Unsupported("Too many tokens");
            i += match.Length;
        }
        tokens.Add("<end>");
    }

    internal static string Parse(string text, IReadOnlyDictionary<string,Term> names, bool integer = false) =>
        Read(text, names, true, integer).Text;

    internal static Term Read(string text, IReadOnlyDictionary<string,Term> names, bool predicate = false, bool integer = false)
    {
        try
        {
            var parser = new Specification(text, names) { integer = integer };
            var term = parser.Expression();
            if (predicate) term.Predicate();
            else if (term.Width == 0) throw new BadContract("Integer measure expected");
            if (parser.Current != "<end>") throw new BadContract($"Unexpected {parser.Current}");
            return term;
        }
        catch (BadContract e) { throw new BadContract($"{e.Message} in '{text}'"); }
    }

    static int Priority(string op) => op switch
    {
        "||" => 1, "&&" => 2, "==" or "!=" => 3,
        "<" or "<=" or ">" or ">=" => 4, "+" or "-" => 5, "*" => 6, _ => 0
    };

    Term Expression(int min = 1)
    {
        Term left = Atom();
        while (Priority(Current) >= min)
        {
            string op = Take();
            left = Term.Binary(op, left, Expression(Priority(op) + 1));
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
        if (names.TryGetValue(part, out var symbol)) return symbol;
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
