using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator;

internal static class DumpMaxStack
{
    public static int Run(string typeFullName, string methodLength, string asmPath)
    {
        using var module = ModuleDefinition.ReadModule(asmPath);
        foreach (var t in module.GetAllTypes())
        {
            if (t.FullName != typeFullName) continue;
            int.TryParse(methodLength, out var len);
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                bool match = (len > 0 && m.Name.Length == len) || m.Name.Contains(methodLength, StringComparison.Ordinal);
                if (!match) continue;
                var display = string.Concat(m.Name.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:X4}"));
                Console.WriteLine($"{display}: MaxStackSize={m.Body.MaxStackSize}, InitLocals={m.Body.InitLocals}, CodeSize={m.Body.CodeSize}, Locals={m.Body.Variables.Count}");
            }
            return 0;
        }
        return 1;
    }
}
