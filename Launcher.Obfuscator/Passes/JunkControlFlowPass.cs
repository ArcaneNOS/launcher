using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Inserts opaque predicates at the entry of each eligible method, plus a handful of additional
/// predicates at randomly-chosen basic-block leaders inside the body. Each predicate compares two
/// equal random constants — verifier sees a real conditional, but at runtime the branch always
/// resolves the same way. The dead path raises an exception that's never reached.
///
/// Combined with control-flow flattening, this adds extra conditional blocks that get shuffled
/// into the method's flow graph, multiplying the visual noise in decompiled output.
/// </summary>
internal sealed class JunkControlFlowPass
{
    /// <summary>
    /// How many extra opaque predicates to attempt to inject inside the body, in addition to the
    /// single entry predicate. If fewer safe insertion points exist, we inject as many as we can.
    /// </summary>
    private const int AdditionalPredicatesPerMethod = 2;

    private readonly ObfuscationContext _ctx;

    public JunkControlFlowPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!IsEligible(method)) continue;
                // Choose interior insertion points from the ORIGINAL body (before the entry
                // predicate is added) so the leader indices reflect the user's code. The chosen
                // anchor Instructions remain valid references after the entry-predicate insert
                // because Cecil's Instruction objects are stable across InsertBefore.
                var interiorAnchors = SelectInteriorAnchors(method);
                InjectEntryPredicate(method);
                foreach (var anchor in interiorAnchors)
                    InjectPredicateBefore(method, anchor);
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

    /// <summary>
    /// Returns up to <see cref="AdditionalPredicatesPerMethod"/> Instruction references that are
    /// safe places to inject another opaque predicate.
    ///
    /// Safety rules enforced (matches the doc-comment at top of file):
    ///   - Anchor must be a basic-block leader (target of some branch, or successor of a
    ///     terminator). At a leader, ECMA-335 requires the evaluation stack to be empty for
    ///     C#-compiler-emitted IL — so prepending stack-transparent code is verifier-safe.
    ///   - Anchor must NOT be the method-entry (index 0): the entry predicate already covers it,
    ///     and stacking two predicates back-to-back would be wasteful.
    ///   - Anchor must NOT be any switch jump-table target: even though such targets are leaders,
    ///     the spec is stricter about them and we play it safe.
    ///   - The instruction immediately preceding the anchor in IL order must not have a positive
    ///     stack delta (would imply an in-flight value being consumed by the anchor — e.g. the
    ///     `dup; brtrue` pattern). For leaders this is normally guaranteed because the preceding
    ///     instruction is a flow-terminator (br/ret/throw) with delta 0 or sink; but switch
    ///     fallthrough and other edges can produce leaders that don't satisfy this — we filter.
    ///   - Anchor cannot be inside any exception-handling region. Methods with ANY EH are already
    ///     filtered out by IsEligible(), so this is satisfied by construction. We assert it anyway.
    /// </summary>
    private List<Instruction> SelectInteriorAnchors(MethodDefinition method)
    {
        // Defensive: should never happen given IsEligible, but the invariant matters for safety.
        if (method.Body.ExceptionHandlers.Count > 0) return new List<Instruction>(0);

        var snapshot = method.Body.Instructions.ToArray();
        if (snapshot.Length < 4) return new List<Instruction>(0);

        // 1. Identify leaders (same idiom as ControlFlowFlatteningPass).
        var leaderSet = new HashSet<int> { 0 };
        var switchTargetSet = new HashSet<int>();
        for (int i = 0; i < snapshot.Length; i++)
        {
            var fc = snapshot[i].OpCode.FlowControl;
            if (fc == FlowControl.Branch || fc == FlowControl.Cond_Branch)
            {
                if (i + 1 < snapshot.Length) leaderSet.Add(i + 1);
                switch (snapshot[i].Operand)
                {
                    case Instruction t:
                        leaderSet.Add(IndexOf(snapshot, t));
                        break;
                    case Instruction[] arr:
                        // Switch operands — leaders, but flagged so we DON'T inject before them.
                        foreach (var t in arr)
                        {
                            int idx = IndexOf(snapshot, t);
                            leaderSet.Add(idx);
                            switchTargetSet.Add(idx);
                        }
                        break;
                }
            }
            else if (fc == FlowControl.Return || fc == FlowControl.Throw)
            {
                if (i + 1 < snapshot.Length) leaderSet.Add(i + 1);
            }
        }

        // 2. Build the candidate list of leader indices that satisfy all safety filters.
        var candidates = new List<int>();
        foreach (var leaderIdx in leaderSet)
        {
            if (leaderIdx <= 0) continue;                       // skip method entry and bogus
            if (leaderIdx >= snapshot.Length) continue;
            if (switchTargetSet.Contains(leaderIdx)) continue;  // rule: avoid switch targets

            // Predecessor stack-delta check: don't split between a value-producer and its
            // consumer. For genuine leaders following a terminator (br/ret/throw), the producer
            // is the terminator which leaves stack empty; this is a no-op there. For leaders
            // reached only by branch, the producer in IL order may be unrelated — but if it
            // pushed a value the leader consumes, we'd be wrecking that fallthrough. Skip.
            var prev = snapshot[leaderIdx - 1];
            if (PushesValue(prev)) continue;

            candidates.Add(leaderIdx);
        }

        if (candidates.Count == 0) return new List<Instruction>(0);

        // 3. Pick AdditionalPredicatesPerMethod indices at random (without replacement). Fisher-
        //    Yates partial shuffle is overkill for 2-3 picks, but keeps the distribution uniform
        //    independent of the order leaders were discovered.
        int pickCount = Math.Min(AdditionalPredicatesPerMethod, candidates.Count);
        for (int i = 0; i < pickCount; i++)
        {
            int j = i + _ctx.Rng.Next(candidates.Count - i);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        var picked = new List<Instruction>(pickCount);
        for (int i = 0; i < pickCount; i++)
            picked.Add(snapshot[candidates[i]]);
        return picked;
    }

    private void InjectPredicateBefore(MethodDefinition method, Instruction anchor)
    {
        var body = method.Body;
        var il = body.GetILProcessor();
        int constant = _ctx.Rng.Next(int.MinValue, int.MaxValue);

        // Build the same stack-transparent predicate as the entry predicate:
        //   ldc.i4 K; ldc.i4 K; ceq; brtrue anchor; ldnull; throw
        //
        // Stack-transparency proof:
        //   Pre-anchor stack must be empty (anchor is a non-switch basic-block leader; verifier
        //   requires empty stack at merge points in C#-emitted IL). On the taken path
        //   (brtrue jumps to anchor), the ldc/ldc/ceq/brtrue sequence pushed +1+1-1-1 = 0 net,
        //   so anchor still sees an empty stack — identical to the pre-injection program state.
        //   The dead path (ldnull; throw) is unreachable at runtime but verifies independently:
        //   ldnull pushes objref, throw pops it and terminates the path; no merge with live code.
        //
        // Branch-target identity preservation: existing branches whose operand IS this anchor
        // Instruction reference will, after InsertBefore, land on `ldcA` first. Because the
        // predicate is stack-transparent and unconditionally reaches `anchor`, end-state is
        // identical.
        var ldcA = il.Create(OpCodes.Ldc_I4, constant);
        var ldcB = il.Create(OpCodes.Ldc_I4, constant);
        var ceq = il.Create(OpCodes.Ceq);
        var brtrue = il.Create(OpCodes.Brtrue, anchor);
        var ldnull = il.Create(OpCodes.Ldnull);
        var thrw = il.Create(OpCodes.Throw);

        il.InsertBefore(anchor, ldcA);
        il.InsertBefore(anchor, ldcB);
        il.InsertBefore(anchor, ceq);
        il.InsertBefore(anchor, brtrue);
        il.InsertBefore(anchor, ldnull);
        il.InsertBefore(anchor, thrw);
    }

    private static int IndexOf(Instruction[] arr, Instruction target)
    {
        for (int i = 0; i < arr.Length; i++)
            if (ReferenceEquals(arr[i], target)) return i;
        return -1;
    }

    /// <summary>
    /// Conservative "did this instruction leave a value on the stack for its successor?" check.
    /// Used to avoid splitting a producer/consumer pair (e.g., the dup/brtrue pattern, or a
    /// load whose value the leader is supposed to use). Returns true for any instruction whose
    /// StackBehaviourPush indicates a net push. Returns false for terminators (br/ret/throw)
    /// and for anything that doesn't push.
    /// </summary>
    private static bool PushesValue(Instruction ins)
    {
        switch (ins.OpCode.StackBehaviourPush)
        {
            case StackBehaviour.Push0:
                return false;
            case StackBehaviour.Push1:
            case StackBehaviour.Pushi:
            case StackBehaviour.Pushi8:
            case StackBehaviour.Pushr4:
            case StackBehaviour.Pushr8:
            case StackBehaviour.Pushref:
            case StackBehaviour.Push1_push1:
                return true;
            case StackBehaviour.Varpush:
                // Call/Calli/Callvirt/Newobj — pushes iff the callee returns non-void. We
                // can't easily resolve that here without the method ref; play it safe and
                // assume it pushes. This causes us to skip the slot AFTER a call, which is
                // fine — there's usually another candidate leader nearby.
                return true;
            default:
                return false;
        }
    }
}
