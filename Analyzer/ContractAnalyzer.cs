using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using MiniRattle.Verification;

namespace CSProve;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ContractAnalyzer : DiagnosticAnalyzer
{
    static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Contracts", DiagnosticSeverity.Warning, true);

    static readonly DiagnosticDescriptor Syntax = Rule("CSP001", "Malformed contract");
    static readonly DiagnosticDescriptor Name = Rule("CSP002", "Unknown contract name");
    static readonly DiagnosticDescriptor Missing = Rule("CSP003", "Missing postcondition");
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Syntax, Name, Missing);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Check, SymbolKind.Method, SymbolKind.NamedType);
    }

    static void Check(SymbolAnalysisContext context)
    {
        var method = context.Symbol as IMethodSymbol;
        var type = method?.ContainingType ?? context.Symbol as INamedTypeSymbol;
        if (type == null) return;
        Location? requires = null;
        bool ensures = false, modifies = false;
        foreach (var attribute in context.Symbol.GetAttributes())
        {
            var kind = attribute.AttributeClass?.ToDisplayString();
            if (kind is not ("MiniRattle.RequiresAttribute" or "MiniRattle.EnsuresAttribute"
                or "MiniRattle.InvariantAttribute" or "MiniRattle.DecreasesAttribute" or "MiniRattle.ModifiesAttribute")) continue;
            var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation();
            if (location == null) continue;
            if (kind == "MiniRattle.ModifiesAttribute") { modifies = true; continue; }
            bool post = kind == "MiniRattle.EnsuresAttribute";
            ensures |= post;
            if (kind == "MiniRattle.RequiresAttribute") requires ??= location;
            if (attribute.ConstructorArguments.Length != 1) continue;
            var expression = attribute.ConstructorArguments[0].Value as string;
            var error = Inspect(expression, method, type, post);
            if (error.HasValue)
                context.ReportDiagnostic(error.Value.Rule == Syntax
                    ? Diagnostic.Create(Syntax, location, error.Value.Message)
                    : Diagnostic.Create(Name, location, error.Value.Message));
        }
        if (requires != null && !ensures && !modifies && method is { IsStatic: true }
            && !method.Parameters.Any(p => p.Type.TypeKind == TypeKind.Class))
            context.ReportDiagnostic(Diagnostic.Create(Missing, requires, "Add an Ensures attribute to this static method"));
    }

    // Only check unambiguous lexical and scope errors. Proof and type checking run on the compiled assembly.
    static (DiagnosticDescriptor Rule, string Message)? Inspect(string? text, IMethodSymbol? method,
        INamedTypeSymbol type, bool post)
    {
        if (string.IsNullOrWhiteSpace(text)) return (Syntax, "Expected a contract expression");
        string input = text!.Trim();
        if (input.Length > 2048) return (Syntax, "Contract exceeds 2048 characters");
        var tokens = new List<string>();
        var stack = new Stack<string>();
        for (int i = 0; i < input.Length;)
        {
            var match = ContractLexer.Token.Match(input, i);
            if (!match.Success) return (Syntax, $"Unexpected token at column {i + 1}");
            var token = match.Groups[1].Value;
            if (token is "(" or "[") stack.Push(token == "(" ? ")" : "]");
            if (token is ")" or "]" && (stack.Count == 0 || stack.Pop() != token))
                return (Syntax, $"Unexpected '{token}'");
            tokens.Add(token);
            if (tokens.Count > 256) return (Syntax, "Contract exceeds 256 tokens");
            i += match.Length;
        }
        if (stack.Count > 0) return (Syntax, $"Missing '{stack.Peek()}'");
        var names = new HashSet<string> { "true", "false", "null", "implies", "contains", "factorial", "forall", "exists" };
        if (method?.IsStatic != true)
        {
            names.Add("this");
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
                if (!field.IsStatic) names.Add(field.Name);
        }
        if (method != null)
        {
            foreach (var parameter in method.Parameters) names.Add(parameter.Name);
            if (post && !method.ReturnsVoid) names.Add("result");
            if (post) names.Add("old");
        }
        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i];
            if (token is "forall" or "exists" && i + 2 < tokens.Count && tokens[i + 1] == "(")
                names.Add(tokens[i + 2]);
            if ((char.IsLetter(token[0]) || token[0] == '_') && !token.Contains(".") && !names.Contains(token))
                return (Name, $"Unknown contract name '{token}'");
        }
        return null;
    }
}
