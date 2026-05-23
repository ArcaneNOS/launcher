using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Inserts opaque predicates at the entry of each eligible method. The predicate compares two
/// equal random constants — verifier sees a real conditional, but at runtime the branch always
/// resolves the same way. The dead path raises an exception that's never reached.
///
/// Combined with control-flow flattening, this adds an extra conditional+block that gets shuffled
/// into the method's flow graph, multiplying the visual noise in decompiled output.
/// </summary>
internal sealed class JunkControlFlowPass
{
    private readonly ObfuscationContext _ctx;

    public JunkControlFlowPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!IsEligible(method)) continue;
                InjectEntryPredicate(method);
            }
        }
    }

    private static bool IsEligible(MethodDefinition method)
    {
        if (!method.HasBody) return false;
        if (method.IsConstructor) return false;
        if (method.IsAbstract || method.IsPInvokeImpl) return false;
        if (method.IsRuntimeSpecialName) return false;
        if (method.Body.Instructions.Count < 4) return false;
        if (Preservation.IsCompilerGenerated(method)) return false;
        // The injected `throw` would land inside the method's try block if we ran on EH-bearing
        // bodies — semantics would change. Skip these.
        if (method.Body.ExceptionHandlers.Count > 0) return false;
        if (method.ReturnType.IsByReference) return false;
        return true;
    }

    private void InjectEntryPredicate(MethodDefinition method)
    {
        var body = method.Body;
        var instructions = body.Instructions;
        if (instructions.Count == 0) return;

        var il = body.GetILProcessor();
        var firstOriginal = instructions[0];

        int constant = _ctx.Rng.Next(int.MinValue, int.MaxValue);

        // Build predicate: ldc.i4 K; ldc.i4 K; ceq; brtrue firstOriginal; ldnull; throw
        // Inserted BEFORE firstOriginal so any external reference to firstOriginal still resolves.
        var ldcA = il.Create(OpCodes.Ldc_I4, constant);
        var ldcB = il.Create(OpCodes.Ldc_I4, constant);
        var ceq = il.Create(OpCodes.Ceq);
        var brtrue = il.Create(OpCodes.Brtrue, firstOriginal);
        var ldnull = il.Create(OpCodes.Ldnull);
        var thrw = il.Create(OpCodes.Throw);

        // Insert BEFORE firstOriginal. ILProcessor.InsertBefore mutates the underlying collection;
        // we insert each in reverse so each new instruction lands immediately before firstOriginal,
        // which then keeps the predicate's natural order.
        il.InsertBefore(firstOriginal, ldcA);
        il.InsertBefore(firstOriginal, ldcB);
        il.InsertBefore(firstOriginal, ceq);
        il.InsertBefore(firstOriginal, brtrue);
        il.InsertBefore(firstOriginal, ldnull);
        il.InsertBefore(firstOriginal, thrw);
    }
}
