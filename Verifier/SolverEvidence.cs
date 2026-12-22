using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniRattle.Verification;

internal static class SolverEvidence
{
    internal static void Save(string path,string content)
    {
        using var output = new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
        output.Write(content);
    }

    // Only the verifier's own one-assertion-per-line encoding reaches this code.
    internal static string[] Core(Report report, string query, int? obligation)
    {
        using var solver = new ProcessSession();
        solver.Write($"(set-option :timeout {Solver.TimeoutMs})");
        solver.Write("(set-option :produce-unsat-cores true)");
        var assertions = new List<string>();
        foreach (string line in query.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line == "(check-sat)") break;
            if (!line.StartsWith("(assert ",StringComparison.Ordinal)) { solver.Write(line); continue; }
            if (!line.EndsWith(')')) throw new InvalidDataException("Malformed assertion");
            string expression = line[8..^1];
            int index = assertions.Count;
            assertions.Add(report.AssertionLabels?.GetValueOrDefault(index) ?? expression);
            solver.Write($"(assert (! {expression} :named clause{index}))");
        }
        assertions[^1] = obligation is int n ? report.Obligations[n-1] : "at least one obligation fails";
        string result = solver.Query("(check-sat)");
        if (result != "unsat") throw new InvalidOperationException($"No unsat core for a {result} query");
        string response = solver.Query("(get-unsat-core)");
        if (!Regex.IsMatch(response, @"^\(clause\d+( clause\d+)*\)$"))
            throw new InvalidDataException("Unexpected unsat core");
        return response[1..^1].Split(' ').Select(key => assertions[int.Parse(key[6..])]).ToArray();
    }

    // Check the proof against the exact standalone query, never against a solver-supplied reference.
    internal static string Certify(string query, string directory, string? signature)
    {
        if (!File.Exists(signature)) throw new ArgumentException("Supply the trusted Cpc.eo signature with --signature or CSPROVE_CPC_SIGNATURE.");
        string destination = Path.GetFullPath(directory);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("Choose a new directory for the certificate.");
        string parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent,".csprove-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        string reference = Path.Combine(staging,"query.smt2");
        string proof = Path.Combine(staging,"proof.cpc");
        try
        {
            Save(reference,query);
            string output = Run("cvc5", query + "(get-proof)\n", "--lang=smt2", "--produce-proofs",
                "--proof-format-mode=cpc", "--proof-print-reference", "--no-proof-allow-trust",
                "--proof-granularity=dsl-rewrite", $"--tlimit-per={Solver.TimeoutMs}");
            string[] lines = output.Trim().ReplaceLineEndings("\n").Split('\n');
            if (lines.Length < 4 || lines[0] != "unsat" || lines[1] != "(" || lines[^1] != ")")
                throw new InvalidDataException("cvc5 did not produce an unsat CPC proof.");
            Save(proof,string.Join("\n",lines[2..^1])+"\n");
            var verdict = Run("ethos", "", "--include="+Path.GetFullPath(signature), "--reference="+reference,
                "--require-proof-of-false", proof);
            if (verdict.Trim() != "correct") throw new InvalidDataException($"Ethos did not accept the proof: {verdict.Trim()}");
            Directory.Move(staging,destination);
            return destination;
        }
        finally
        {
            // Only remove this invocation's private staging files.
            if (Directory.Exists(staging))
            {
                File.Delete(proof);
                File.Delete(reference);
                Directory.Delete(staging);
            }
        }
    }

    static string Run(string program,string input,params string[] args)
    {
        var info = new ProcessStartInfo(program) {
            UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var child = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {program}");
        void Stop()
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
        }
        async Task<string> ReadBounded(StreamReader source, int limit)
        {
            var data = new StringBuilder();
            var buffer = new char[8192];
            while (await source.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) is int n && n > 0)
            {
                if (data.Length + n > limit)
                {
                    Stop();
                    throw new InvalidDataException($"{program} output exceeds {limit} characters");
                }
                data.Append(buffer,0,n);
            }
            return data.ToString();
        }
        using var timer = new Timer(_ => Stop(), null, 30000, Timeout.Infinite);
        var errors = ReadBounded(child.StandardError,64 * 1024);
        var output = ReadBounded(child.StandardOutput,32 * 1024 * 1024);
        try
        {
            child.StandardInput.Write(input);
            child.StandardInput.Close();
            child.WaitForExit();
        }
        finally { Stop(); }
        var message = errors.GetAwaiter().GetResult();
        var text = output.GetAwaiter().GetResult();
        if (child.ExitCode != 0)
            throw new InvalidOperationException($"{program} failed ({child.ExitCode}): {(message.Length == 0 ? text : message).Trim()}");
        return text;
    }
}
