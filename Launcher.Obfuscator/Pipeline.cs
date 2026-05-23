using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Launcher.Obfuscator.Passes;

namespace Launcher.Obfuscator;

internal sealed class Pipeline
{
    private readonly ObfuscationOptions _options;

    public Pipeline(ObfuscationOptions options) => _options = options;

    public void Run()
    {
        var input = Path.GetFullPath(_options.InputPath);
        if (!File.Exists(input))
            throw new FileNotFoundException($"Input not found: {input}");

        // Cecil can rewrite in place but it's safer to write to a temp file then move.
        var inputDir = Path.GetDirectoryName(input)!;
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(inputDir);
        var readParams = new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false, InMemory = true };

        using var module = ModuleDefinition.ReadModule(input, readParams);
        var assemblyName = module.Assembly.Name.Name;
        Log($"Obfuscating: {assemblyName}");

        if (_options.SkipAssemblies.Contains(assemblyName))
        {
            Log("  (skipped by --skip)");
            return;
        }

        // Idempotency: skip if we already obfuscated this assembly.
        const string SentinelKey = "Launcher.Obfuscator.Version";
        if (module.Assembly.CustomAttributes.Any(ca =>
            ca.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
            ca.ConstructorArguments.Count == 2 &&
            ca.ConstructorArguments[0].Value as string == SentinelKey))
        {
            Log("  (already obfuscated — skipping)");
            return;
        }

        var rng = new Random(unchecked(_options.Seed ^ StableHash(assemblyName)));
        var ctx = new ObfuscationContext(module, rng, _options);

        if (_options.DoStripDebug)
            new DebugMetadataStripPass(ctx).Run();
        if (_options.DoWrap)
            new MethodWrappingPass(ctx).Run();
        if (_options.DoInts)
            new IntegerMaskingPass(ctx).Run();
        if (_options.DoStrings)
            new StringEncryptionPass(ctx).Run();
        if (_options.DoStrings)
            new ConstStringScrubPass(ctx).Run();
        if (_options.DoResources)
            new ResourceEncryptionPass(ctx).Run();
        if (_options.DoVirtualize)
            new VirtualizationPass(ctx).Run();
        if (_options.DoJunk)
            new JunkControlFlowPass(ctx).Run();
        if (_options.DoFlatten)
            new ControlFlowFlatteningPass(ctx).Run();
        if (_options.DoRename && !Preservation.IsRenameSkippedAssembly(assemblyName))
            new RenamingPass(ctx).Run();

        // Force every method body to long-form branches. Integer masking and string encryption
        // insert bytes that can push short-form (sbyte-offset) branches out of range, and Cecil's
        // 0.11 writer does NOT auto-promote them — the operand truncates to garbage and the JIT
        // throws InvalidProgramException. SimplifyMacros converts every br.s/brtrue.s/... to its
        // 4-byte counterpart so the writer always has room.
        foreach (var type in module.GetAllTypes())
            foreach (var method in type.Methods)
                if (method.HasBody)
                    method.Body.SimplifyMacros();

        // Stamp sentinel.
        var asmMetaCtor = module.ImportReference(
            typeof(System.Reflection.AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) })!);
        var sentinel = new CustomAttribute(asmMetaCtor);
        sentinel.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, SentinelKey));
        sentinel.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "1"));
        module.Assembly.CustomAttributes.Add(sentinel);

        var output = Path.GetFullPath(_options.OutputPath);
        var tmp = output + ".obf.tmp";
        var writeParams = new WriterParameters { WriteSymbols = false };
        module.Write(tmp, writeParams);
        // Replace original.
        if (File.Exists(output)) File.Delete(output);
        File.Move(tmp, output);

        // Also delete its .pdb if present alongside the output (we stripped debug info).
        var pdb = Path.ChangeExtension(output, ".pdb");
        if (File.Exists(pdb)) File.Delete(pdb);

        Log($"  Wrote {output}");
    }

    private void Log(string s)
    {
        if (_options.Verbose) Console.WriteLine(s);
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h;
        }
    }
}
