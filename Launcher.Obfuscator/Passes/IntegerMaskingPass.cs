using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Replaces a fraction of integer constants with XOR pairs: ldc.i4 N -> ldc.i4 (N^K); ldc.i4 K; xor.
/// </summary>
internal sealed class IntegerMaskingPass
{
    private readonly ObfuscationContext _ctx;
    private const double MaskProbability = 0.35;

    public IntegerMaskingPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                if (Preservation.IsCompilerGenerated(method)) continue;
                MaskInts(method);
            }
        }
    }

    private void MaskInts(MethodDefinition method)
    {
        var body = method.Body;
        var il = body.GetILProcessor();
        var instructions = body.Instructions;

        // Collect targets so we can skip masking instructions that are switch jump operands —
        // we don't want to redirect branch operands at all. By mutating the original instruction
        // in place (OpCode + Operand) and only inserting AFTER it, branch operands remain valid.
        for (int i = 0; i < instructions.Count; i++)
        {
            var ins = instructions[i];
            if (!IsInt32Constant(ins, out int value)) continue;
            if (_ctx.Rng.NextDouble() > MaskProbability) continue;

            var next = ins.Next;
            if (next != null && next.OpCode == OpCodes.Newarr) continue;

            int key = _ctx.Rng.Next();
            int xored = value ^ key;

            // Mutate ins in place — preserves branch targets that reference this instruction.
            ins.OpCode = OpCodes.Ldc_I4;
            ins.Operand = xored;

            var keyIns = il.Create(OpCodes.Ldc_I4, key);
            il.InsertAfter(ins, keyIns);
            il.InsertAfter(keyIns, il.Create(OpCodes.Xor));

            i += 2;
        }
    }

    private static bool IsInt32Constant(Instruction ins, out int value)
    {
        var op = ins.OpCode;
        if (op == OpCodes.Ldc_I4_M1) { value = -1; return true; }
        if (op == OpCodes.Ldc_I4_0) { value = 0; return true; }
        if (op == OpCodes.Ldc_I4_1) { value = 1; return true; }
        if (op == OpCodes.Ldc_I4_2) { value = 2; return true; }
        if (op == OpCodes.Ldc_I4_3) { value = 3; return true; }
        if (op == OpCodes.Ldc_I4_4) { value = 4; return true; }
        if (op == OpCodes.Ldc_I4_5) { value = 5; return true; }
        if (op == OpCodes.Ldc_I4_6) { value = 6; return true; }
        if (op == OpCodes.Ldc_I4_7) { value = 7; return true; }
        if (op == OpCodes.Ldc_I4_8) { value = 8; return true; }
        if (op == OpCodes.Ldc_I4_S) { value = (sbyte)ins.Operand; return true; }
        if (op == OpCodes.Ldc_I4) { value = (int)ins.Operand; return true; }
        value = 0;
        return false;
    }
}
