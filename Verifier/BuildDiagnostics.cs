using System.Text.Json;
using System.Globalization;
using Mono.Cecil;

namespace MiniRattle.Verification;

internal static class BuildDiagnostics
{
    internal static string? Location(MethodDefinition method, string detail)
    {
        if (!method.DebugInformation.HasSequencePoints) return null;
        var points = method.DebugInformation.SequencePoints.Where(p => !p.IsHidden);
        var point = points.FirstOrDefault();
        if (detail.StartsWith("IL_", StringComparison.Ordinal) &&
            int.TryParse(detail.Split(' ')[0].AsSpan(3), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out int offset))
            point = points.LastOrDefault(p => p.Offset <= offset) ?? point;
        return point == null ? null : $"{point.Document.Url}({point.StartLine},{point.StartColumn})";
    }

    public static void Write(string file, List<Report> reports)
    {
        string assembly = Path.GetFullPath(file);
        if (reports.Count == 0) Console.WriteLine($"{assembly}: error CSP100: No matching annotated methods");
        foreach (var r in reports)
        {
            if (r.Status == "PROVED") continue;
            var id = r.Status switch { "FAILED" => "CSP101", "INVALID" => "CSP102", _ => "CSP103" };
            string witness = r.LoopHead != null ? $" hypothetical loop head {JsonSerializer.Serialize(r.LoopHead)}"
                : r.Values != null ? $" inputs {JsonSerializer.Serialize(r.Values)}" : "";
            if (r.State != null) witness += $" state {JsonSerializer.Serialize(r.State)}";
            if (r.Bounds != null) witness += $" {r.Bounds.Parameter}[{r.Bounds.Index}] length {r.Bounds.Length}";
            var message = $"{r.SourceLocation ?? assembly}: error {id}: {r.Method} {r.Status} {r.Detail}{witness}";
            Console.WriteLine(message.ReplaceLineEndings(" "));
        }
        Console.WriteLine($"CSProve proved {reports.Count(r => r.Status == "PROVED")} of {reports.Count} methods.");
    }
}
