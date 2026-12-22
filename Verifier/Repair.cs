using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace MiniRattle.Verification;

public sealed record RepairTrial(string Rule, string Expression, string Status, string Detail,
    Dictionary<string,object>? Inputs = null, object? Result = null);
public sealed record RepairReport(string Signature, string Status, string Diagnosis, Report Original,
    string? File = null, int? Line = null, string? Expression = null, string? SourceHash = null,
    List<RepairTrial>? Trials = null, string? Replacement = null, string? Backup = null);

internal static class RepairEngine
{
    // Prove both implementations agree wherever the old implementation returned normally
    // and satisfied every declared postcondition. The new implementation has a separate
    // total-correctness proof. Never constrain that proof to only the old success domain.
    static Report Preserve(MethodDefinition before, MethodDefinition after, Report original)
    {
        var f = new Formula { Returns = [] };
        var names = before.Parameters.ToDictionary(p => p.Name,p => $"a{p.Index}");
        foreach (var p in before.Parameters) f.Input(names[p.Name],p.ParameterType.MetadataType);
        foreach (var pre in original.Requires) f.Assume(Specification.Parse(pre,before.Environment(names)));
        Report NoCalls(MethodReference _) => throw new Unsupported("Calls outside the scalar repair model");
        new Interpreter(before,f,names,original.Ensures,NoCalls,[]).Run();
        var previous = f.Returns;
        var valid = f.Bind($"(not (or {string.Join(" ",f.Checks.Select(c => c.Failure))}))",true);
        f.Checks.Clear();
        f.Returns = [];
        new Interpreter(after,f,names,[],NoCalls,[]).Run();
        if (previous.Count == 0 || f.Returns.Count == 0) throw new Unsupported("Missing return path");
        foreach (var a in previous)
            foreach (var b in f.Returns)
                f.Check($"(and {valid} {a.Path} {b.Path})",$"(distinct {a.Value} {b.Value})",
                    "Changes a previously correct result",b.Value);
        return f.Solve(original.Method,before,names,null);
    }

    static string Diagnosis(Report r)
    {
        if (r.Status != "FAILED") return $"No concrete failure to repair ({r.Status})";
        if (r.Bounds != null) return $"Index {r.Bounds.Index} outside {r.Bounds.Parameter} of length {r.Bounds.Length}";
        if (r.Detail.Contains("OverflowException")) return "Checked arithmetic overflows";
        if (r.Detail.Contains("NullReferenceException")) return "A dereference can receive null";
        if (r.Detail.Contains("outside Modifies")) return "Write outside the permitted field set";
        if (r.Detail.Contains(" invariant ")) return "The object can leave the method in an invalid state";
        if (r.Detail.Contains(" requires ")) return "A callee precondition is violated";
        return $"Contract violation at {r.Detail}";
    }

    static IEnumerable<(string Rule,string Expression)> Mutations(ExpressionSyntax original, Report r)
    {
        string source = original.ToString();
        if (r.ReturnType == "System.Boolean") yield return ("negate predicate",$"!({source})");
        foreach (var b in original.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>())
        {
            string? op = b.Kind() switch {
                GreaterThanExpression => ">=", GreaterThanOrEqualExpression => ">",
                LessThanExpression => "<=", LessThanOrEqualExpression => "<",
                EqualsExpression => "!=", NotEqualsExpression => "!=",
                AddExpression => "-", SubtractExpression => "+",
                LogicalAndExpression => "||", LogicalOrExpression => "&&", _ => null };
            string x = b.Left.ToString(), y = b.Right.ToString();
            if (b.IsKind(SubtractExpression) && r.ReturnType=="System.Int32")
                yield return ("floor subtraction at zero",$"{y} > {x} ? 0 : {source}");
            if (b.IsKind(AddExpression) && r.ReturnType=="System.Int64" && r.ParameterTypes.All(t=>t=="System.Int32"))
                yield return ("widen before addition",$"(long)({x}) + {y}");
            if (b.IsKind(AddExpression) && y=="1" && r.Parameters.Length==2 && r.Parameters[0]==x)
                yield return ("wrap at upper bound",$"{x} == {r.Parameters[1]} - 1 ? 0 : {source}");
            if (b.IsKind(DivideExpression) && int.TryParse(y,out int divisor) && divisor>1)
                yield return ("round up without adding to dividend",$"{x} == 0 ? 0 : 1 + ({x} - 1) / {y}");
            if (b.IsKind(MultiplyExpression) && int.TryParse(y,out int scale) && scale>1 && r.ReturnType=="System.Int32")
                yield return ("saturate multiplication",$"{x} > int.MaxValue / {y} ? int.MaxValue : {source}");
            if (op != null)
            {
                int offset = b.OperatorToken.SpanStart - original.SpanStart;
                yield return ("replace operator",source.Remove(offset,b.OperatorToken.Span.Length).Insert(offset,op));
            }
        }
        foreach (var p in r.Parameters)
            if (r.Inputs?.TryGetValue(p,out int n)==true && n==int.MinValue && r.ReturnType=="System.Int32")
                yield return ("handle minimum integer",$"{p} == int.MinValue ? int.MaxValue : {source}");
    }

    // Only simple expression syntax can cross the agent boundary. No directives, comments,
    // invocations, assignments, member traversal, user-defined types or additional declarations.
    static bool Allowed(ExpressionSyntax expr, string[] parameters)
    {
        if (expr.ContainsDiagnostics || expr.DescendantTrivia().Any(t=>!t.IsKind(WhitespaceTrivia))) return false;
        foreach (var node in expr.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case LiteralExpressionSyntax l when l.IsKind(NumericLiteralExpression) || l.IsKind(TrueLiteralExpression) || l.IsKind(FalseLiteralExpression): break;
                case IdentifierNameSyntax id when parameters.Contains(id.Identifier.Text) || id.Parent is MemberAccessExpressionSyntax: break;
                case MemberAccessExpressionSyntax m when m.Expression is PredefinedTypeSyntax && m.Name.ToString() is "MaxValue" or "MinValue": break;
                case PredefinedTypeSyntax t when t.Keyword.Kind() is IntKeyword or LongKeyword or UIntKeyword or ULongKeyword or ByteKeyword or ShortKeyword or BoolKeyword: break;
                case CastExpressionSyntax c when c.Type is PredefinedTypeSyntax: break;
                case PrefixUnaryExpressionSyntax u when u.Kind() is UnaryMinusExpression or UnaryPlusExpression or LogicalNotExpression or BitwiseNotExpression: break;
                case BinaryExpressionSyntax:
                case ConditionalExpressionSyntax:
                case CheckedExpressionSyntax:
                case ParenthesizedExpressionSyntax: break;
                default: return false;
            }
        }
        return true;
    }

    static readonly Lazy<MetadataReference[]> Framework = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray());

    public static RepairReport Repair(string file,string method,string sources,string? replacement = null,
        bool diagnose = false,bool apply = false)
    {
        if (apply && (diagnose || replacement == null))
            throw new ArgumentException("Apply requires an explicit replacement expression.");
        using var module = Checker.Open(file);
        var original = Checker.Analyze(module,method).SingleOrDefault()
            ?? throw new ArgumentException("Select one contract method, using its full signature if overloaded.");
        var response = new RepairReport(original.Signature,"NOT_APPLICABLE",Diagnosis(original),original);
        if (original.Status != "FAILED") return response;
        var target = module.GetTypes().SelectMany(t=>t.Methods).Single(m=>m.FullName==original.Signature);
        if (!target.IsStatic || original.Loops.Length!=0 || original.Dependencies.Length!=0 ||
            target.Parameters.Any(p=>p.ParameterType.IsArray || p.ParameterType.MetadataType==MetadataType.Class))
            return response with { Status="UNSUPPORTED", Diagnosis=response.Diagnosis+"; requires a pure static scalar method" };
        var point = target.DebugInformation.SequencePoints.FirstOrDefault(x=>!x.IsHidden)
            ?? throw new ArgumentException("Repair needs matching portable PDB sequence points.");
        var basename = Path.GetFileName(point.Document.Url.Replace((char)92,'/'));
        if (!basename.EndsWith(".cs",StringComparison.OrdinalIgnoreCase) || basename.Contains(':'))
            throw new ArgumentException("Invalid source document");
        string path = Path.Combine(Path.GetFullPath(sources),basename);
        if (new FileInfo(path).LinkTarget != null) throw new ArgumentException("Use a regular source file.");
        byte[] raw = File.ReadAllBytes(path);
        if (!SHA256.HashData(raw).SequenceEqual(point.Document.Hash))
            throw new ArgumentException("Source checksum differs from the PDB. Rebuild before repair.");
        bool bom = raw.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string text = new UTF8Encoding(false,true).GetString(raw,bom ? 3 : 0,raw.Length-(bom ? 3 : 0));
        var tree = CSharpSyntaxTree.ParseText(text,new CSharpParseOptions(LanguageVersion.CSharp12),path);
        var root = tree.GetRoot();
        if (root.ContainsDirectives) throw new ArgumentException("Conditional source and directives are unsupported.");
        var declaration = root.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(m=>
            m.Identifier.ValueText == target.Name && m.Span.Contains(tree.GetText().Lines[point.StartLine-1].Start + point.StartColumn-1));
        if (declaration?.ExpressionBody?.Expression is not {} expression)
            return response with { Status="UNSUPPORTED",Diagnosis=response.Diagnosis+"; requires an expression body" };
        var trials = new List<RepairTrial>();
        response = response with { File=basename,Line=point.StartLine,Expression=expression.ToString(),
            SourceHash=Convert.ToHexString(point.Document.Hash),Trials=trials,Status="DIAGNOSED" };
        if (diagnose) return response;
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel:OptimizationLevel.Release,nullableContextOptions:NullableContextOptions.Enable);
        var refs = Framework.Value.Concat(new MetadataReference[] {
            MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"MiniRattle.Contracts.dll")),
            MetadataReference.CreateFromFile(Path.GetFullPath(file)) });
        // A consumer can use both public APIs alongside its contract methods.
        foreach (var name in new[] { "CSProve.Verification", "CSProve.Runtime" })
        {
            var api = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, name + ".dll");
            if (module.AssemblyReferences.Any(r => r.Name == name) && File.Exists(api))
                refs = refs.Append(MetadataReference.CreateFromFile(api));
        }
        var compilation = CSharpCompilation.Create("RepairPreview",references:refs,options:options)
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText("global using System;"));
        IEnumerable<(string Rule,string Expression)> choices = replacement==null
            ? Mutations(expression,original) : [("submitted",replacement)];
        foreach (var (rule,source) in choices.DistinctBy(x=>x.Expression).Take(12))
        {
            void Reject(string status,string detail,Report? r=null) =>
                trials.Add(new(rule,source,status,detail,r?.Values,r?.ReturnValue));
            if (string.IsNullOrWhiteSpace(source) || source.Length>512 || source.Any(char.IsControl) ||
                !Allowed(SyntaxFactory.ParseExpression(source),original.Parameters))
            {
                Reject("INVALID","Only a single scalar C# expression over parameters is allowed");
                continue;
            }
            string edited = text.Remove(expression.SpanStart,expression.Span.Length).Insert(expression.SpanStart,source);
            var revised = tree.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(edited));
            var expected = root.ReplaceNode(expression,SyntaxFactory.ParseExpression(source));
            if (!expected.IsEquivalentTo(revised.GetRoot(),topLevel:false))
            {
                Reject("INVALID","Edit must change only the selected expression");
                continue;
            }
            using var image = new MemoryStream();
            var emit = compilation.AddSyntaxTrees(revised).Emit(image);
            if (!emit.Success)
            {
                Reject("COMPILE_ERROR",emit.Diagnostics.First(d=>d.Severity==DiagnosticSeverity.Error).GetMessage());
                continue;
            }
            image.Position=0;
            using var preview = ModuleDefinition.ReadModule(image);
            var after = Checker.Analyze(preview,original.Signature).SingleOrDefault();
            if (after == null || !after.Requires.SequenceEqual(original.Requires) ||
                !after.Ensures.SequenceEqual(original.Ensures) || !after.Parameters.SequenceEqual(original.Parameters))
            {
                Reject("INVALID","Signature or contract mismatch");
                continue;
            }
            if (after.Status!="PROVED") { Reject(after.Status,after.Detail,after); continue; }
            var changed = preview.GetTypes().SelectMany(t=>t.Methods).Single(m=>m.FullName==original.Signature);
            Report agreement;
            try { agreement=Preserve(target,changed,original); }
            catch (Unsupported e) { Reject("UNKNOWN",e.Message); continue; }
            if (agreement.Status!="PROVED") { Reject("REGRESSION",agreement.Detail,agreement); continue; }
            trials.Add(new(rule,source,"PROVED","Original contract and preservation of previously valid results proved"));
            response = response with { Status="VERIFIED",Replacement=source };
            if (apply)
            {
                if (!File.ReadAllBytes(path).SequenceEqual(raw)) throw new IOException("Source changed during verification");
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
                try
                {
                    File.WriteAllText(temp,edited,new UTF8Encoding(bom));
                    File.Replace(temp,path,backup);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                response = response with { Status="APPLIED",Backup=Path.GetFileName(backup) };
            }
            return response;
        }
        return response with { Status="NO_VERIFIED_REPAIR" };
    }
}
