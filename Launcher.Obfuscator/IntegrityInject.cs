using System.Security.Cryptography;
using Mono.Cecil;
using Launcher.Obfuscator.Passes;

namespace Launcher.Obfuscator;

/// <summary>
/// Post-obfuscation step that patches <c>Launcher.App.dll</c> to verify the SHA-256
/// hash of each sibling assembly when the module loads.
///
/// Expected CLI invocation (wired up by <c>Program.cs</c>):
/// <code>
///   dotnet Launcher.Obfuscator.dll --inject-integrity &lt;launcher.app.dll&gt; &lt;other.dll&gt; [...]
/// </code>
/// The first positional argument is the path to the assembly being patched. Each
/// remaining argument is a sibling DLL whose post-obfuscation SHA-256 hash is computed
/// and baked into the patched assembly.
/// </summary>
internal static class IntegrityInject
{
    /// <summary>
    /// Runs the integrity injection.
    /// </summary>
    /// <param name="launcherAppPath">
    /// Path to the launcher entry-point assembly to patch (typically
    /// <c>Launcher.App.dll</c>).
    /// </param>
    /// <param name="otherDllPaths">
    /// Paths to the sibling assemblies whose hashes the patched assembly will verify
    /// at startup. The file name (not the full path) is what gets baked into the
    /// generated code, and the patched assembly must be deployed alongside these
    /// files for the check to succeed.
    /// </param>
    /// <returns>Process exit code: 0 on success, non-zero on failure.</returns>
    public static int Run(string launcherAppPath, string[] otherDllPaths)
    {
        if (string.IsNullOrEmpty(launcherAppPath))
        {
            Console.Error.WriteLine("inject-integrity: missing launcher assembly path.");
            return 2;
        }
        if (otherDllPaths is null || otherDllPaths.Length == 0)
        {
            Console.Error.WriteLine("inject-integrity: at least one sibling DLL must be specified.");
            return 2;
        }

        var fullLauncherPath = Path.GetFullPath(launcherAppPath);
        if (!File.Exists(fullLauncherPath))
        {
            Console.Error.WriteLine($"inject-integrity: not found: {fullLauncherPath}");
            return 2;
        }

        // 1. Hash every sibling DLL.
        var entries = new List<(string fileName, byte[] expectedHash)>(otherDllPaths.Length);
        foreach (var raw in otherDllPaths)
        {
            var full = Path.GetFullPath(raw);
            if (!File.Exists(full))
            {
                Console.Error.WriteLine($"inject-integrity: sibling not found: {full}");
                return 2;
            }
            var fileName = Path.GetFileName(full);
            byte[] hash = SHA256.HashData(File.ReadAllBytes(full));
            entries.Add((fileName, hash));
        }

        // 2. Load the launcher assembly via Cecil.
        var inputDir = Path.GetDirectoryName(fullLauncherPath)!;
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(inputDir);
        var readParams = new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadWrite = false,
            InMemory = true,
        };

        using var module = ModuleDefinition.ReadModule(fullLauncherPath, readParams);

        // 3. Inject the check.
        IntegrityCheckPass.InjectInto(module, entries);

        // 4. Write back to disk via temp + move.
        var tmp = fullLauncherPath + ".integ.tmp";
        module.Write(tmp, new WriterParameters { WriteSymbols = false });
        if (File.Exists(fullLauncherPath)) File.Delete(fullLauncherPath);
        File.Move(tmp, fullLauncherPath);

        var pdb = Path.ChangeExtension(fullLauncherPath, ".pdb");
        if (File.Exists(pdb)) File.Delete(pdb);

        Console.WriteLine($"inject-integrity: patched {fullLauncherPath} with {entries.Count} entr{(entries.Count == 1 ? "y" : "ies")}.");
        return 0;
    }
}
