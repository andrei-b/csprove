using System.Globalization;
using System.Numerics;
using Mono.Cecil.Cil;
using CSProve.Runtime;
using MiniRattle.Verification;

// Parse only the contract language. No C# source evaluation or user method calls.
internal sealed partial class Weaver
{
    enum Kind { Number, Boolean, Array, Null }
    sealed record Expr(Kind Type, Action Emit)
    {
        public Expr As(Kind expected) => Type == expected ? this : throw new FormatException($"Expected {expected}");
    }

    readonly Dictionary<string, VariableDefinition> indices = [];
    readonly List<string> tokens = [];
    int position;
    bool inOld;
    string Current => tokens[position];
    string Take() => Current != "" ? tokens[position++] : throw new FormatException("Incomplete expression");
    void Expect(string token)
    {
        if (Take() != token) throw new FormatException($"Expected {token}");
    }

    Expr Parse(string text)
    {
        tokens.Clear();
        position = 0;
        text = text.Trim();
        for (int i = 0; i < text.Length;)
        {
            var match = ContractLexer.Token.Match(text, i);
            if (!match.Success || tokens.Count >= 512) throw new FormatException("Invalid or oversized contract");
            tokens.Add(match.Groups[1].Value);
            i += match.Length;
        }
        tokens.Add("");
        var predicate = Expression().As(Kind.Boolean);
        if (Current != "") throw new FormatException($"Unexpected token {Current}");
        return predicate;
    }

    static int Priority(string op) => op switch {
        "implies" => 1, "||" => 2, "&&" => 3, "==" or "!=" => 4,
        "<" or "<=" or ">" or ">=" => 5, "+" or "-" => 6, "*" => 7, _ => 0
    };

    Expr Expression(int min = 1)
    {
        Expr left = Atom();
        while (Priority(Current) >= min)
        {
            var op = Take();
            left = Binary(left, op, Expression(Priority(op) + (op == "implies" ? 0 : 1)));
        }
        return left;
    }

    void Number(long n)
    {
        il.Emit(OpCodes.Ldc_I8, n);
        ConvertNumber(typeof(long));
    }

    void MathOp(string name, int arity = 2) => il.Emit(OpCodes.Call, module.ImportReference(
        typeof(BigInteger).GetMethod("op_" + name, Enumerable.Repeat(typeof(BigInteger), arity).ToArray())!));

    Expr Atom()
    {
        var token = Take();
        if (token is "(" or "old")
        {
            bool previous = inOld;
            if (token == "old")
            {
                if (inOld || phase != nameof(RuntimeContract.Ensure)) throw new FormatException("Invalid old");
                Expect("(");
                inOld = true;
            }
            var sub = Expression();
            Expect(")");
            inOld = previous;
            return sub;
        }
        if (token == "null") return new(Kind.Null, () => il.Emit(OpCodes.Ldnull));
        if (token is "true" or "false")
            return new(Kind.Boolean, () => il.Emit(token == "true" ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
        if (token is "!" or "-")
        {
            var operand = Atom().As(token == "!" ? Kind.Boolean : Kind.Number);
            return new(operand.Type, () => {
                operand.Emit();
                if (token == "-") MathOp("UnaryNegation", 1);
                else { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); }
            });
        }
        if (token is "forall" or "exists") return Quantifier(token == "forall");
        if (indices.TryGetValue(token, out var index))
            return new(Kind.Number, () => il.Emit(OpCodes.Ldloc, index));
        if (token is "int.MaxValue" or "int.MinValue" or "long.MaxValue" or "long.MinValue")
            return new(Kind.Number, () => Number(token switch {
                "int.MaxValue" => int.MaxValue, "int.MinValue" => int.MinValue,
                "long.MaxValue" => long.MaxValue, _ => long.MinValue }));
        if (long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            return new(Kind.Number, () => Number(n));
        var symbol = Symbol(token, inOld);
        if (symbol.Type != Kind.Array || Current is not ("[" or ".Length")) return symbol;
        Expr? subscript = null;
        if (Take() == "[")
        {
            subscript = Expression().As(Kind.Number);
            Expect("]");
        }
        return new(Kind.Number, () => {
            symbol.Emit();
            subscript?.Emit();
            il.Emit(OpCodes.Ldloca, defined);
            il.Emit(OpCodes.Call, module.ImportReference(typeof(ContractArray).GetMethod(
                subscript == null ? "Length" : "Read")!));
        });
    }

    Expr Binary(Expr left, string op, Expr right)
    {
        if (op is "&&" or "||" or "implies")
        {
            left.As(Kind.Boolean);
            right.As(Kind.Boolean);
            return new(Kind.Boolean, () => {
                var skip = il.Create(op == "&&" ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
                var end = il.Create(OpCodes.Nop);
                left.Emit();
                il.Emit(op == "||" ? OpCodes.Brtrue : OpCodes.Brfalse, skip);
                right.Emit();
                il.Emit(OpCodes.Br, end);
                il.Append(skip);
                il.Append(end);
            });
        }
        if ((op is "==" or "!=") && (left.Type, right.Type) is
            (Kind.Boolean, Kind.Boolean) or (Kind.Array, Kind.Null) or (Kind.Null, Kind.Array))
            return new(Kind.Boolean, () => {
                left.Emit(); right.Emit();
                il.Emit(OpCodes.Ceq);
                if (op == "!=") { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); }
            });
        left.As(Kind.Number);
        right.As(Kind.Number);
        return new(op is "+" or "-" or "*" ? Kind.Number : Kind.Boolean, () => {
            left.Emit(); right.Emit();
            MathOp(op switch {
                "+" => "Addition", "-" => "Subtraction", "*" => "Multiply",
                "==" => "Equality", "!=" => "Inequality", "<" => "LessThan", ">" => "GreaterThan",
                "<=" => "LessThanOrEqual", ">=" => "GreaterThanOrEqual", _ => throw new FormatException(op)
            });
        });
    }

    Expr Quantifier(bool all)
    {
        Expect("(");
        string name = Take();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z_0-9]*$") ||
            name is "true" or "false" or "null" or "result" or "old" or "forall" or "exists" ||
            method.Parameters.Any(p => p.Name == name) || method.DeclaringType.Fields.Any(f => f.Name == name) ||
            indices.ContainsKey(name)) throw new FormatException("Expected a fresh quantifier variable");
        Expect(",");
        var lo = Expression().As(Kind.Number);
        Expect(",");
        var hi = Expression().As(Kind.Number);
        Expect(",");
        var number = module.ImportReference(typeof(BigInteger));
        var index = indices[name] = Local(number);
        var limit = Local(number);
        var value = Local(module.TypeSystem.Boolean);
        var body = Expression().As(Kind.Boolean);
        indices.Remove(name);
        Expect(")");
        return new(Kind.Boolean, () => {
            lo.Emit(); il.Emit(OpCodes.Stloc, index);
            hi.Emit(); il.Emit(OpCodes.Stloc, limit);
            il.Emit(all ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Stloc, value);
            var test = il.Create(OpCodes.Ldloc, index);
            var done = il.Create(OpCodes.Ldloc, value);
            il.Append(test);
            il.Emit(OpCodes.Ldloc, limit);
            MathOp("LessThan");
            il.Emit(OpCodes.Brfalse, done);
            // Even exists must check that every predicate read is defined.
            body.Emit();
            il.Emit(OpCodes.Ldloc, value);
            il.Emit(all ? OpCodes.And : OpCodes.Or);
            il.Emit(OpCodes.Stloc, value);
            il.Emit(OpCodes.Ldloc, index);
            Number(1);
            MathOp("Addition");
            il.Emit(OpCodes.Stloc, index);
            il.Emit(OpCodes.Br, test);
            il.Append(done);
        });
    }
}
