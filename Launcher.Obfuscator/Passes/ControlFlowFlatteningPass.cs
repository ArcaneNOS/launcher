using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Reorders basic blocks within each eligible method. Execution semantics are preserved because
/// branch operands in Mono.Cecil are object references to Instruction nodes — reordering the
/// IL list does not invalidate them. Fallthroughs are converted to explicit `br` instructions
/// so each block becomes position-independent. Decompilers that reconstruct C#-shaped flow
/// from linear IL produce structurally broken output.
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
                catch { /* skip methods that we can't safely transform */ }
            }
        }
    }

    private void ShuffleBlocks(MethodDefinition method)
    {
        var body = method.Body;
        var ins = body.Instructions;
        if (ins.Count < 6) return;

        // Identify leaders.
        var snapshot = ins.ToArray();
        var leaderSet = new HashSet<int> { 0 };
        for (int i = 0; i < snapshot.Length; i++)
        {
            var op = snapshot[i].OpCode;
            var fc = op.FlowControl;
            if (fc == FlowControl.Branch || fc == FlowControl.Cond_Branch)
            {
                if (i + 1 < snapshot.Length) leaderSet.Add(i + 1);
                switch (snapshot[i].Operand)
                {
                    case Instruction t:
                        leaderSet.Add(IndexOf(snapshot, t));
                        break;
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
        if (leaders.Count < 3) return;

        // Build blocks [leader, nextLeader).
        var blocks = new List<List<Instruction>>(leaders.Count);
        for (int b = 0; b < leaders.Count; b++)
        {
            int s = leaders[b];
            int e = (b + 1 < leaders.Count) ? leaders[b + 1] : snapshot.Length;
            var block = new List<Instruction>(e - s);
            for (int i = s; i < e; i++) block.Add(snapshot[i]);
            blocks.Add(block);
        }

        // For each block that falls through (last instruction is not branch/ret/throw),
        // append an unconditional `br` to the start of the NEXT block.
        for (int b = 0; b < blocks.Count - 1; b++)
        {
            var last = blocks[b][^1];
            var fc = last.OpCode.FlowControl;
            if (fc != FlowControl.Branch && fc != FlowControl.Return && fc != FlowControl.Throw)
            {
                var target = blocks[b + 1][0];
                blocks[b].Add(Instruction.Create(OpCodes.Br, target));
            }
        }
        // Last block also: if fallthrough, that's a malformed method anyway — leave alone.

        // Shuffle blocks[1..]. Keep block 0 first so entry remains at offset 0.
        var tail = blocks.Skip(1).ToList();
        for (int i = tail.Count - 1; i > 0; i--)
        {
            int j = _ctx.Rng.Next(i + 1);
            (tail[i], tail[j]) = (tail[j], tail[i]);
        }

        // Rebuild instruction list.
        ins.Clear();
        foreach (var node in blocks[0]) ins.Add(node);
        foreach (var blk in tail)
            foreach (var node in blk) ins.Add(node);
    }

    private static int IndexOf(Instruction[] arr, Instruction target)
    {
        for (int i = 0; i < arr.Length; i++) if (ReferenceEquals(arr[i], target)) return i;
        return -1;
    }
}
