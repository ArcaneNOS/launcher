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
/// KNOWN ISSUE: enabling --flatten on the launcher currently produces InvalidProgramException
/// at JIT time on some methods (e.g., LocalizationService.SetLanguage). Root cause not yet
/// identified — appears to interact with renaming and possibly Cecil's MaxStack computation.
/// The pass remains opt-in via --flatten; default is off.
/// </summary>
internal sealed class ControlFlowFlatteningPass
{
    private readonly ObfuscationContext _ctx;
    private int _processed;
    private int _skipped;

    public ControlFlowFlatteningPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!Preservation.CanFlattenMethod(method)) { _skipped++; continue; }
                try
                {
                    if (ShuffleBlocks(method))
                    {
                        _processed++;
                        if (_ctx.Options.Verbose)
                            Console.WriteLine($"  flatten: {type.FullName}::{method.Name}");
                    }
                }
                catch (Exception ex)
                {
                    _skipped++;
                    if (_ctx.Options.Verbose)
                        Console.WriteLine($"  flatten FAILED: {type.FullName}::{method.Name} — {ex.Message}");
                }
            }
        }

        if (_ctx.Options.Verbose)
            Console.WriteLine($"  flatten total: {_processed} processed, {_skipped} skipped");
    }

    private bool ShuffleBlocks(MethodDefinition method)
    {
        var body = method.Body;
        if (body.Instructions.Count < 6) return false;

        // Convert short-form branches to long-form so reordering can't push targets past +/-128.
        body.SimplifyMacros();

        try
        {
            var snapshot = body.Instructions.ToArray();

            // Collect leaders.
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
            if (leaders.Count < 3)
            {
                body.OptimizeMacros();
                return false;
            }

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

            // Fallthrough handling: append explicit `br nextBlock` to any block whose last opcode
            // doesn't already terminate flow.
            for (int b = 0; b < blocks.Count - 1; b++)
            {
                var lastOp = blocks[b][^1].OpCode;
                var fc = lastOp.FlowControl;
                bool terminates = fc == FlowControl.Branch || fc == FlowControl.Return || fc == FlowControl.Throw;
                if (!terminates)
                {
                    var nextEntry = blocks[b + 1][0];
                    blocks[b].Add(Instruction.Create(OpCodes.Br, nextEntry));
                }
            }

            // Shuffle blocks[1..]. Keep block 0 first.
            var tail = blocks.Skip(1).ToList();
            for (int i = tail.Count - 1; i > 0; i--)
            {
                int j = _ctx.Rng.Next(i + 1);
                (tail[i], tail[j]) = (tail[j], tail[i]);
            }

            body.Instructions.Clear();
            foreach (var node in blocks[0]) body.Instructions.Add(node);
            foreach (var blk in tail)
                foreach (var node in blk) body.Instructions.Add(node);

            // Cecil's MaxStack auto-computation does a forward dataflow walk; with backward
            // branches introduced by the shuffle, it may converge on a value that is too low.
            // Bump explicitly to give the JIT verifier slack. (Higher than necessary is fine.)
            body.MaxStackSize = Math.Max(body.MaxStackSize + 4, 16);

            // Do NOT OptimizeMacros — re-compressing branches to short form would re-introduce
            // overflow after the shuffle. Pipeline runs a final SimplifyMacros over every body.
            return true;
        }
        catch
        {
            throw;
        }
    }

    private static int IndexOf(Instruction[] arr, Instruction target)
    {
        for (int i = 0; i < arr.Length; i++)
            if (ReferenceEquals(arr[i], target)) return i;
        return -1;
    }
}
