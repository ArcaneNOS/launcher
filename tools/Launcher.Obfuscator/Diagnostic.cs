// Quick diagnostic: dump metadata of an obfuscated assembly.
// Run with: dotnet run --project Launcher.Obfuscator -- --diag <path>
namespace Launcher.Obfuscator;

internal static class Diagnostic
{
    public static int Run(string path)
    {
        var asm = System.Reflection.Assembly.LoadFrom(System.IO.Path.GetFullPath(path));
        Console.WriteLine($"Assembly: {asm.GetName().Name}");
        Console.WriteLine($"Types:");
        int totalTypes = 0, renamedTypes = 0;
        int totalMethods = 0, renamedMethods = 0;
        foreach (var t in asm.GetTypes())
        {
            totalTypes++;
            var name = t.Name;
            bool isRenamed = name.Length > 4 && name.All(c => char.IsLetter(c)) && name.Any(c => c > 127);
            if (isRenamed) renamedTypes++;
            var display = new string(name.Select(c => c < 128 ? c : '?').ToArray());
            Console.WriteLine($"  [{(isRenamed ? "RENAMED" : "OK")}] {t.Namespace}.{display} ({name.Length} chars)");

            foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            {
                totalMethods++;
                bool mRenamed = m.Name.Any(c => c > 127);
                if (mRenamed) renamedMethods++;
            }
        }
        Console.WriteLine();
        Console.WriteLine($"Summary: {renamedTypes}/{totalTypes} types renamed, {renamedMethods}/{totalMethods} methods renamed.");
        return 0;
    }
}
