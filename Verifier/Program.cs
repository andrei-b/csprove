using MiniRattle.Verification;
using System.Text.Json;

if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("Usage: Verifier assembly.dll [--method Namespace.Type.Method] [--json]");
    return args.Length == 0 ? 2 : 0;
}
string? method = null;
bool json = false, reuse = false;
for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--json") json = true;
    else if (args[i] == "--method" && i+1 < args.Length) method = args[++i];
    else if (args[i] == "--trusted-proof-keys") reuse = true;
    else { Console.Error.WriteLine($"Invalid option: {args[i]}"); return 2; }
}
try
{
    var reports = Checker.Verify(args[0], method, reuse ? JsonSerializer.Deserialize<HashSet<string>>(Console.ReadLine()!) : null);
    if (json) Console.WriteLine(JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
    else foreach (var r in reports)
    {
        Console.WriteLine($"{r.Status,-8} {r.Method}  {r.Detail}");
        if (r.Values is not null)
        {
            if (r.LoopHead != null)
            {
                Console.WriteLine("         hypothetical loop head " + string.Join(", ", r.LoopHead.Select(p => $"{p.Key}={p.Value}")));
                continue;
            }
            var values = r.Values.Select(p => $"{p.Key}={p.Value}");
            Console.WriteLine($"         {string.Join(", ", values)}" +
                (r.ReturnValue is {} n ? $" -> result={n}" : r.Detail.Contains("Exception") ? " -> throws" : ""));
        }
    }
    if (reports.Count == 0) { Console.Error.WriteLine("No matching annotated methods"); return 2; }
    if (reports.Any(r => r.Status is "UNKNOWN" or "INVALID")) return 2;
    return reports.Any(r => r.Status == "FAILED") ? 1 : 0;
}
catch (System.ComponentModel.Win32Exception e)
{
    Console.Error.WriteLine($"Cannot launch Z3. Check PATH. {e.Message}");
    return 2;
}
catch (Exception e) { Console.Error.WriteLine($"Verification error: {e.Message}"); return 2; }
