using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Launcher.Obfuscator.Passes;

namespace Launcher.Obfuscator;

internal static class DumpIl
{
    // Usage: --dump-il <typeName> <methodNameLengthOrSubstring> <asmPath>
    public static int Run(string typeFullName, string methodNameMatch, string asmPath)
    {
        using var module = ModuleDefinition.ReadModule(asmPath);
        foreach (var t in module.GetAllTypes())
        {
            if (t.FullName != typeFullName) continue;
            foreach (var m in t.Methods)
            {
                // Match by length-and-body-count "LEN:BODY", length (if numeric) or by name substring.
                bool match;
                if (methodNameMatch.Contains(':'))
                {
                    var parts = methodNameMatch.Split(':');
                    match = m.Name.Length == int.Parse(parts[0]) && m.HasBody && m.Body.Instructions.Count == int.Parse(parts[1]);
                }
                else if (int.TryParse(methodNameMatch, out var len)) match = m.Name.Length == len;
                else match = m.Name.Contains(methodNameMatch, StringComparison.Ordinal);
                if (!match || !m.HasBody) continue;

                var display = string.Concat(m.Name.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:X4}"));
                Console.WriteLine($"=== {display} (returns {m.ReturnType.FullName}, {m.Parameters.Count} params, {m.Body.Variables.Count} locals, eh={m.Body.ExceptionHandlers.Count}) ===");
                foreach (var ins in m.Body.Instructions)
                    Console.WriteLine($"  IL_{ins.Offset:X4}: {ins.OpCode.Name,-12} {FormatOperand(ins.Operand)}");
                if (m.Body.ExceptionHandlers.Count > 0)
                {
                    Console.WriteLine("  Exception handlers:");
                    foreach (var eh in m.Body.ExceptionHandlers)
                        Console.WriteLine($"    {eh.HandlerType}: try IL_{eh.TryStart.Offset:X4}-IL_{eh.TryEnd.Offset:X4}, handler IL_{eh.HandlerStart.Offset:X4}-IL_{eh.HandlerEnd.Offset:X4}");
                }
            }
            return 0;
        }
        Console.WriteLine($"Type {typeFullName} not found");
        return 1;
    }

    private static string FormatOperand(object? op) => op switch
    {
        null => "",
        Instruction t => $"IL_{t.Offset:X4}",
        Instruction[] arr => "[" + string.Join(", ", arr.Select(t => $"IL_{t.Offset:X4}")) + "]",
        FieldReference f => $"field {f.DeclaringType.Name}::{f.Name}",
        MethodReference mr => $"call {mr.DeclaringType.Name}::{mr.Name}",
        VariableDefinition v => $"loc {v.Index}",
        ParameterDefinition p => $"arg {p.Name}",
        string s => $"\"{s.Substring(0, Math.Min(40, s.Length))}\"",
        _ => op.ToString() ?? ""
    };
}
