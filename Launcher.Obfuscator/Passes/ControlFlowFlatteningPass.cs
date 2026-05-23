using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Reorders basic blocks within each eligible method. Execution semantics are preserved because
/// branch operands in Mono.Cecil are object references to Instruction nodes — reordering the
/// IL list does not invalidate them. Fallthroughs are converted to explicit `br` so each block
/// is position-independent. Decompilers that reconstruct C#-shaped flow from linear IL produce
/// structurally broken output.
///
/// The shuffle is constrained: every non-entry block must end up after at least one of its
/// predecessors in IL order. ECMA-335 requires "stack height at all points must be determinable
/// in a single forward scan" — a block reachable only via backward branches violates this and
/// the JIT throws InvalidProgramException at verification time.
/// </summary>
internal sealed class ControlFlowFlatteningPass
{
    private readonly ObfuscationContext _ctx;

    public ControlFlowFlatteningPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!Preservation.CanFlattenMethod(method)) continue;
                try { ShuffleBlocks(method); }
                catch { /* defensive: leave method untouched if anything goes wrong */ }
            }
        }
    }

    private bool ShuffleBlocks(MethodDefinition method)
    {
        var body = method.Body;
        if (body.Instructions.Count < 6) return false;

        // Convert short-form branches to long-form so reordering can't push targets past +/-128.
        body.SimplifyMacros();

        var snapshot = body.Instructions.ToArray();

        // 1. Identify leaders.
        var leaderSet = new HashSet<int> { 0 };
        for (int i = 0; i < snapshot.Length; i++)
        {
            var fc = snapshot[i].OpCode.FlowControl;
            if (fc == FlowControl.Branch || fc == FlowControl.Cond_Branch)
            {
                if (i + 1 < snapshot.Length) leaderSet.Add(i + 1);
                switch (snapshot[i].Operand)
                {
                    case Instruction t: leaderSet.Add(IndexOf(snapshot, t)); break;
                    case Instruction[] arr:
                        foreach (var t in arr) leaderSet.Add(IndexOf(snapshot, t));
                        break;
                }
            }
            else if (fc == FlowControl.Return || fc == FlowControl.Throw)
            {
                if (i + 1 < snapshot.Length) leaderSet.Add(i + 1);
            }
        }

        var leaders = leaderSet.Where(x => x >= 0 && x < snapshot.Length).OrderBy(x => x).ToList();
        if (leaders.Count < 3) return false;

        // 2. Build blocks [leader, nextLeader).
        var blocks = new List<List<Instruction>>(leaders.Count);
        for (int b = 0; b < leaders.Count; b++)
        {
            int s = leaders[b];
            int e = (b + 1 < leaders.Count) ? leaders[b + 1] : snapshot.Length;
            var block = new List<Instruction>(e - s);
            for (int i = s; i < e; i++) block.Add(snapshot[i]);
            blocks.Add(block);
        }

        // 3. Fallthrough fixup: append `br nextBlock` to any block whose last opcode isn't a
        //    flow-terminator. Without this, shuffled blocks would silently fall into whatever
        //    is physically next, breaking semantics.
        var blockStartToIndex = new Dictionary<Instruction, int>(ReferenceEqualityComparer.Instance);
        for (int b = 0; b < blocks.Count; b++) blockStartToIndex[blocks[b][0]] = b;

        for (int b = 0; b < blocks.Count - 1; b++)
        {
            var lastOp = blocks[b][^1].OpCode;
            var fc = lastOp.FlowControl;
            if (fc != FlowControl.Branch && fc != FlowControl.Return && fc != FlowControl.Throw)
            {
                blocks[b].Add(Instruction.Create(OpCodes.Br, blocks[b + 1][0]));
            }
        }

        // 4. Build successor map (each block's branch/fallthrough targets, post-fixup).
        var successors = new List<int>[blocks.Count];
        for (int b = 0; b < blocks.Count; b++)
        {
            successors[b] = new List<int>();
            foreach (var ins in blocks[b])
            {
                if (ins.Operand is Instruction t && blockStartToIndex.TryGetValue(t, out var ti))
                    successors[b].Add(ti);
                else if (ins.Operand is Instruction[] arr)
                {
                    foreach (var at in arr)
                        if (blockStartToIndex.TryGetValue(at, out var ai))
                            successors[b].Add(ai);
                }
            }
        }

        // 5. Randomized topological placement (Kahn's algorithm with random ready picks).
        //    Block 0 first; every subsequent block must have at least one already-placed predecessor.
        var placed = new bool[blocks.Count];
        var order = new List<int> { 0 };
        placed[0] = true;
        var ready = new HashSet<int>(successors[0]);

        while (order.Count < blocks.Count)
        {
            int next;
            if (ready.Count > 0)
            {
                var candidates = ready.ToArray();
                next = candidates[_ctx.Rng.Next(candidates.Length)];
            }
            else
            {
                // Unreachable blocks (e.g., from a switch or dead code). Place arbitrarily; the
                // verifier won't reach them in flow analysis.
                next = -1;
                for (int b = 0; b < blocks.Count; b++)
                    if (!placed[b]) { next = b; break; }
                if (next == -1) break;
            }

            order.Add(next);
            placed[next] = true;
            ready.Remove(next);
            foreach (var succ in successors[next])
                if (!placed[succ]) ready.Add(succ);
        }

        // 6. Rewrite body.Instructions in the new order.
        body.Instructions.Clear();
        foreach (var idx in order)
            foreach (var node in blocks[idx]) body.Instructions.Add(node);

        return true;
    }

    private static int IndexOf(Instruction[] arr, Instruction target)
    {
        for (int i = 0; i < arr.Length; i++)
            if (ReferenceEquals(arr[i], target)) return i;
        return -1;
    }
}
