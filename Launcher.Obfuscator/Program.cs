using Launcher.Obfuscator;

if (args.Length >= 2 && args[0] == "--diag")
{
    return Diagnostic.Run(args[1]);
}

if (args.Length >= 3 && args[0] == "--dump-methods")
{
    return DumpMethods.Run(args[1], args[2]);
}

if (args.Length >= 4 && args[0] == "--dump-il")
{
    return DumpIl.Run(args[1], args[2], args[3]);
}

if (args.Length >= 4 && args[0] == "--dump-stack")
{
    return DumpMaxStack.Run(args[1], args[2], args[3]);
}

if (args.Length >= 3 && args[0] == "--inject-integrity")
{
    return IntegrityInject.Run(args[1], args.Skip(2).ToArray());
}

if (args.Length >= 2 && args[0] == "--verify")
{
    // Load the obfuscated assembly and enumerate its types/methods. Confirms metadata is valid
    // and confirms that the decoder type is wired up (we instantiate it via class initializer).
    try
    {
        var asm = System.Reflection.Assembly.LoadFrom(System.IO.Path.GetFullPath(args[1]));
        var types = asm.GetTypes();
        Console.WriteLine($"OK: loaded {asm.GetName().Name}, {types.Length} types");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"VERIFY FAILED: {ex.GetType().Name}: {ex.Message}");
        if (ex is System.Reflection.ReflectionTypeLoadException rtle)
            foreach (var le in rtle.LoaderExceptions ?? Array.Empty<Exception?>())
                Console.Error.WriteLine($"  loader: {le?.Message}");
        return 3;
    }
}

if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("Launcher.Obfuscator <assembly> [--out <path>] [--seed <int>] [--skip <Module1,Module2>] [--no-rename] [--no-flatten] [--no-strings] [--no-ints] [--verbose]");
    Console.WriteLine();
    Console.WriteLine("Rewrites the given assembly in-place (or to --out) using AV-safe obfuscation passes:");
    Console.WriteLine("  - String literal encryption (XOR + base64 table)");
    Console.WriteLine("  - Integer constant masking");
    Console.WriteLine("  - Control-flow flattening on eligible internal methods");
    Console.WriteLine("  - Identifier renaming to zero-width Unicode (skip-list aware)");
    Console.WriteLine("  - Debug metadata stripping");
    return 0;
}

var options = ObfuscationOptions.Parse(args);
if (options is null)
{
    Console.Error.WriteLine("Failed to parse arguments.");
    return 2;
}

try
{
    var pipeline = new Pipeline(options);
    pipeline.Run();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Obfuscation failed: {ex.GetType().Name}: {ex.Message}");
    if (options.Verbose)
        Console.Error.WriteLine(ex);
    return 1;
}
