using CSProve.Runtime;
using Mono.Cecil;

if (args.Length != 2 || args.Contains("--help"))
{
    Console.WriteLine("Usage: csprove-instrument input.dll checked/input.dll");
    return args.Contains("--help") ? 0 : 2;
}

try
{
    var input = Path.GetFullPath(args[0]);
    var output = Path.GetFullPath(args[1]);
    var directory = Path.GetDirectoryName(output)!;
    if (string.Equals(directory, Path.GetDirectoryName(input), StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(input) != Path.GetFileName(output) || Path.GetExtension(output) != ".dll")
        throw new InvalidOperationException("Use the same DLL name in a separate output directory.");
    using var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(Path.GetDirectoryName(input)!);
    resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
    using var module = ModuleDefinition.ReadModule(input, new ReaderParameters {
        AssemblyResolver = resolver, ReadSymbols = File.Exists(Path.ChangeExtension(input, ".pdb"))
    });
    if (module.Assembly.Name.HasPublicKey || !module.Attributes.HasFlag(ModuleAttributes.ILOnly) ||
        module.Assembly.Modules.Count != 1)
        throw new NotSupportedException("Expected an unsigned single-module IL assembly.");
    if (module.Assembly.CustomAttributes.Any(a => a.AttributeType.FullName == typeof(InstrumentedAttribute).FullName))
        throw new InvalidOperationException("Assembly is already instrumented.");

    int count = 0;
    foreach (var type in module.GetTypes())
    {
        var invariants = Clauses(type, "Invariant");
        if (invariants.Length > 0 && (type.IsValueType || type.IsInterface || type.BaseType?.FullName != "System.Object"))
            throw new NotSupportedException($"Unsupported invariant type {type.FullName}");
        foreach (var method in type.Methods)
        {
            var requires = Clauses(method, "Requires");
            var ensures = Clauses(method, "Ensures");
            string[] inv = !method.IsStatic && (method.IsPublic || method.IsConstructor) ? invariants : [];
            if (requires.Length + ensures.Length + inv.Length == 0) continue;
            try { new Weaver(method).Rewrite(requires, ensures, inv); }
            catch (Exception ex) { throw new InvalidOperationException($"{method.FullName}: {ex.Message}", ex); }
            count++;
        }
    }
    if (count == 0) throw new InvalidOperationException("No runtime contracts found.");
    var marker = module.ImportReference(typeof(InstrumentedAttribute).GetConstructor(Type.EmptyTypes)!);
    module.Assembly.CustomAttributes.Add(new CustomAttribute(marker));

    // Complete validation and emission before publishing any output.
    Directory.CreateDirectory(directory);
    if (!module.HasSymbols && File.Exists(Path.ChangeExtension(output, ".pdb")))
        throw new InvalidOperationException("Output contains a stale PDB. Use a fresh output directory.");
    var staging = Directory.CreateDirectory(Path.Combine(directory, ".csprove-" + Guid.NewGuid()));
    var temp = Path.Combine(staging.FullName, Path.GetFileName(output));
    var symbols = Path.ChangeExtension(temp, ".pdb");
    try
    {
        module.Write(temp, new WriterParameters { WriteSymbols = module.HasSymbols });
        if (module.HasSymbols) File.Move(symbols, Path.ChangeExtension(output, ".pdb"), true);
        File.Move(temp, output, true);
    }
    finally { File.Delete(temp); File.Delete(symbols); staging.Delete(); }
    Console.WriteLine($"CSProve instrumented {count} methods in {output}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"error CSP200: {ex.Message}");
    return 2;
}

static string[] Clauses(ICustomAttributeProvider source, string kind) => source.CustomAttributes
    .Where(a => a.AttributeType.FullName == $"MiniRattle.{kind}Attribute")
    .Select(a => a.ConstructorArguments[0].Value as string ?? throw new FormatException("Expected a contract string."))
    .ToArray();
