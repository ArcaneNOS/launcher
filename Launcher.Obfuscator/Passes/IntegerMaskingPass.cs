using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Masks numeric constants with XOR pairs to hide their literal values from decompilers.
/// Handles int32 (ldc.i4), int64 (ldc.i8), float (ldc.r4), and double (ldc.r8). Floats are
/// bit-cast through their integer representation so the XOR works on the raw bits.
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
                MaskConstants(method);
            }
        }
    }

    private void MaskConstants(MethodDefinition method)
    {
        var body = method.Body;
        var il = body.GetILProcessor();
        var instructions = body.Instructions;

        for (int i = 0; i < instructions.Count; i++)
        {
            var ins = instructions[i];
            var next = ins.Next;
            // Skip when followed by newarr — that operand is the array length and the JIT prefers
            // it as a plain immediate (XOR result is still valid but not worth the IL size).
            if (next != null && next.OpCode == OpCodes.Newarr) continue;
            if (_ctx.Rng.NextDouble() > MaskProbability) continue;

            if (IsInt32Constant(ins, out int v32))
            {
                int key = _ctx.Rng.Next();
                ins.OpCode = OpCodes.Ldc_I4;
                ins.Operand = v32 ^ key;
                var k = il.Create(OpCodes.Ldc_I4, key);
                il.InsertAfter(ins, k);
                il.InsertAfter(k, il.Create(OpCodes.Xor));
                i += 2;
            }
            else if (IsInt64Constant(ins, out long v64))
            {
                long key = ((long)_ctx.Rng.Next() << 32) | (uint)_ctx.Rng.Next();
                ins.OpCode = OpCodes.Ldc_I8;
                ins.Operand = v64 ^ key;
                var k = il.Create(OpCodes.Ldc_I8, key);
                il.InsertAfter(ins, k);
                il.InsertAfter(k, il.Create(OpCodes.Xor));
                i += 2;
            }
            else if (ins.OpCode == OpCodes.Ldc_R4 && ins.Operand is float f)
            {
                // bits = BitConverter; ldc.i4 (bits ^ key); ldc.i4 key; xor; conv (interpret as float)
                int bits = BitConverter.SingleToInt32Bits(f);
                int key = _ctx.Rng.Next();
                ins.OpCode = OpCodes.Ldc_I4;
                ins.Operand = bits ^ key;
                var k = il.Create(OpCodes.Ldc_I4, key);
                var x = il.Create(OpCodes.Xor);
                // Float reinterpret: there's no direct opcode in IL. We use:
                //   stloc tmp_int; ldloca tmp_int; conv: no, simpler:
                //   call BitConverter.Int32BitsToSingle(int) -> float
                var conv = il.Create(OpCodes.Call,
                    _ctx.Module.ImportReference(typeof(BitConverter).GetMethod("Int32BitsToSingle")!));
                il.InsertAfter(ins, k);
                il.InsertAfter(k, x);
                il.InsertAfter(x, conv);
                i += 3;
            }
            else if (ins.OpCode == OpCodes.Ldc_R8 && ins.Operand is double d)
            {
                long bits = BitConverter.DoubleToInt64Bits(d);
                long key = ((long)_ctx.Rng.Next() << 32) | (uint)_ctx.Rng.Next();
                ins.OpCode = OpCodes.Ldc_I8;
                ins.Operand = bits ^ key;
                var k = il.Create(OpCodes.Ldc_I8, key);
                var x = il.Create(OpCodes.Xor);
                var conv = il.Create(OpCodes.Call,
                    _ctx.Module.ImportReference(typeof(BitConverter).GetMethod("Int64BitsToDouble")!));
                il.InsertAfter(ins, k);
                il.InsertAfter(k, x);
                il.InsertAfter(x, conv);
                i += 3;
            }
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

    private static bool IsInt64Constant(Instruction ins, out long value)
    {
        if (ins.OpCode == OpCodes.Ldc_I8) { value = (long)ins.Operand; return true; }
        value = 0;
        return false;
    }
}
