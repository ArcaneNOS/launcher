using Mono.Cecil;
using Mono.Cecil.Rocks;
using Launcher.Obfuscator.Passes;

namespace Launcher.Obfuscator;

internal static class DumpMethods
{
    public static int Run(string typeFullName, string asmPath)
    {
        using var module = ModuleDefinition.ReadModule(asmPath);
        foreach (var t in module.GetAllTypes())
        {
            if (t.FullName == typeFullName)
            {
                foreach (var m in t.Methods)
                {
                    var bodySize = m.HasBody ? m.Body.Instructions.Count : 0;
                    var ehCount = m.HasBody ? m.Body.ExceptionHandlers.Count : 0;
                    // Render the name with unicode codepoints as \uXXXX
                    var displayName = string.Concat(m.Name.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:X4}"));
                    Console.WriteLine($"{m.Name.Length,4} chars  bodyIns={bodySize,3} eh={ehCount}  {displayName}");
                }
                return 0;
            }
        }
        Console.WriteLine($"Type {typeFullName} not found");
        return 1;
    }
}
